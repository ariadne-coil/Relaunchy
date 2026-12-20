# SPDX-License-Identifier: GPL-2.0-or-later
<#
.SYNOPSIS
    Installs, updates and uninstalls Relaunchy for real and checks what is left. Made for the build machine: it refuses to run where Relaunchy is in use.
.PARAMETER Setup
    The installer to test.
#>
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $Setup)
$id = '{B03EB506-C9DD-4B86-9C84-18D6B67EE79B}_is1'
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'Programs\Relaunchy'
$exe = Join-Path $app 'Relaunchy.exe'
$settings = Join-Path $env:APPDATA 'Relaunchy'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Relaunchy.lnk'
$current = 'HKCU:\Software\Microsoft\Windows\CurrentVersion'
$log = Join-Path $env:TEMP 'relaunchy-setup.log'

function Assert([bool] $condition, [string] $what) {
    if ($condition) { Write-Host "ok    $what"; return }
    if (Test-Path $log) { Get-Content $log -Tail 60 | Write-Host }
    if (Test-Path (Join-Path $settings 'relaunchy.log')) { Get-Content (Join-Path $settings 'relaunchy.log') | Write-Host }
    throw "FAIL  $what"
}
function Wait-For([string] $what, [scriptblock] $condition) {
    $end = (Get-Date).AddSeconds(60)
    while (-not (& $condition) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 100 }
    Assert ([bool] (& $condition)) $what
}
# Not Start-Process -Wait, which would also wait for the Relaunchy that the installer starts.
function Invoke-Silently([string] $file, [string] $what) {
    $process = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru
    [void] $process.Handle
    Assert ($process.WaitForExit(180000) -and $process.ExitCode -eq 0) $what
}
function Get-Running { Get-Process Relaunchy -ErrorAction SilentlyContinue }
function Get-Autostart { (Get-ItemProperty "$current\Run" -ErrorAction SilentlyContinue).Relaunchy }

if ((Test-Path $app) -or (Test-Path $settings) -or (Get-Running)) { throw 'Relaunchy is already on this PC, and this test would remove it.' }
$version = ([xml] (Get-Content (Join-Path $PSScriptRoot '..\Directory.Build.props'))).Project.PropertyGroup.Version

Write-Host "`nA first installation"
Invoke-Silently $Setup 'the installer succeeds'
Assert (Test-Path $exe) 'the program is there'
Assert ((New-Object -ComObject WScript.Shell).CreateShortcut($shortcut).TargetPath -eq $exe) 'the Start menu has it'
Assert ((Get-ItemProperty "$current\Uninstall\$id").DisplayVersion -eq $version) "the list of installed apps has version $version"
Assert ((Get-Autostart) -eq "`"$exe`"") 'it starts with Windows'
Assert (Test-Path (Join-Path $app 'licenses\Microsoft.NETCore.App\LICENSE.TXT')) 'the license of the runtime is there'

Write-Host "`nThe installed program"
$first = Start-Process $exe -PassThru
Wait-For 'it runs and has scanned for programs' { Test-Path (Join-Path $settings 'catalog.bin') }
Assert (($first.Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName -eq (Join-Path $app 'coreclr.dll')) 'it uses the runtime that came with it'
$second = Start-Process $exe '/show' -PassThru; [void] $second.Handle
Assert ($second.WaitForExit(30000) -and $second.ExitCode -eq 0 -and -not $first.HasExited) 'a second start talks to the first'

Write-Host "`nAn update while it runs"
Remove-ItemProperty "$current\Run" -Name Relaunchy
$own = Join-Path $app 'skins\My skin\style.qss'
[void] (New-Item $own -Force)
[void] (New-Item "$current\Uninstall\Relaunchy" -Force)
[void] (New-Item (Join-Path $app 'install.ps1') -Force)
Invoke-Silently $Setup 'the installer succeeds again'
Assert $first.HasExited 'the old one was closed'
Wait-For 'the new one was started' { Get-Running }
Assert (-not (Get-Autostart)) 'autostart stays off when it was turned off'
Assert (Test-Path $own) 'a skin of the user survives'
Assert (-not (Test-Path "$current\Uninstall\Relaunchy") -and -not (Test-Path (Join-Path $app 'install.ps1'))) 'the old installation script is gone'

Write-Host "`nUninstalling while it runs"
Set-ItemProperty "$current\Run" -Name Relaunchy -Value "`"$exe`""
Wait-For 'it is ready' { (Get-Running).Count -eq 1 -and (Get-Running).Responding }
Invoke-Silently (Join-Path $app 'unins000.exe') 'the uninstaller succeeds'
Wait-For 'the list of installed apps no longer has it' { -not (Test-Path "$current\Uninstall\$id") }
Wait-For 'the program is gone' { -not (Test-Path $exe) -and -not (Test-Path (Join-Path $app 'unins000.exe')) }
Assert (-not (Get-Running)) 'it no longer runs'
Assert (-not (Test-Path $shortcut)) 'the Start menu no longer has it'
Assert (-not (Get-Autostart)) 'it no longer starts with Windows'
$left = @(Get-ChildItem $app -File -Recurse | ForEach-Object FullName)
Assert ($left.Count -eq 1 -and $left[0] -eq $own) "only the skin of the user is left$(if ($left.Count -ne 1) { ': ' + ($left -join ', ') })"
Assert (Test-Path (Join-Path $settings 'relaunchy.ini')) 'the settings are kept'
$errors = Join-Path $settings 'relaunchy.log' # Only there when something was logged.
Assert (-not ((Test-Path $errors) -and (Select-String -LiteralPath $errors -Pattern 'error' -Quiet))) 'no errors were logged'
