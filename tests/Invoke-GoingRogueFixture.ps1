param(
    [Parameter(Mandatory)][string]$RepositoryRoot,
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string[]]$Sources
)
$ErrorActionPreference = 'Stop'
# Compile each fixture in isolation. Their synthetic EFT types are intentionally different.
$folder = Join-Path $PSScriptRoot "artifacts/going-rogue/$Fixture"
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$project = Join-Path $folder 'Fixture.csproj'
$sourceItems = foreach ($source in $Sources) {
    $file = [System.Security.SecurityElement]::Escape((Resolve-Path (Join-Path $RepositoryRoot $source)).Path)
    "    <Compile Include=""$file"" />"
}
$core = [System.Security.SecurityElement]::Escape((Resolve-Path (Join-Path $GameRoot 'BepInEx/core')).Path)
[IO.File]::WriteAllText($project, @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="$core/0Harmony.dll;$core/Mono*.dll" />
$($sourceItems -join [Environment]::NewLine)
  </ItemGroup>
</Project>
"@)
& dotnet run --project $project -c Debug -p:NuGetAudit=false --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw "$Fixture fixture failed" }
