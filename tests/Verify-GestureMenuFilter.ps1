param(
    [string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$GameRoot = 'E:/SPTushanka',
    [string]$NativeSource = 'F:/Projects/SPT-Tarkov/SPT-4.1.3/CLIENT-4.1.3/Assembly-CSharp/EFT/UI/Gestures/GesturesMenu.cs'
)
$ErrorActionPreference = 'Stop'
function Get-Region([string]$source, [string]$start, [string]$end) {
    $first = $source.IndexOf($start)
    if ($first -lt 0) { throw "Missing region $start" }
    $last = $source.IndexOf($end, $first)
    if ($last -le $first) { throw "Missing region end $end" }
    return $source.Substring($first, $last - $first)
}
$production = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/GestureMenuPatch.cs')
# Run the production filter against the recorded native menu flow. The native
# Il2Cpp array conversion is checked separately against the installed metadata.
$plugin = Get-Content -Raw (Join-Path $RepositoryRoot 'client/friendlyPlugin.cs')
$custom = Get-Region $plugin '    public enum CustomPhrases' '    public enum CustomGestures'
$labelKey = [regex]::Match($production, '(?ms)internal static string\? PhraseKey\(.*?^        \};').Value
$labelSetter = [regex]::Match($production, '(?ms)private static void PatchPostfix\(GesturesAudioSubItem __instance\).*?^        \}').Value
$group = 'internal class CreatePhraseGroupPatch {' + (Get-Region $production '        private static bool FilterPhraseGroup' '    internal class CreateGesturesPatch').Replace('private static bool FilterPhraseGroup', 'internal static bool FilterPhraseGroup')
$visibility = Get-Region $production '    internal static class GestureMenuUnsupportedCommandVisibility' '    internal class ViewBackpackQuickPanelTextPatch'
if (!$production.Contains('if (!GestureMenuUnsupportedCommandVisibility.ShouldFilter(__instance)) list_0.ForEach') -or
    !$production.Contains('GestureMenuUnsupportedCommandVisibility.PrepareForSideChange(__instance, side);')) { throw 'PMC-only policy must also govern injected groups and native Init' }
$native = Get-Content -Raw $NativeSource
$init = (Get-Region $native 'public void Init(GesturesCommandsStorage gesturesStorage' '// Token: 0x0601023D').Replace('public void Init(', 'private void NativeInit(')
$groups = Get-Region $native 'public virtual void InitPhraseGroups()' '// Token: 0x0601024F'
Add-Type -Path (Join-Path $GameRoot 'BepInEx/core/Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'BepInEx/interop/Assembly-CSharp.dll'))
$enums = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'BepInEx/interop/PlayerEnums.dll'))
try {
    $menu = $assembly.MainModule.GetType('EFT.UI.Gestures.GesturesMenu')
    $side = $menu.Properties | Where-Object Name -eq '_side'
    if (!$side -or $side.PropertyType.FullName -ne 'EFT.EPlayerSide') { throw 'Installed phrase menu side property changed' }
    $create = $menu.Methods | Where-Object { $_.Name -eq 'CreatePhraseGroup' -and $_.Parameters[2].ParameterType.FullName -eq 'Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<EPhraseTrigger>' }
    if (!$create -or ($create.Parameters.Name -join '|') -ne 'localizationKey|groupTemplate|phrases') { throw 'Native phrase patch arguments changed' }
    $nativeInit = $menu.Methods | Where-Object { $_.Name -eq 'Init' -and $_.Parameters.Count -eq 3 }
    if (!$nativeInit -or $nativeInit.Parameters[2].Name -ne 'side' -or $nativeInit.Parameters[2].ParameterType.FullName -ne 'EFT.EPlayerSide') { throw 'Installed Init side argument changed' }
    $phrases = $enums.MainModule.GetType('EPhraseTrigger')
    $values = $phrases.Fields | Where-Object HasConstant | ForEach-Object { $_.Name + '=' + $_.Constant }
    $enum = 'public enum EPhraseTrigger { ' + ($values -join ',') + ' }'
} finally { $enums.Dispose(); $assembly.Dispose() }
$fixture = (Get-Content -Raw (Join-Path $PSScriptRoot 'GestureMenuFilterFixture.cs')).Replace('/* PHRASE_ENUM */', $enum).
    Replace('/* CUSTOM_PHRASES */', $custom).
    Replace('/* LABEL_KEY */', $labelKey.Replace('string?', 'string')).
    Replace('/* LABEL_SETTER */', $labelSetter.Replace('private static', 'internal static')).
    Replace('/* NATIVE_INIT */', $init).Replace('/* NATIVE_GROUPS */', $groups).
    Replace('/* GROUP_PATCH */', $group).Replace('/* VISIBILITY */', $visibility)
Add-Type -TypeDefinition $fixture -Language CSharp
$count = [GestureMenuFilterChecks]::Run()
Write-Output "Passed $count phrase menu checks using the legacy menu flow and installed SPT 5 metadata. Unity menu rendering still needs in-game qualification."
