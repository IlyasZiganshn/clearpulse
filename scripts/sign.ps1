<#
.SYNOPSIS
    Authenticode code-signing helper for ClearPulse binaries and MSI installer.
.DESCRIPTION
    Signs target files using Windows SDK signtool.exe with SHA-256 and RFC 3161 timestamping.
    Never generates fake certificates; if no certificate is provided, skips signing and reports UNSIGNED.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$TargetPaths,

    [string]$SignToolPath = "",
    [string]$CertThumbprint = "",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [string]$Description = "ClearPulse"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($CertThumbprint) -and [string]::IsNullOrWhiteSpace($PfxPath)) {
    Write-Warning "No signing certificate supplied (-CertThumbprint or -PfxPath). Output remains UNSIGNED."
    return $false
}

if ([string]::IsNullOrWhiteSpace($SignToolPath)) {
    $cmd = Get-Command "signtool.exe" -ErrorAction SilentlyContinue
    if ($cmd) {
        $SignToolPath = $cmd.Source
    } else {
        $kits = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName | Select-Object -Last 1
        if ($kits) { $SignToolPath = $kits.FullName }
    }
}

if ([string]::IsNullOrWhiteSpace($SignToolPath) -or -not (Test-Path $SignToolPath)) {
    throw "signtool.exe not found. Install Windows 10/11 SDK or specify -SignToolPath."
}

foreach ($file in $TargetPaths) {
    if (-not (Test-Path $file)) {
        throw "Signing target does not exist: $file"
    }

    $args = @("sign", "/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256", "/d", $Description)
    if (-not [string]::IsNullOrWhiteSpace($CertThumbprint)) {
        $args += @("/sha1", $CertThumbprint, "/sm")
    } else {
        $args += @("/f", $PfxPath)
        if (-not [string]::IsNullOrWhiteSpace($PfxPassword)) {
            $args += @("/p", $PfxPassword)
        }
    }
    $args += $file

    Write-Host "Signing $file ..."
    & $SignToolPath @args
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed for $file with exit code $LASTEXITCODE"
    }

    & $SignToolPath verify /pa /all $file
    if ($LASTEXITCODE -ne 0) {
        throw "Signature verification failed for $file"
    }
}

return $true
