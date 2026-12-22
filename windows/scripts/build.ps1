<#
.SYNOPSIS
    Builds the release app folder of UltraNote for Windows (docs/windows-release.md). pack.sh signs and packs it on a Mac.

.DESCRIPTION
    Publishes the app self-contained for x64 and leaves in <Out>:

      app/           the program folder, not signed
      version.txt    the version it was built with

    Needs the .NET 10 SDK and the web editor in build/editor. Uses no credentials. Runs in PowerShell 7 and Windows
    PowerShell 5.1.

.EXAMPLE
    ./windows/scripts/build.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Version,
    # A new or empty folder. Default: windows/artifacts/build/<Version>.
    [string]$Out
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$windows = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $windows "artifacts/build/$Version" }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
if ((Test-Path $Out) -and (Get-ChildItem $Out -Force | Select-Object -First 1)) { throw "$Out is not empty" }
$app = Join-Path $Out 'app'
New-Item -ItemType Directory -Force $app | Out-Null

& dotnet publish (Join-Path $windows 'src/UltraNote.App/UltraNote.App.csproj') -c Release -r win-x64 --self-contained `
    '-p:Platform=x64' "-p:Version=$Version" -o $app --nologo
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
foreach ($needed in 'UltraNote.exe', 'editor/index.html') {
    if (-not (Test-Path (Join-Path $app $needed))) { throw "the published app has no $needed" }
}
$built = (Get-Item (Join-Path $app 'UltraNote.exe')).VersionInfo.ProductVersion
if (($built -split '\+')[0] -ne $Version) { throw "the app says version $built, not $Version" }

# Last: without this file pack.sh refuses the folder.
[IO.File]::WriteAllText((Join-Path $Out 'version.txt'), $Version)
Write-Host "Built $Version`: $Out"
