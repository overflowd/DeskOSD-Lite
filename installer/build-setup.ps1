param(
    [string]$Version = "1.0.0",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$PublishDir = Join-Path $RepoRoot "publish-setup"
$IssPath = Join-Path $PSScriptRoot "DeskOSD-Lite.iss"

if (Test-Path $PublishDir) {
    Remove-Item -Recurse -Force $PublishDir
}

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }

Write-Host "Publishing DeskOSD-Lite v$Version (self-contained=$selfContained)..."
dotnet publish (Join-Path $RepoRoot "src\DeskOSD.Lite.App\DeskOSD.Lite.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:Version=$Version `
    -o $PublishDir

$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}

if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) was not found. Install it via 'winget install JRSoftware.InnoSetup' and re-run this script."
}

Write-Host "Building installer with Inno Setup..."
& $iscc "/DMyAppVersion=$Version" "/DPublishDir=$PublishDir" $IssPath
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

Write-Host "Installer created in $(Join-Path $RepoRoot 'dist')"
