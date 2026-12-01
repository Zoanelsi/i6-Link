# Builds FlySkyPPM.exe (and optionally installs it into %LOCALAPPDATA%\Programs\FlySky FPV)
param([switch]$Install)
Set-Location $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /unsafe /win32icon:fpv.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  /out:FlySkyPPM.exe Engine.cs Audio.cs Ppm.cs VJoy.cs D2D.cs MainForm.cs CalibForm.cs AxesForm.cs WizardForm.cs Tray.cs Brand.cs Theme.cs AssemblyInfo.cs
if ($LASTEXITCODE) { throw "build failed" }
if ($Install) {
    $dst = Join-Path $env:LOCALAPPDATA 'Programs\FlySky FPV'
    New-Item -ItemType Directory -Force $dst | Out-Null
    Get-Process FlySkyPPM -ErrorAction SilentlyContinue | Stop-Process -Confirm:$false; Start-Sleep 1
    Copy-Item .\FlySkyPPM.exe, .\fpv.ico -Destination $dst -Force
    Start-Process "$dst\FlySkyPPM.exe" -WorkingDirectory $dst
    "installed to $dst"
}
