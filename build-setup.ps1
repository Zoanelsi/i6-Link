# Builds the one-file installer: Setup\i6-Link-Setup.exe (program + vJoy driver inside)
Set-Location $PSScriptRoot
& .\build.ps1
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$vjoy = Get-ChildItem ..\vjoy-install -Filter 'vJoySetup*.exe' | Select-Object -First 1
& "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /win32icon:fpv.ico /win32manifest:Setup\setup.manifest `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  "/resource:i6Link.exe,app.exe" "/resource:fpv.ico,app.ico" "/resource:$($vjoy.FullName),vjoy.exe" `
  /out:Setup\i6-Link-Setup.exe Setup\Setup.cs Lang.cs AssemblyInfo.cs
if ($LASTEXITCODE) { throw "setup build failed" }
"built Setup\i6-Link-Setup.exe ({0:0.0} MB)" -f ((Get-Item Setup\i6-Link-Setup.exe).Length / 1MB)
