param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw (Join-Path $RepositoryRoot 'client/BigBrain/FollowerCombatCommon.cs')
$members = foreach ($name in 'TryHasGrenadeLauncherArcLane','HasHardLauncherArcObstruction',
    'IsSoftObstructedSuppressionLane','HasConfirmedCloseSuppressFoliage') {
    $pattern = '(?ms)^        (?:private|internal) (?:static )?bool ' + $name + '\(.*?^        \}'
    $found = [regex]::Matches($source, $pattern)
    if ($name -eq 'IsSoftObstructedSuppressionLane') {
        $found = @($found | Where-Object { $_.Value.StartsWith('        internal static') })
    }
    if ($found.Count -ne 1) { throw "Expected one production implementation of $name" }
    $found[0].Value
}
$fields = [regex]::Matches($source, '(?m)^        private (?:const (?:float|int) (?:GrenadeLauncherArcLane\w+|GrenadeLauncherAimGravity|SoftSuppressionLane\w+|CloseSuppressFoliageProbeRadius)|readonly Il2CppReferenceArray<Collider> closeSuppressFoliageBuffer|static Il2CppStructArray<RaycastHit>\? softSuppressionHits)\b[^;]*;')
$fixture = Get-Content -Raw (Join-Path $PSScriptRoot 'PhysicsBuffersFixture.cs')
$fixture = $fixture.Replace('/* PRODUCTION */', (($fields.Value + $members) -join "`n"))
Add-Type -TypeDefinition $fixture -Language CSharp
[PhysicsBufferChecks]::Run()
