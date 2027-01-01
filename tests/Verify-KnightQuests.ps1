param([string]$RepositoryRoot=(Split-Path $PSScriptRoot -Parent),[string]$GameRoot='E:/SPTushanka')
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'Invoke-GoingRogueFixture.ps1') $RepositoryRoot $GameRoot 'KnightQuests' @(
    'going-rogue/shared/KnightQuestPolicy.cs', 'going-rogue/client/Quests/KnightQuestRuntime.cs', 'tests/KnightQuestRuntimeFixture.cs'
)
$raid=Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/RaidStartPatch.cs')
$preview=Get-Content -Raw (Join-Path $RepositoryRoot 'client/Modules/QuestCompanionPreview.cs')
if(!$raid.Contains('QuestCompanionPreview.RolesFor(profile, settings)') -or
    !$preview.Contains('!GameplayModeRuntime.IsGoingRogueActive') -or !$preview.Contains('settings?.IsPmc != true') -or
    !$preview.Contains('MainMenuControllerPatch.GroupPlayers.Count != 0') -or
    !$preview.Contains('GameplayModeAddons.CanSpawnQuestCompanion(quest.Id, settings.LocationId,')) {throw 'Missing shared Going Rogue/solo/map quest preview and spawn admission'}
$plugin=Get-Content -Raw (Join-Path $RepositoryRoot 'going-rogue/client/GoingRoguePlugin.cs')
$module=Get-Content -Raw (Join-Path $RepositoryRoot 'going-rogue/server/KnightQuestModule.cs')
if(!$preview.Contains('quest.CompletedConditions?.Contains(new MongoID(objective))') -or
   !$plugin.Contains('RegisterQuestCompanionProgressPolicy(GameplayMode.Allegiance, RogueAlliance.NeedsCompanion)') -or
   !$module.Contains('KnightQuestPolicy.NeedsCompanion(quest.QId.ToString(), location, objective => quest.CompletedConditions?.Contains(objective) == true)')){throw 'Preview and server must share current native per-objective completion admission'}
$server=Get-Content -Raw (Join-Path $RepositoryRoot 'going-rogue/server/GoingRogueServerPlugin.cs')
if($server.Contains('SeedForTesting: true') -or !$server.Contains('CanSpawnForQuest = KnightQuestModule.CanSpawnKnight')) {throw 'Quest test Goons must not be reseeded; native quest authorization required'}
$companion=Get-Content -Raw (Join-Path $RepositoryRoot 'server/Services/FriendlyTeammateService.QuestCompanions.cs')
if($companion.Contains('SaveTeammate(') -or $companion.Contains('storage.Write(') -or !$companion.Contains('MergeGeneratedCompanionEquipment(')) {throw 'Quest companion must reuse raid provisioning without becoming a saved teammate'}
Write-Output 'PASS: Going Rogue solo/quest-map spawn, no roster seeding and temporary native provisioning source guards.'
