<#
.SYNOPSIS
    Reproducible Release build, self-contained x64 publish, MSI installer build, and manifest generator for ClearPulse.
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [ValidatePattern("^[A-Za-z0-9_-]+$")][string]$OutputName = "release",
    [string]$Publisher = "Ilyas Ziganshin",
    [string]$Copyright = "Copyright (c) 2026 Ilyas Ziganshin",
    [string]$DotNetExe = "",
    [string]$WixExe = "",
    [string]$CertThumbprint = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot "Directory.Build.props") -Raw)).Project.PropertyGroup.VersionPrefix
}
$slnPath = Join-Path $repoRoot "ClearPulse.sln"
$appCsproj = Join-Path $repoRoot "src\ClearPulse.App\ClearPulse.App.csproj"
$wxsPath = Join-Path $repoRoot "installer\wix\Package.wxs"
$licensePath = Join-Path $repoRoot "installer\wix\License.rtf"
$iconPath = Join-Path $repoRoot "src\ClearPulse.App\Assets\ClearPulse.ico"
$signScript = Join-Path $PSScriptRoot "sign.ps1"

if ([string]::IsNullOrWhiteSpace($DotNetExe)) {
    $cmd = Get-Command "dotnet.exe" -ErrorAction SilentlyContinue
    if ($cmd) { $DotNetExe = $cmd.Source }
}
if ([string]::IsNullOrWhiteSpace($DotNetExe) -or -not (Test-Path $DotNetExe)) {
    throw "dotnet.exe not found on PATH. Supply -DotNetExe."
}

$dotnetDir = Split-Path -Parent $DotNetExe
$env:DOTNET_ROOT = $dotnetDir

if ([string]::IsNullOrWhiteSpace($WixExe)) {
    $cmdWix = Get-Command "wix.exe" -ErrorAction SilentlyContinue
    if ($cmdWix) { $WixExe = $cmdWix.Source }
}
if ([string]::IsNullOrWhiteSpace($WixExe) -or -not (Test-Path $WixExe)) {
    throw "wix.exe not found on PATH. Install WiX Toolset v5 or supply -WixExe."
}

$releaseRoot = Join-Path $repoRoot "artifacts\$OutputName"
$publishDir = Join-Path $releaseRoot "app\win-x64"
$installerDir = Join-Path $releaseRoot "installer"
$msiPath = Join-Path $installerDir "ClearPulse-$Version-win-x64.msi"
$manifestPath = Join-Path $releaseRoot "release-manifest.json"

$numericVersion = ($Version -split '[-+]')[0]
if ($numericVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Unsupported version prefix in '$Version' (expected major.minor.build[-prerelease])."
}

if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.+-]+)?$') {
    throw "Invalid version '$Version'."
}
Write-Host "=== 1. Preparing release directories ==="
# Keep other installer versions, manifests and portable packages intact until the build succeeds.
if (Test-Path -LiteralPath $publishDir) {
    $resolved = (Resolve-Path -LiteralPath $publishDir).Path
    if ($resolved -ne (Join-Path $repoRoot "artifacts\$OutputName\app\win-x64")) { throw "Unexpected publish directory." }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir, $installerDir | Out-Null

$msbuildProps = @(
    "-p:Version=$Version",
    "-p:VersionPrefix=$numericVersion",
    "-p:AssemblyVersion=$numericVersion.0",
    "-p:FileVersion=$numericVersion.0",
    "-p:InformationalVersion=$Version",
    "-p:Company=$Publisher",
    "-p:Authors=$Publisher",
    "-p:Copyright=$Copyright"
)

if (-not $SkipTests) {
    Write-Host "=== 2. Running Release build & unit/integration test suite ==="
    & $DotNetExe restore $slnPath
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }

    & $DotNetExe build $slnPath -c Release --no-restore @msbuildProps
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed." }

    & $DotNetExe test $slnPath -c Release --no-build --verbosity normal
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed." }
}

Write-Host "=== 3. Publishing self-contained win-x64 Release ==="
& $DotNetExe publish $appCsproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $publishDir `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    @msbuildProps
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

# Remove any residual .pdb files if pulled from transitive packages
Get-ChildItem -Path $publishDir -Filter "*.pdb" -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force

$exePath = Join-Path $publishDir "ClearPulse.exe"
if (-not (Test-Path $exePath)) {
    throw "Published executable missing: $exePath"
}

Write-Host "=== 4. Authenticode signing check (Binaries) ==="
$signTargets = @($exePath) + @(
    Get-ChildItem -Path $publishDir -Filter "ClearPulse.*.dll" | Select-Object -ExpandProperty FullName
)
$binariesSigned = & $signScript `
    -TargetPaths $signTargets `
    -CertThumbprint $CertThumbprint `
    -PfxPath $PfxPath `
    -PfxPassword $PfxPassword `
    -TimestampUrl $TimestampUrl `
    -Description "ClearPulse"

Write-Host "=== 5. Building WiX v5 MSI Installer ==="
foreach ($extension in @("WixToolset.UI.wixext", "WixToolset.Util.wixext")) {
    $installed = @(& $WixExe extension list) + @(& $WixExe extension list -g)
    if (-not ($installed -match [regex]::Escape($extension))) {
        & $WixExe extension add "$extension/5.0.2"
        if ($LASTEXITCODE -ne 0) { throw "Failed to install $extension." }
    }
}
$artworkDir = Join-Path $releaseRoot 'artwork'
New-Item -ItemType Directory -Force -Path $artworkDir | Out-Null
& (Join-Path $repoRoot 'installer\wix\Artwork.ps1') -OutputDirectory $artworkDir
& $WixExe build $wxsPath `
    -arch x64 `
    -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext `
    -d "ProductVersion=$numericVersion" `
    -d "PublisherName=$Publisher" `
    -d "PublishDir=$publishDir" `
    -d "ArtworkDir=$artworkDir" `
    -d "IconPath=$iconPath" `
    -d "LicensePath=$licensePath" `
    -out $msiPath
if ($LASTEXITCODE -ne 0) { throw "wix build failed." }

Write-Host "=== 6. Authenticode signing check (Installer) ==="
$msiSigned = & $signScript `
    -TargetPaths @($msiPath) `
    -CertThumbprint $CertThumbprint `
    -PfxPath $PfxPath `
    -PfxPassword $PfxPassword `
    -TimestampUrl $TimestampUrl `
    -Description "ClearPulse Setup"

Write-Host "=== 7. Writing Release Manifest ==="
$pubFiles = Get-ChildItem -Path $publishDir -File -Recurse
$totalAppBytes = ($pubFiles | Measure-Object -Property Length -Sum).Sum
$exeHash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash
$msiHash = (Get-FileHash -Path $msiPath -Algorithm SHA256).Hash

$manifest = [ordered]@{
    product        = "ClearPulse"
    version        = $Version
    publisher      = $Publisher
    buildDateUtc   = (Get-Date).ToUniversalTime().ToString("O")
    runtime        = ".NET 10.0 (net10.0-windows10.0.19041.0)"
    architecture   = "win-x64"
    deploymentType = "Self-Contained WPF + WiX v5 MSI"
    signed         = [bool]($binariesSigned -and $msiSigned)
    appFileCount   = $pubFiles.Count
    appTotalBytes  = $totalAppBytes
    exeSha256      = $exeHash
    installerFile  = (Split-Path -Leaf $msiPath)
    installerBytes = (Get-Item $msiPath).Length
    installerSha256 = $msiHash
}

Write-Host "=== 8. Packaging portable archive and checksums ==="
$portablePath = Join-Path $installerDir "ClearPulse-$Version-win-x64-portable.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archiveTemp = "$portablePath.$([guid]::NewGuid().ToString('N')).tmp"
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($publishDir, $archiveTemp)
    Move-Item -LiteralPath $archiveTemp -Destination $portablePath -Force
} finally {
    if (Test-Path -LiteralPath $archiveTemp) { Remove-Item -LiteralPath $archiveTemp }
}

$checksumTargets = @($msiPath, $portablePath)
$checksumPath = Join-Path $releaseRoot "SHA256SUMS.txt"
$checksumLines = foreach ($target in $checksumTargets) {
    $hash = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
    "{0}  {1}" -f $hash, (Split-Path -Leaf $target)
}
$checksumLines | Set-Content -Path $checksumPath -Encoding ASCII

# Fold the portable artefacts into the manifest so consumers can verify both downloads.
$manifest.portableFile = Split-Path -Leaf $portablePath
$manifest.portableBytes = (Get-Item $portablePath).Length
$manifest.portableSha256 = (Get-FileHash -Path $portablePath -Algorithm SHA256).Hash
$manifest.checksumsFile = Split-Path -Leaf $checksumPath
$manifest | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

Write-Host "Release packaging completed successfully:"
Write-Host "  App Dir:   $publishDir"
Write-Host "  Installer: $msiPath"
Write-Host "  Portable:  $portablePath"
Write-Host "  Checksums: $checksumPath"
Write-Host "  Manifest:  $manifestPath"
Write-Host "  Signed:    $($manifest.signed)"
