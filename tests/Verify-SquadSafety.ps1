param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
function Get-SquadSafetyBlock([string]$File, [string]$From, [string]$Until) {
    $text = Get-Content -LiteralPath (Join-Path $RepositoryRoot "client/$File.cs") -Raw
    $start = $text.IndexOf($From)
    if ($start -lt 0) { throw "Missing $From" }
    $end = $text.IndexOf($Until, $start + 1)
    if ($end -le $start) { throw "Missing $Until" }
    $text.Substring($start, $end - $start)
}
$fixture = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'SquadSafetyFixture.cs')
$fixture = $fixture.Replace('/* SETTER */', (Get-SquadSafetyBlock 'Patches/BotMemoryPatch' 'private static bool PatchPrefix(EFT.BotMemory' '[PatchPostfix]'))
$fixture = $fixture.Replace('/* RELATIONS */', (Get-SquadSafetyBlock 'Modules/FactionHostility' 'internal static void EnsureAlly(' 'private static bool EnsureEnemy('))
$fixture = $fixture.Replace('/* FIRE */', (Get-SquadSafetyBlock 'Utils/FollowerFireSafety' 'internal static bool IsUnsafe(' 'internal static void Stop('))
$fixture = $fixture.Replace('/* RETENTION */', (Get-SquadSafetyBlock 'Modules/FollowerContactEnemyRetention' 'internal static void ForgetTarget(' 'public static void ClearAndAllowNextGoalClear('))
$safety = Get-Content -Raw -LiteralPath (Join-Path $RepositoryRoot 'client/Modules/FollowerSquadSafety.cs')
$registration = Get-Content -Raw -LiteralPath (Join-Path $RepositoryRoot 'client/Modules/BossPlayers.cs')
$registered = $registration.IndexOf('_followersByProfileId[bot.ProfileId] = _follower;')
$repair = $registration.IndexOf('FollowerSquadSafety.OnFollowerAdded(bot, player);')
if ($registered -lt 0 -or $repair -lt $registered -or $repair -gt $registration.IndexOf('AllegiancePmcFriendship.OnFollowerAdded(')) {
    throw 'Reconcile after registration and before other encounter callbacks'
}
Add-Type -TypeDefinition ($safety + [Environment]::NewLine + $fixture) -CompilerOptions '/nowarn:8632'
[pitTeam.Modules.SquadSafetyFixture]::Run()
