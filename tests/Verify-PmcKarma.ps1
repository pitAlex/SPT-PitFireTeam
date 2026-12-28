param([string]$RepositoryRoot,[Parameter(Mandatory)][string]$GameRoot)
$ErrorActionPreference='Stop'
if(!$RepositoryRoot){$RepositoryRoot=Split-Path $PSScriptRoot -Parent}
Add-Type -Path (Join-Path $GameRoot 'BepInEx/core/Mono.Cecil.dll')
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'BepInEx/interop/Assembly-CSharp.dll'))
try {
    $karma=$assembly.MainModule.GetType('EFT.Profile').Properties | Where-Object Name -eq 'KarmaValue'
    if(!$karma.SetMethod.IsPublic -or $karma.PropertyType.FullName -ne 'System.Single'){throw 'Native PMC karma property boundary changed'}
    $stop=$assembly.MainModule.GetType('EFT.LocalGame').Methods | Where-Object {$_.Name -eq 'Stop' -and ($_.Parameters.ParameterType.FullName -join '|') -eq 'System.String|EFT.ExitStatus|System.String|System.Single'}
    if(!$stop -or ($stop.Parameters.Name -join '|') -ne 'profileId|exitStatus|exitName|delay'){throw 'Native raid-end hook boundary changed'}
    $sound=$assembly.MainModule.GetType('EFT.UI.GUISounds').Methods | Where-Object {$_.Name -eq 'PlayKarmaSound' -and $_.IsPublic -and ($_.Parameters.ParameterType.FullName -join '|') -eq 'System.Boolean'}
    if(!$sound){throw 'Native karma sound boundary changed'}
    foreach($name in @('Survived','Runner','Killed','MissingInAction','Transit')) {
        if(!($assembly.MainModule.GetType('EFT.ExitStatus').Fields | Where-Object Name -eq $name)){throw "Missing native exit status: $name"}
    }
} finally {$assembly.Dispose()}
$temporary=Join-Path ([IO.Path]::GetTempPath()) ('pitFireTeam-pmc-karma-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null
try {
    foreach($source in 'tests/PmcKarmaClientFixture.cs','client/Modules/PmcKarmaRuntime.cs','shared/PmcKarmaPolicy.cs') {
        Copy-Item -LiteralPath (Join-Path $RepositoryRoot $source) -Destination $temporary
    }
    $project=Join-Path $temporary 'Karma.csproj'
    Set-Content -LiteralPath $project -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>annotations</Nullable></PropertyGroup></Project>'
    & dotnet run --project $project
    if($LASTEXITCODE -ne 0){throw 'PMC karma client regression failed'}
} finally {
    $resolved=[IO.Path]::GetFullPath($temporary)
    $parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')+'\'
    if(!$resolved.StartsWith($parent,[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolved) -notlike 'pitFireTeam-pmc-karma-*'){throw 'Unsafe cleanup path'}
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
