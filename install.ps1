<#
.SYNOPSIS
    Installs the latest (or a specific) ClearPulse release on Windows 10/11 x64.

.DESCRIPTION
    Downloads the MSI (or the portable ZIP with -Portable) from GitHub Releases, verifies its
    SHA-256 checksum against the release's published SHA256SUMS.txt, and installs it. Nothing is
    executed that has not been checksum-verified.

    This script talks to github.com directly and never calls the GitHub API, so it is not subject
    to unauthenticated rate limits.

    One-line install:
        irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1 | iex

.PARAMETER Version
    Release to install, without the leading v (for example 1.0.0). Defaults to the latest release.

.PARAMETER Portable
    Download the portable ZIP and extract it instead of running the installer. Needs no elevation.

.PARAMETER InstallDir
    Target directory for -Portable. Defaults to %LOCALAPPDATA%\Programs\ClearPulse.

.PARAMETER Repo
    Repository in owner/name form. Override only for forks.

.PARAMETER NoLaunch
    Do not start ClearPulse after a portable install.

.PARAMETER Force
    Run silently with default MSI options, skipping the confirmation prompt and elevation check.

.EXAMPLE
    irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1 | iex

.EXAMPLE
    .\install.ps1 -Portable -InstallDir C:\Tools\ClearPulse

.EXAMPLE
    .\install.ps1 -Version 1.0.0 -Force
#>
[CmdletBinding()]
param(
    [string]$Version = "latest",
    [switch]$Portable,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Programs\ClearPulse"),
    [string]$Repo = "IlyasZiganshn/clearpulse",
    [switch]$NoLaunch,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Windows PowerShell 5.1 still negotiates TLS 1.0 on older builds; GitHub requires 1.2+.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Write-Step([string]$Message) {
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Resolve-ReleaseTag([string]$Repository, [string]$RequestedVersion) {
    if ($RequestedVersion -ne "latest") {
        if ($RequestedVersion.StartsWith("v")) { return $RequestedVersion }
        return "v$RequestedVersion"
    }

    # github.com/<repo>/releases/latest redirects to /releases/tag/<tag>. Reading the redirect
    # keeps the GitHub API (and its unauthenticated rate limit) out of the install path entirely.
    $url = "https://github.com/$Repository/releases/latest"
    $tag = $null

    try {
        $request = [System.Net.HttpWebRequest]::Create($url)
        $request.Method = "HEAD"
        $request.AllowAutoRedirect = $false
        $request.UserAgent = "ClearPulse-Installer"
        $request.Timeout = 30000
        $response = $request.GetResponse()
        try {
            $location = $response.Headers["Location"]
        } finally {
            $response.Close()
        }
        if ($location) { $tag = ($location.TrimEnd("/") -split "/")[-1] }
    } catch [System.Net.WebException] {
        $failedResponse = $_.Exception.Response
        if ($failedResponse -and $failedResponse.Headers["Location"]) {
            $tag = ($failedResponse.Headers["Location"].TrimEnd("/") -split "/")[-1]
        } else {
            $status = if ($failedResponse) { [int]$failedResponse.StatusCode } else { "none" }
            throw "Could not resolve the latest ClearPulse release from github.com/$Repository (HTTP $status). Check the repository name and your connection, or pass -Version explicitly."
        }
    }

    if ([string]::IsNullOrWhiteSpace($tag) -or -not $tag.StartsWith("v")) {
        throw "Could not determine the latest release tag from $url (got '$tag'). More than one release redirect, or the release is a draft."
    }
    return $tag
}

function Save-Url([string]$Url, [string]$Destination) {
    $previousProgress = $ProgressPreference
    $ProgressPreference = "SilentlyContinue"   # the per-chunk progress bar badly slows large downloads
    try {
        Invoke-WebRequest -Uri $Url -OutFile $Destination -UseBasicParsing -TimeoutSec 900
    } catch {
        throw "Download failed: $Url`n$($_.Exception.Message)"
    } finally {
        $ProgressPreference = $previousProgress
    }
}

function Assert-Checksum([string]$FilePath, [string]$ChecksumUrl) {
    $checksumFile = Join-Path ([IO.Path]::GetTempPath()) ("clearpulse-sums-" + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".txt")
    try {
        Save-Url $ChecksumUrl $checksumFile
    } catch {
        throw "Checksum list could not be downloaded, so the download cannot be verified: $ChecksumUrl"
    }
    $fileName = Split-Path -Leaf $FilePath
    $entry = Get-Content $checksumFile | Where-Object { $_ -match [regex]::Escape($fileName) } | Select-Object -First 1
    if (-not $entry) {
        throw "No checksum entry for $fileName in the release's SHA256SUMS.txt."
    }
    $expected = ($entry -split '\s+')[0].ToLowerInvariant()
    $actual = (Get-FileHash -Path $FilePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected) {
        throw "Checksum mismatch for ${fileName} - the download is corrupt or has been tampered with.`n  expected: $expected`n  actual:   $actual"
    }
    Write-Host "    SHA-256 verified: $actual" -ForegroundColor Green
    Remove-Item $checksumFile -Force -ErrorAction SilentlyContinue
}

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# --- Preconditions ------------------------------------------------------------------

if (-not [Environment]::Is64BitOperatingSystem) {
    throw "ClearPulse requires 64-bit Windows 10 or 11."
}
$osBuild = [Environment]::OSVersion.Version
if ($osBuild.Major -lt 10) {
    throw "ClearPulse requires Windows 10 or later (detected $osBuild)."
}

Write-Step "Resolving ClearPulse release ($Version) from $Repo"
$tag = Resolve-ReleaseTag $Repo $Version
$versionNumber = $tag.TrimStart("v")
$releaseBaseUrl = if ($Version -eq "latest") {
    "https://github.com/$Repo/releases/latest/download"
} else {
    "https://github.com/$Repo/releases/download/$tag"
}
Write-Host "    found $tag"

$assetName = if ($Portable) {
    "ClearPulse-$versionNumber-win-x64-portable.zip"
} else {
    "ClearPulse-$versionNumber-win-x64.msi"
}
$assetUrl = "$releaseBaseUrl/$assetName"
$checksumUrl = "$releaseBaseUrl/SHA256SUMS.txt"

# --- Preconditions that depend on the chosen mode -----------------------------------

if (-not $Portable -and -not (Test-Administrator) -and -not $Force) {
    Write-Host ""
    Write-Warning "The MSI installer needs administrator rights."
    Write-Host "    Re-run this from an elevated PowerShell window, or use -Portable for a"
    Write-Host "    per-user install that needs no elevation:"
    Write-Host "      irm https://github.com/$Repo/releases/latest/download/install.ps1 -OutFile install.ps1; .\install.ps1 -Portable"
    Write-Host ""
    throw "Elevation required."
}

# --- Confirmation -------------------------------------------------------------------

if (-not $Force) {
    Write-Host ""
    Write-Host "  ClearPulse $versionNumber" -ForegroundColor White
    if ($Portable) {
        Write-Host "  Installs to: $InstallDir (portable - no installer, no registry entries)"
    } else {
        Write-Host "  The MSI setup wizard lets you choose a folder and shortcuts."
    }
    Write-Host "  Download:    $assetName"
    Write-Host ""
    $answer = Read-Host "Continue? [Y/n]"
    # Cancel only on an explicit no. Enter, "y", or anything else not starting with n proceeds,
    # which keeps the prompt behaving the same regardless of the user's keyboard layout.
    if ($answer -and $answer.Trim() -match '^(n|no)$') {
        Write-Host "Cancelled."
        return
    }
}

$workDir = Join-Path ([IO.Path]::GetTempPath()) ("clearpulse-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $workDir -Force | Out-Null

try {
    $downloaded = Join-Path $workDir $assetName
    Write-Step "Downloading $assetName"
    Save-Url $assetUrl $downloaded
    Write-Host "    $([math]::Round((Get-Item $downloaded).Length / 1MB, 1)) MB"
    Assert-Checksum $downloaded $checksumUrl

    if ($Portable) {
        Write-Step "Extracting to $InstallDir"
        if (Test-Path -LiteralPath $InstallDir) {
            if (!(Test-Path -LiteralPath (Join-Path $InstallDir "ClearPulse.exe")) -and
                (Get-ChildItem -LiteralPath $InstallDir -Force | Select-Object -First 1)) {
                throw "Choose an empty folder or an existing ClearPulse installation."
            }
            if (Get-Process ClearPulse -ErrorAction SilentlyContinue) {
                throw "Close ClearPulse before updating it."
            }
        }
        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
        Expand-Archive -Path $downloaded -DestinationPath $InstallDir -Force

        $exePath = Join-Path $InstallDir "ClearPulse.exe"
        if (-not (Test-Path $exePath)) {
            throw "Extraction completed but ClearPulse.exe is missing from $InstallDir."
        }
        Write-Host ""
        Write-Host "ClearPulse $versionNumber installed to $InstallDir" -ForegroundColor Green
        Write-Host "Uninstall by deleting that folder."
        if (-not $NoLaunch) {
            Write-Step "Starting ClearPulse"
            Start-Process -FilePath $exePath
        }
        return
    }

    Write-Step "Installing ClearPulse $versionNumber"
    $logPath = Join-Path $workDir "install.log"
    $msiArgs = @("/i", "`"$downloaded`"", "/norestart", "/l*v", "`"$logPath`"")
    if ($Force) { $msiArgs += "/qn" }
    $installer = Start-Process -FilePath "msiexec.exe" -ArgumentList $msiArgs -Wait -PassThru
    if ($installer.ExitCode -eq 1602) { Write-Host "Installation cancelled."; return }
    if ($installer.ExitCode -ne 0 -and $installer.ExitCode -ne 3010) {
        # Keep the log around so the user can see why it failed.
        $keptLog = Join-Path ([IO.Path]::GetTempPath()) "clearpulse-install.log"
        Copy-Item $logPath $keptLog -Force -ErrorAction SilentlyContinue
        Write-Host ""
        Write-Host "Installation failed (msiexec exit code $($installer.ExitCode))." -ForegroundColor Red
        Write-Host "Log copied to: $keptLog"
        throw "msiexec returned $($installer.ExitCode)."
    }
    if ($installer.ExitCode -eq 3010) {
        Write-Host "Installed. A restart is required to finish." -ForegroundColor Yellow
    }

    $location = Get-ItemPropertyValue -LiteralPath "HKLM:\Software\ClearPulse\Installer" -Name Location -ErrorAction SilentlyContinue
    if (-not $location) { $location = Join-Path $env:ProgramFiles "ClearPulse" }
    $installedExe = Join-Path $location "ClearPulse.exe"
    if (Test-Path $installedExe) {
        Write-Host ""
        Write-Host "ClearPulse $versionNumber installed to $location" -ForegroundColor Green
        Write-Host "Uninstall from Settings > Apps."
    } else {
        Write-Warning "msiexec reported success but $installedExe was not found."
    }
} finally {
    Remove-Item $workDir -Recurse -Force -ErrorAction SilentlyContinue
}
