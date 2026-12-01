# Builds a portable archive for moving FlySky FPV to another Windows PC:
# program, vJoy installer, current settings + calibration, sources, installer script.
Set-Location $PSScriptRoot
.\build.ps1
$ver = (Get-Item .\FlySkyPPM.exe).VersionInfo.FileVersion -replace '\.0$', ''
$out = Join-Path (Split-Path $PSScriptRoot) "FlySky-FPV-$ver"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out, "$out\Program", "$out\vJoy", "$out\Settings", "$out\Source" | Out-Null

Copy-Item .\FlySkyPPM.exe, .\fpv.ico "$out\Program"
Copy-Item (Join-Path (Split-Path $PSScriptRoot) 'vjoy-install\vJoySetup*.exe') "$out\vJoy"
foreach ($f in 'settings.txt', 'calibration.txt') { $p = Join-Path $env:APPDATA "FlySky FPV\$f"; if (Test-Path $p) { Copy-Item $p "$out\Settings" } }
Copy-Item *.cs, build.ps1, make-package.ps1, make-icon.ps1, fpv.ico "$out\Source"
Copy-Item .\package "$out\Source\package" -Recurse

# Windows PowerShell 5.1 needs a BOM to read Cyrillic in .ps1
$utf8bom = New-Object System.Text.UTF8Encoding($true)
[IO.File]::WriteAllText("$out\install.ps1", [IO.File]::ReadAllText("$PSScriptRoot\package\install.ps1"), $utf8bom)
[IO.File]::WriteAllText("$out\README.txt", [IO.File]::ReadAllText("$PSScriptRoot\package\README.txt"), $utf8bom)
[IO.File]::WriteAllText("$out\Install.cmd", "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0install.ps1`"`r`n", [Text.Encoding]::ASCII)

$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$out\*" -DestinationPath $zip
Remove-Item $out -Recurse -Force
"archive: $zip  ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
