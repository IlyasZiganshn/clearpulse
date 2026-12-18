<#
Run from an elevated shell on a Windows test machine without ClearPulse installed.
Verifies both shortcut choices, a path with spaces, the EXE version and uninstall.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Msi)

$ErrorActionPreference = 'Stop'
$msiFile = (Resolve-Path -LiteralPath $Msi).Path
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($msiFile, 0)
$query = $db.OpenView("SELECT * FROM Property")
$query.Execute()
$properties = @{}
while ($row = $query.Fetch()) { $properties[$row.StringData(1)] = $row.StringData(2) }
$query.Close()
if ($properties.ProductName -ne 'ClearPulse' -or $properties.UpgradeCode -ne '{9A6E7D4B-2F1E-4C8A-B3D5-81E9C4F7A210}') {
    throw 'Expected a ClearPulse MSI.'
}

$desktop = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'ClearPulse.lnk'
$menu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'ClearPulse\ClearPulse.lnk'
$locationKey = 'HKLM:\Software\ClearPulse\Installer'
if ($installer.RelatedProducts($properties.UpgradeCode).Count -or (Test-Path $desktop) -or
    (Test-Path $menu) -or (Test-Path $locationKey)) {
    throw 'Use a clean test machine. ClearPulse or one of its shortcuts is already present.'
}

$root = Join-Path $PSScriptRoot "..\..\artifacts\installer-test"
New-Item -ItemType Directory -Path $root -Force | Out-Null
$root = (Resolve-Path $root).Path
$shell = New-Object -ComObject WScript.Shell
foreach ($withDesktop in 0, 1) {
    $path = Join-Path $root ("ClearPulse Test " + [guid]::NewGuid().ToString("N"))
    $exe = Join-Path $path 'ClearPulse.exe'
    $log = Join-Path $root "install-$withDesktop.log"
    $withMenu = 1 - $withDesktop
    $arguments = "/i ""$msiFile"" /qn /norestart INSTALLFOLDER=""$path"" DESKTOP_SHORTCUT=$withDesktop STARTMENU_SHORTCUT=$withMenu /l*v ""$log"""
    $process = Start-Process msiexec.exe -ArgumentList $arguments -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "Install failed ($($process.ExitCode)). See $log" }
    try {
        if ((Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne "$($properties.ProductVersion).0") {
            throw "Unexpected version at $exe"
        }
        if ((Get-ItemPropertyValue $locationKey Location).TrimEnd('\') -ne $path) { throw 'Incorrect install folder' }
        if ((Test-Path $desktop) -ne [bool]$withDesktop -or (Test-Path $menu) -ne [bool]$withMenu) {
            throw "Unexpected shortcut selection. See $log"
        }
        $shortcut = if ($withDesktop) { $desktop } else { $menu }
        if ($shell.CreateShortcut($shortcut).TargetPath -ne $exe) { throw 'Shortcut target does not match.' }
    } finally {
        $uninstall = Start-Process msiexec.exe -ArgumentList "/x $($properties.ProductCode) /qn /norestart" -Wait -PassThru -WindowStyle Hidden
        if ($uninstall.ExitCode -ne 0) { throw "Uninstall failed ($($uninstall.ExitCode))." }
    }
    if ((Test-Path $exe) -or (Test-Path $menu) -or (Test-Path $desktop) -or (Test-Path $locationKey)) {
        throw 'Uninstall left an executable, shortcut or registry marker.'
    }
    Write-Output "Passed install and uninstall with desktop=$withDesktop and start menu=$withMenu"
}
