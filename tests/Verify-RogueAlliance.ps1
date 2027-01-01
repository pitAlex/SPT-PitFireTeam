param([string]$RepositoryRoot=(Split-Path $PSScriptRoot -Parent),[string]$GameRoot='E:/SPTushanka')
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'Invoke-GoingRogueFixture.ps1') $RepositoryRoot $GameRoot 'RogueAlliance' @(
    'shared/FriendlyEncounterPenaltyPolicy.cs', 'going-rogue/shared/RogueAlliancePolicy.cs', 'going-rogue/shared/KnightQuestPolicy.cs',
    'going-rogue/client/RogueAlliance.cs', 'going-rogue/client/RogueWarnings.cs', 'tests/RogueAllianceClientFixture.cs'
)
