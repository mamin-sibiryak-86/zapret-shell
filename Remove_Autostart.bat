@echo off
chcp 65001 >nul

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
  "$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator); " ^
  "if (-not $isAdmin) { Start-Process -FilePath '%~f0' -Verb RunAs; exit }; " ^
  "Add-Type -AssemblyName System.Windows.Forms; " ^
  "$taskName = 'Zapret'; " ^
  "$existing = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue; " ^
  "if (-not $existing) { " ^
  "  [System.Windows.Forms.MessageBox]::Show('Задача «Zapret» не найдена в Планировщике задач.', 'Zapret — Автозапуск', 'OK', 'Information') | Out-Null; exit " ^
  "}; " ^
  "try { " ^
  "  Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction Stop | Out-Null; " ^
  "  [System.Windows.Forms.MessageBox]::Show('Задача «Zapret» успешно удалена из автозагрузки!', 'Zapret — Автозапуск', 'OK', 'Information') | Out-Null; " ^
  "} catch { " ^
  "  [System.Windows.Forms.MessageBox]::Show('Не удалось удалить задачу:' + [Environment]::NewLine + $_.Exception.Message, 'Zapret — Ошибка', 'OK', 'Error') | Out-Null; " ^
  "}"