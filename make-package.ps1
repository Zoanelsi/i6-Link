# Builds a release:
#   i6-Link-Setup-<ver>.exe  - the one-file installer (program + vJoy driver), e.g. for GitHub
#   i6-Link-<ver>.zip        - for moving to another PC: installer + your settings/calibration + sources
Set-Location $PSScriptRoot
.\build-setup.ps1
$ver = (Get-Item .\i6Link.exe).VersionInfo.FileVersion -replace '\.0$', ''
$root = Split-Path $PSScriptRoot
$setup = Join-Path $root "i6-Link-Setup-$ver.exe"
Copy-Item .\Setup\i6-Link-Setup.exe $setup -Force

$out = Join-Path $root "i6-Link-$ver"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out, "$out\Settings", "$out\Source", "$out\Source\Setup" | Out-Null
Copy-Item .\Setup\i6-Link-Setup.exe "$out\i6-Link-Setup.exe"
foreach ($f in 'settings.txt', 'calibration.txt') { $p = Join-Path $env:APPDATA "i6 Link\$f"; if (Test-Path $p) { Copy-Item $p "$out\Settings" } }
Copy-Item *.cs, build.ps1, build-setup.ps1, make-package.ps1, make-icon.ps1, fpv.ico, AUTHORS.txt, LICENSE.txt "$out\Source"
Copy-Item AUTHORS.txt, LICENSE.txt $out
Copy-Item .\Setup\Setup.cs, .\Setup\setup.manifest "$out\Source\Setup"
# Windows needs a BOM to show Cyrillic in Notepad reliably
[IO.File]::WriteAllText("$out\README.txt", [IO.File]::ReadAllText("$PSScriptRoot\package\README.txt"), (New-Object System.Text.UTF8Encoding($true)))

$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$out\*" -DestinationPath $zip
Remove-Item $out -Recurse -Force
# checksums: published next to the downloads, so anyone can check a file is the original and was not altered
$sums = Join-Path $root "i6-Link-$ver-SHA256.txt"
(Get-FileHash $setup, $zip -Algorithm SHA256 | ForEach-Object { $_.Hash.ToLower() + "  " + (Split-Path $_.Path -Leaf) }) -join "`r`n" | Set-Content $sums -Encoding ASCII
"checksums: $sums"
"installer: $setup  ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
"archive:   $zip  ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
