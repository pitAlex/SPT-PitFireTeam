param(
    [Parameter(Mandatory)][string]$GameRoot,
    [string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$CoreOutputDirectory,
    [string]$AddonAssembly
)
$ErrorActionPreference = 'Stop'
$addon = if ($AddonAssembly) { $AddonAssembly } else { Join-Path $RepositoryRoot 'going-rogue/client/bin/Debug/net10.0/pitFireTeam.GoingRogue.dll' }
$core = if ($CoreOutputDirectory) { $CoreOutputDirectory } else { Join-Path $RepositoryRoot 'client/bin/Debug/net10.0' }
[Reflection.Assembly]::LoadFrom((Join-Path $RepositoryRoot 'client/libs/Mono.Cecil.dll')) | Out-Null
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
foreach ($root in @($resolver.GetSearchDirectories())) { $resolver.RemoveSearchDirectory($root) }
foreach ($root in @((Join-Path $GameRoot 'BepInEx/interop'),
        (Join-Path $GameRoot 'BepInEx/plugins'), (Join-Path $GameRoot 'BepInEx/core'), $core,
        [System.Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory(), (Join-Path $GameRoot 'BepInEx/plugins/sptushonka'))) {
    $resolver.AddSearchDirectory($root)
}
$parameters = [Mono.Cecil.ReaderParameters]::new()
$parameters.AssemblyResolver = $resolver
$module = [Mono.Cecil.ModuleDefinition]::ReadModule($addon, $parameters)
try {
    if ($module.AssemblyReferences.Name -contains 'SAIN') { throw 'Knight acquired a typed SAIN dependency' }
    $count = 0
    foreach ($reference in @($module.GetTypeReferences()) + @($module.GetMemberReferences())) {
        $type = if ($reference -is [Mono.Cecil.TypeReference]) { $reference } else { $reference.DeclaringType }
        if ($type.GetElementType().Scope.Name -notin @('Assembly-CSharp', 'DrakiaXYZ-BigBrain', 'pitFireTeam', '0Harmony', 'BepInEx.Unity.IL2CPP', 'SPTushonka.Common', 'Il2CppInterop.Runtime')) { continue }
        $resolved = $reference.Resolve()
        if (!$resolved) { throw "Missing runtime API: $reference" }
        if ($type.GetElementType().Scope.Name -eq 'Assembly-CSharp' -and
            [IO.Path]::GetFullPath($resolved.Module.FileName) -ne [IO.Path]::GetFullPath((Join-Path $GameRoot 'BepInEx/interop/Assembly-CSharp.dll'))) {
            throw "Game API resolved outside installed runtime: $reference -> $($resolved.Module.FileName)"
        }
        $count++
    }
    # Check the exact methods patched through Harmony's attributes as well as typed calls.
    $gameRef = $module.AssemblyReferences | Where-Object Name -eq 'Assembly-CSharp'
    $game = $resolver.Resolve($gameRef).MainModule
    # Resolve each declared Harmony target and validate its arguments against the
    # installed interop signatures, including native collections and getter results.
    $plugin = $module.GetType('pitTeam.GoingRogue.GoingRoguePlugin')
    $registered = $plugin.Methods.Where({ $_.Name -eq 'Register' }).Body.Instructions.Where({ $_.OpCode.Code -eq 'Ldtoken' }).Operand.FullName
    $patchCount = 0
    foreach ($patch in $module.GetTypes()) {
        foreach ($attribute in $patch.CustomAttributes.Where({ $_.AttributeType.Name -eq 'HarmonyPatch' })) {
            if ($patch.FullName -notin $registered) { throw "Unregistered patch: $patch" }
            $arguments = $attribute.ConstructorArguments
            $owner = $arguments[0].Value.Resolve()
            $name = $arguments[1].Value
            if ($arguments.Count -gt 2 -and $arguments[2].Type.Name -eq 'MethodType') {
                if ($arguments[2].Value -ne 1) { throw "Unexpected accessor on $patch" }
                $name = 'get_' + $name
            }
            $targets = @($owner.Methods | Where-Object Name -eq $name)
            if ($arguments.Count -gt 2 -and $arguments[2].Type.IsArray) {
                $signature = ($arguments[2].Value | ForEach-Object { $_.Value.FullName }) -join ','
                $targets = @($targets | Where-Object { ($_.Parameters.ParameterType.FullName -join ',') -eq $signature })
            }
            if ($targets.Count -ne 1) { throw "Missing or ambiguous target: $owner.$name ($patch)" }
            $target = $targets[0]
            foreach ($hook in $patch.Methods.Where({ $_.Name -in 'Prefix','Postfix','Finalizer' })) {
                foreach ($param in $hook.Parameters) {
                    if ($param.Name -eq '__state') { continue }
                    $expected = switch -Regex ($param.Name) {
                        '^__instance$' { $owner.FullName }
                        '^__result$'   { $target.ReturnType.FullName }
                        '^__(\d+)$'    { $target.Parameters[[int]$Matches[1]].ParameterType.FullName }
                        default { ($target.Parameters | Where-Object Name -eq $param.Name).ParameterType.FullName }
                    }
                    if ($param.ParameterType.FullName.TrimEnd('&') -ne $expected) {
                        throw "$patch parameter $param does not match $target (expected $expected)"
                    }
                }
            }
            $patchCount++
        }
    }
    if ($patchCount -ne 24) { throw "Expected 24 client hooks, checked $patchCount" }
    $init=@($game.GetType('BossSpawnScenario').Methods | Where-Object {$_.Name -eq 'Init' -and ($_.Parameters.ParameterType.FullName -join ',') -eq 'Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<BossLocationSpawn>'})
    if($init.Count -ne 1){throw 'Native boss wave Init signature changed'}
    $selectorType = $game.GetType('BotWeaponSelector')
    $ownerField = $null
    while ($selectorType -and !$ownerField) {
        $ownerField = $selectorType.Properties | Where-Object Name -eq '_owner'
        $selectorType = if ($selectorType.BaseType) { $selectorType.BaseType.Resolve() } else { $null }
    }
    if (!$ownerField -or $ownerField.PropertyType.FullName -ne 'EFT.BotOwner') {
        throw 'Missing native selector owner field used by the shared scoped weapon-switch helper'
    }
    $coreRef = $module.AssemblyReferences | Where-Object Name -eq 'pitFireTeam'
    $coreType = $resolver.Resolve($coreRef).MainModule.GetType('pitTeam.Modules.BossPlayers')
    if (!($coreType.Methods | Where-Object Name -eq 'AddFollower')) { throw 'Missing Core conversion hook' }
    $followerType=$resolver.Resolve($coreRef).MainModule.GetType('pitTeam.Components.BotFollowerPlayer')
    if (!($followerType.Methods | Where-Object {$_.Name -eq 'Init' -and !$_.HasParameters})) { throw 'Missing Birdeye follower Init patch boundary' }
    $screenShow=@($game.GetType('EFT.UI.TradingScreen').Methods | Where-Object {
        $_.Name -eq 'Show' -and ($_.Parameters.ParameterType.FullName -join ',') -eq 'EFT.UI.TradingScreen/TradingScreenController'
    })
    if($screenShow.Count -ne 1){throw 'TradingScreen controller Show overload changed'}
    $rememberedTrader=$game.GetType('EFT.UI.MerchantsList').Properties | Where-Object Name -eq '_currentTrader'
    if(!$rememberedTrader -or $rememberedTrader.PropertyType.FullName -ne 'EFT.Trading.Trader'){throw 'MerchantsList remembered trader field changed'}
    $appType=$game.GetType('EFT.TarkovApplication')
    $menu=$null
    while($appType -and !$menu){
        $menu=$appType.Properties|Where-Object Name -eq '_menuOperation'
        $appType=if($appType.BaseType){$appType.BaseType.Resolve()}else{$null}
    }
    if(!$menu -or $menu.PropertyType.FullName -ne 'EFT.MainMenuShowOperation'){throw 'Native lobby menu field for mode-session refresh changed'}
    $counterTest=@($game.GetType('EFT.Quests.ConditionCounterManager').Methods | Where-Object {
        $_.Name -eq 'Test' -and $_.IsStatic -and ($_.Parameters.ParameterType.FullName -join ',') -eq 'System.Int32,EFT.Quests.TaskConditionCounter,Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<EFT.Quests.ConditionCheck>'
    })
    if($counterTest.Count -ne 1){throw 'Native static quest counter Test overload changed'}
    $warnTargets=@($game.GetType('BotGroupWarnData').Methods | Where-Object {
        $_.Name -eq 'UpdateWarnTargets' -and $_.IsPublic -and !$_.IsStatic -and $_.Parameters.Count -eq 1 -and
        $_.Parameters[0].ParameterType.FullName -eq 'Il2CppSystem.Collections.Generic.List`1<BotGroupEnemyInfo>' -and
        $_.ReturnType.FullName -eq 'Il2CppSystem.Collections.Generic.List`1<BotGroupEnemyInfo>'
    })
    if($warnTargets.Count -ne 1){throw 'Native Rogue warning-target list signature changed'}
    Write-Output "PASS: $count addon Core/installed EFT/BigBrain/Harmony API references and $patchCount registered patch signatures resolved. No typed SAIN dependency."
}
finally { $module.Dispose(); $resolver.Dispose() }

# The extracted push planner must remain the exact Rifleman implementation, apart
# from its method name and location. Compare against the repository baseline.
$baseline = git -C $RepositoryRoot show ed865b3c3a34ecdbf4862b27d2c75131b408966b:client/BigBrain/FollowerCombatDefault.cs
if ($LASTEXITCODE -ne 0) { throw 'Unable to read Rifleman baseline' }
$before = [regex]::Match(($baseline -join "`n"), '(?ms)^        private bool TryBuildAndCommitPushSupportDecision\(.*?^        \}').Value
$current = Get-Content -Raw (Join-Path $RepositoryRoot 'client/BigBrain/FollowerCombatSupportPlanner.cs')
$after = [regex]::Match($current, '(?ms)^        private bool TryPush\(.*?^        \}').Value
# SPT 5 action results are nullable references. Only the old nullable value unwrap disappears.
$before = $before.Replace('decision = immediate.Value;', 'decision = immediate;')
if (!$before -or !$after -or (($before.Replace('TryBuildAndCommitPushSupportDecision','TryPush') -replace '\s','') -ne ($after -replace '\s',''))) {
    throw 'Shared push-support extraction drifted from Rifleman baseline; review intended changes and update parity evidence.'
}
Write-Output 'PASS: extracted push-support planner matches the existing Rifleman implementation.'
