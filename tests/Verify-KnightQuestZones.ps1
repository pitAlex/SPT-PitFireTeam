param([string]$GameRoot='E:/SPTushanka',[string]$RepositoryRoot=(Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference='Stop'
& dotnet run --project (Join-Path $PSScriptRoot 'KnightQuestZones') -c Debug --no-restore --verbosity quiet
if($LASTEXITCODE -ne 0){throw 'Production pier-zone fixture failed'}
Add-Type -Path (Join-Path $RepositoryRoot 'client/libs/Mono.Cecil.dll')
$native=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $GameRoot 'BepInEx/interop/Assembly-CSharp.dll'))
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory((Join-Path $GameRoot 'BepInEx/interop'))
$parameters=[Mono.Cecil.ReaderParameters]::new();$parameters.AssemblyResolver=$resolver
$addon=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $RepositoryRoot 'going-rogue/client/bin/Debug/net10.0/pitFireTeam.GoingRogue.dll'),$parameters)
try {
    $trigger=$native.GetType('EFT.Interactive.TriggerWithId')
    $quest=$native.GetType('EFT.Interactive.QuestTrigger')
    if($quest.BaseType.FullName -ne $trigger.FullName -or !@($trigger.Methods|Where-Object {$_.Name -eq 'SetId' -and $_.IsPublic -and $_.Parameters.Count -eq 1}).Count){throw 'Native quest-zone ID API changed'}
    # IL2CPP exposes method signatures here. Native trigger bodies require a live raid.
    foreach($name in @("TriggerEnter","TriggerExit")){
        if(!($trigger.Methods | Where-Object { $_.Name -eq $name -and $_.Parameters[0].ParameterType.FullName -eq "EFT.Player" })){throw "Missing player trigger method $name"}
    }
    $world=$native.GetType('EFT.GameWorld')
    foreach($method in @('OnGameStarted','Dispose')){if(!@($world.Methods|Where-Object {$_.Name -eq $method -and $_.Parameters.Count -eq 0}).Count){throw "Native world hook missing: $method"}}
    if(!@($addon.Resources|Where-Object Name -eq 'pitFireTeam.GoingRogue.Resources.quests.FriendlyPMC_Zones.json').Count){throw 'Pier zone definition is not embedded in the deployed addon'}
    $count=0
    foreach($reference in $addon.GetMemberReferences()){
        if($reference.DeclaringType.GetElementType().Scope.Name -notin @('UnityEngine.CoreModule','UnityEngine.PhysicsModule')){continue}
        $resolved=$reference.Resolve();if(!$resolved){throw "Missing installed Unity API: $reference"}
        if(![IO.Path]::GetFullPath($resolved.Module.FileName).StartsWith([IO.Path]::GetFullPath((Join-Path $GameRoot 'BepInEx/interop')),[StringComparison]::OrdinalIgnoreCase)){throw 'Unity API resolved outside installed game'}
        $count++
    }
    "PASS: $count installed Unity API references, trigger entry/exit signatures, world hooks and embedded zone resource verified. Native physics contacts remain live qualification."
} finally {$addon.Dispose();$native.Dispose();$resolver.Dispose()}
