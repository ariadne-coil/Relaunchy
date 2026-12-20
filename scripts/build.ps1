# SPDX-License-Identifier: GPL-2.0-or-later
<#
.SYNOPSIS
    Tests Relaunchy and puts the finished program into dist\Relaunchy, and into a zip file next to it.
.PARAMETER SelfContained
    Include the .NET runtime, so that it need not be installed. Downloads about 100 MB of packages from nuget.org the first time.
.PARAMETER Installer
    Also make the installer. Implies -SelfContained and needs Inno Setup 6.6 or later (https://jrsoftware.org/isinfo.php).
.PARAMETER SkipTests
    Do not run the tests first.
#>
[CmdletBinding()]
param([switch] $SelfContained, [switch] $Installer, [switch] $SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
function Invoke-Dotnet { & dotnet @args; if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed" } }

if ($Installer) {
    $SelfContained = $true
    $compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $compiler) { throw 'Inno Setup 6 is not installed. Get it from https://jrsoftware.org/isinfo.php, or build without -Installer.' }
}

if (-not $SkipTests) { Invoke-Dotnet run --project (Join-Path $root 'tests\Relaunchy.Tests') }

$out = Join-Path $root 'dist\Relaunchy'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
$options = @(if ($SelfContained) { '--self-contained', '-r', 'win-x64', '-p:PublishReadyToRun=true' } else { '--no-self-contained' })
Invoke-Dotnet publish (Join-Path $root 'src\Relaunchy') -c Release -o $out --nologo -p:DebugType=none @options
Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'README.md') $out
Copy-Item (Join-Path $root 'docs') $out -Recurse

if ($SelfContained) {
    # The runtime's own licenses have to come along with it.
    $packages = (& dotnet nuget locals global-packages --list) -replace '^global-packages:\s*'
    foreach ($framework in (Get-Content -Raw (Join-Path $out 'Relaunchy.runtimeconfig.json') | ConvertFrom-Json).runtimeOptions.includedFrameworks) {
        $licenses = Join-Path $out "licenses\$($framework.name)"
        [void] (New-Item -ItemType Directory -Force $licenses)
        $found = Get-ChildItem (Join-Path $packages "$($framework.name).runtime.win-x64\$($framework.version)") -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
        if (-not $found) { throw "The license of $($framework.name) was not found." }
        $found | Copy-Item -Destination $licenses
    }
}

$version = (Get-Item (Join-Path $out 'Relaunchy.exe')).VersionInfo.ProductVersion -replace '\+.*'
$zip = Join-Path $root "dist\Relaunchy-$version.zip"
Compress-Archive -Path $out -DestinationPath $zip -Force
Write-Host "Done: $zip"

if ($Installer) {
    & $compiler /Qp "/DVersion=$version" (Join-Path $root 'installer\Relaunchy.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
    Write-Host "Done: $(Join-Path $root "dist\Relaunchy-$version-setup.exe")"
}
