@echo off
chcp 65001 >nul
set "WORK_DIR=%~dp0"
if "%WORK_DIR:~-1%"=="\" set "WORK_DIR=%WORK_DIR:~0,-1%"

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
  "$workDir = '%WORK_DIR%'; " ^
  "$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator); " ^
  "if (-not $isAdmin) { Start-Process -FilePath '%~f0' -Verb RunAs; exit }; " ^
  "Add-Type -AssemblyName System.Windows.Forms; " ^
  "$taskName = 'Zapret'; " ^
  "$exePath = Join-Path $workDir 'Zapret.exe'; " ^
  "if (-not (Test-Path -LiteralPath $exePath)) { " ^
  "  [System.Windows.Forms.MessageBox]::Show('Файл Zapret.exe не найден в папке:' + [Environment]::NewLine + $workDir, 'Zapret — Ошибка', 'OK', 'Error') | Out-Null; exit " ^
  "}; " ^
  "$existing = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue; " ^
  "if ($existing) { " ^
  "  [System.Windows.Forms.MessageBox]::Show('Задача «Zapret» уже существует в Планировщике задач!', 'Zapret — Автозапуск', 'OK', 'Information') | Out-Null; exit " ^
  "}; " ^
  "try { " ^
  "  $currentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name; " ^
  "  $action = New-ScheduledTaskAction -Execute ('\"' + $exePath + '\"') -Argument '-tray -autostart' -WorkingDirectory $workDir; " ^
  "  $trigger = New-ScheduledTaskTrigger -AtLogOn -User $currentUser; " ^
  "  $principal = New-ScheduledTaskPrincipal -UserId $currentUser -LogonType Interactive -RunLevel Highest; " ^
  "  $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero); " ^
  "  Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -ErrorAction Stop | Out-Null; " ^
  "  [System.Windows.Forms.MessageBox]::Show('Задача «Zapret» успешно добавлена в автозагрузку!' + [Environment]::NewLine + [Environment]::NewLine + 'Пользователь: ' + $currentUser + [Environment]::NewLine + 'Путь: ' + $exePath + [Environment]::NewLine + 'Аргументы: -tray -autostart', 'Zapret — Автозапуск', 'OK', 'Information') | Out-Null; " ^
  "} catch { " ^
  "  [System.Windows.Forms.MessageBox]::Show('Не удалось создать задачу:' + [Environment]::NewLine + $_.Exception.Message, 'Zapret — Ошибка', 'OK', 'Error') | Out-Null; " ^
  "}"