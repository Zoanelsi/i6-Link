# Установка FlySky FPV на этот компьютер (запускается из "Install.cmd")
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
Write-Host "=== Установка FlySky FPV ===" -ForegroundColor Cyan

# 1. vJoy (виртуальный джойстик, без него игры не увидят пульт)
if (Test-Path "C:\Program Files\vJoy\x64\vJoyInterface.dll") {
    Write-Host "vJoy уже установлен."
} else {
    $setup = Get-ChildItem (Join-Path $here 'vJoy') -Filter 'vJoySetup*.exe' | Select-Object -First 1
    Write-Host "Устанавливаю vJoy... (Windows спросит разрешение - нажмите 'Да')"
    Start-Process $setup.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
    if (Test-Path "C:\Program Files\vJoy\x64\vJoyInterface.dll") { Write-Host "vJoy установлен." -ForegroundColor Green }
    else { Write-Host "vJoy не установился. Запустите установщик из папки vJoy вручную." -ForegroundColor Yellow }
}

# 2. Программа
$dst = Join-Path $env:LOCALAPPDATA 'Programs\FlySky FPV'
New-Item -ItemType Directory -Force $dst | Out-Null
Get-Process FlySkyPPM -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Copy-Item (Join-Path $here 'Program\*') $dst -Force
Write-Host "Программа скопирована в $dst"

# 3. Настройки и калибровка (только если на этом компьютере их ещё нет)
$data = Join-Path $env:APPDATA 'FlySky FPV'
New-Item -ItemType Directory -Force $data | Out-Null
foreach ($f in 'settings.txt', 'calibration.txt') {
    $src = Join-Path $here "Settings\$f"
    if ((Test-Path $src) -and -not (Test-Path (Join-Path $data $f))) { Copy-Item $src $data }
}
Write-Host "Настройки перенесены (если их ещё не было)."

# 4. Ярлык в меню Пуск
$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\FlySky FPV.lnk'
$sh = New-Object -ComObject WScript.Shell
$s = $sh.CreateShortcut($lnk); $s.TargetPath = "$dst\FlySkyPPM.exe"; $s.WorkingDirectory = $dst; $s.IconLocation = "$dst\fpv.ico"; $s.Save()
Write-Host "Ярлык добавлен в меню Пуск."

Start-Process "$dst\FlySkyPPM.exe" -WorkingDirectory $dst
Write-Host ""
Write-Host "Готово! Внизу окна программы выберите вход, к которому подключён кабель от пульта." -ForegroundColor Green
Write-Host "Нажмите Enter, чтобы закрыть это окно."
Read-Host | Out-Null
