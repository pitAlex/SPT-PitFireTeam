param([string]$RepositoryRoot=(Split-Path $PSScriptRoot -Parent),[string]$GameRoot='E:/SPTushanka')
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'Invoke-GoingRogueFixture.ps1') $RepositoryRoot $GameRoot 'KnightTraderVisibility' @(
    'going-rogue/client/Trading/KnightTraderVisibility.cs', 'tests/KnightTraderVisibilityFixture.cs'
)
