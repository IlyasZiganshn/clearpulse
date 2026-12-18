<#
.SYNOPSIS
    Creates the ClearPulse GitHub repository, pushes the code, and triggers the first release.

.DESCRIPTION
    Run this once, from the repository root. It verifies the local state, creates the repository on
    GitHub (or reuses an existing one), applies the metadata that makes the project discoverable,
    pushes main, and pushes the version tag that starts the Release workflow.

    Requirements: GitHub CLI (`gh`) installed and authenticated (`gh auth login`).

.PARAMETER Repo
    Target repository in owner/name form.

.PARAMETER Version
    Version to tag and release. Must match the CHANGELOG heading and Directory.Build.props.

.PARAMETER Private
    Create the repository as private. The default is public.

.PARAMETER SkipTag
    Push the code but do not create a version tag, so no release is published yet.

.EXAMPLE
    .\scripts\publish.ps1

.EXAMPLE
    .\scripts\publish.ps1 -Repo "MyUser/clearpulse" -Version 1.0.0
#>
[CmdletBinding()]
param(
    [string]$Repo = "IlyasZiganshn/clearpulse",
    [string]$Version = "",
    [switch]$Private,
    [switch]$SkipTag
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Assert-Command([string]$Name, [string]$Hint) {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "$Name was not found on PATH. $Hint"
    }
}

# --- Preconditions ------------------------------------------------------------------

Write-Step "Checking prerequisites"

Assert-Command "gh" "Install it with: winget install --id GitHub.cli   then run: gh auth login"
Assert-Command "git" "Install Git for Windows."

& gh auth status --hostname github.com *> $null
if ($LASTEXITCODE -ne 0) {
    throw "GitHub CLI is not authenticated. Run: gh auth login"
}
$viewer = (& gh api user --jq .login).Trim()
Write-Host "    authenticated as $viewer"

$repoRoot = (& git rev-parse --show-toplevel).Trim()
if ((Resolve-Path $repoRoot).Path -ne (Resolve-Path $PSScriptRoot\..).Path) {
    throw "Run this script from the ClearPulse repository root."
}
Push-Location $repoRoot
try {
    $branch = (& git rev-parse --abbrev-ref HEAD).Trim()
    if ($branch -ne "main") {
        throw "You are on '$branch'. Switch to main first: git branch -M main"
    }

    $dirty = (& git status --porcelain)
    if ($dirty) {
        throw "The working tree has uncommitted changes. Commit or stash them first:`n$dirty"
    }
    Write-Host "    working tree clean, on main"

    # The version must exist in the places users can see it, or the release notes come out empty
    # and the binary reports a different number than the tag.
    $props = Get-Content (Join-Path $repoRoot "Directory.Build.props") -Raw -Encoding utf8
    if (-not $Version) { $Version = ([xml]$props).Project.PropertyGroup.VersionPrefix }
    if ($props -notmatch [regex]::Escape("<VersionPrefix>$Version</VersionPrefix>")) {
        throw "Directory.Build.props does not declare VersionPrefix $Version. Bump it, or pass the matching -Version."
    }
    if (-not (Test-Path (Join-Path $repoRoot "CHANGELOG.md"))) {
        throw "CHANGELOG.md is missing; the release notes are generated from it."
    }
    if (-not ((Get-Content (Join-Path $repoRoot "CHANGELOG.md") -Raw -Encoding utf8) -match "##\s+\[?v?$([regex]::Escape($Version))\]?")) {
        throw "CHANGELOG.md has no section for $Version; the release would have no notes."
    }
    Write-Host "    version $Version is consistent between props, changelog and this run"

    # --- Repository -------------------------------------------------------------------

    $owner = $Repo.Split("/")[0]
    $existed = $true
    & gh repo view $Repo *> $null
    if ($LASTEXITCODE -ne 0) {
        $existed = $false
    }

    if ($existed) {
        Write-Step "$Repo already exists on GitHub; reusing it"
    } else {
        Write-Step "Creating $Repo on GitHub"
        $visibility = if ($Private) { "--private" } else { "--public" }
        & gh repo create $Repo $visibility `
            --source . `
            --remote origin `
            --description "Windows maintenance, cleanup and optimization for Windows 10/11 - native WPF, no telemetry, verified backups before every change" `
            --push
        if ($LASTEXITCODE -ne 0) { throw "gh repo create failed." }
    }

    Write-Step "Applying repository metadata"
    $topics = "windows,windows-11,cleanup,disk-cleaner,system-maintenance,wpf,dotnet,mvvm,utility,registry-backup,russian,desktop-app"
    & gh repo edit $Repo `
        --description "Windows maintenance, cleanup and optimization for Windows 10/11 - native WPF, no telemetry, verified backups before every change" `
        --homepage "https://github.com/$Repo/releases/latest" `
        --add-topic $topics `
        --enable-issues `
        --enable-wiki=false `
        --enable-projects=false
    if ($LASTEXITCODE -ne 0) { Write-Warning "Some repository metadata could not be applied; set it in the web UI." }

    # --- Push -------------------------------------------------------------------------

    $remotes = (& git remote) -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ }
    if ($remotes -notcontains "origin") {
        Write-Step "Adding the origin remote"
        & git remote add origin "https://github.com/$Repo.git"
    } else {
        & git remote set-url origin "https://github.com/$Repo.git"
    }

    Write-Step "Pushing main to origin"
    & git push --set-upstream origin main
    if ($LASTEXITCODE -ne 0) { throw "git push failed." }

    if ($SkipTag) {
        Write-Step "Skipping the version tag (-SkipTag)"
        Write-Host "    Code is published. Tag later with: git tag v$Version; git push origin v$Version"
        return
    }

    # --- Release ----------------------------------------------------------------------

    $tagName = "v$Version"
    $existingTag = (& git tag --list $tagName)
    if ($existingTag) {
        Write-Warning "Tag $tagName already exists locally; pushing it unchanged."
    } else {
        Write-Step "Tagging $tagName and pushing it to start the release build"
        & git tag -a $tagName -m "ClearPulse $Version"
        if ($LASTEXITCODE -ne 0) { throw "git tag failed." }
    }
    & git push origin $tagName
    if ($LASTEXITCODE -ne 0) { throw "Pushing the tag failed." }

    Write-Step "Done"
    Write-Host ""
    Write-Host "  Repository:  https://github.com/$Repo"
    Write-Host "  Actions:     https://github.com/$Repo/actions"
    Write-Host "  Release:     https://github.com/$Repo/releases/tag/$tagName  (appears when the build finishes)"
    Write-Host ""
    Write-Host "  Users then install with one line:"
    Write-Host "    irm https://github.com/$Repo/releases/latest/download/install.ps1 | iex" -ForegroundColor Green
    Write-Host ""
    Write-Host "  Next, in the web UI:"
    Write-Host "    1. Settings > General: set the description and topics if the CLI call above warned."
    Write-Host "    2. Settings > Security: enable Dependabot alerts and private vulnerability reporting."
    Write-Host "    3. Settings > Actions > General: keep 'Read and write permissions' off for the default"
    Write-Host "       token; the release workflow requests contents: write on its own."
    Write-Host "    4. Optional: Settings > Branches: protect main, requiring the CI check to pass."
} finally {
    Pop-Location
}
