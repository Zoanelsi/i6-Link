# Builds i6Link.exe (and optionally installs it into %LOCALAPPDATA%\Programs\i6 Link)
param([switch]$Install)
Set-Location $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /unsafe /win32icon:fpv.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  /out:i6Link.exe Engine.cs Audio.cs Ppm.cs VJoy.cs D2D.cs MainForm.cs CalibForm.cs AxesForm.cs WizardForm.cs SettingsForm.cs Tray.cs Brand.cs Lang.cs Theme.cs AssemblyInfo.cs
if ($LASTEXITCODE) { throw "build failed" }
if ($Install) {
    $dst = Join-Path $env:LOCALAPPDATA 'Programs\i6 Link'
    New-Item -ItemType Directory -Force $dst | Out-Null
    Get-Process i6Link -ErrorAction SilentlyContinue | Stop-Process -Confirm:$false; Start-Sleep 1
    Copy-Item .\i6Link.exe, .\fpv.ico -Destination $dst -Force
    Start-Process "$dst\i6Link.exe" -WorkingDirectory $dst
    "installed to $dst"
}
