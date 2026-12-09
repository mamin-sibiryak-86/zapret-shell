@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

taskkill /F /IM Zapret.exe >nul 2>&1
taskkill /F /IM ZapretLauncher.exe >nul 2>&1
if exist "%~dp0Zapret.exe" del /f /q "%~dp0Zapret.exe" >nul 2>&1

if not exist "%~dp0ZapretShell.cs" (
    echo [ERROR] File ZapretShell.cs not found in: %~dp0
    if exist "%~dp0ZapretShell.cs.txt" (
        echo [HINT] Found ZapretShell.cs.txt - remove the extra .txt extension!
    )
    pause
    exit /b 1
)

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.x compiler ^(csc.exe^) not found.
    pause
    exit /b 1
)

set "MANIFEST=%~dp0zapret_app.manifest"
> "%MANIFEST%" echo ^<?xml version="1.0" encoding="utf-8"?^>
>>"%MANIFEST%" echo ^<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"^>
>>"%MANIFEST%" echo   ^<trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"^>
>>"%MANIFEST%" echo     ^<security^>
>>"%MANIFEST%" echo       ^<requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3"^>
>>"%MANIFEST%" echo         ^<requestedExecutionLevel level="requireAdministrator" uiAccess="false" /^>
>>"%MANIFEST%" echo       ^</requestedPrivileges^>
>>"%MANIFEST%" echo     ^</security^>
>>"%MANIFEST%" echo   ^</trustInfo^>
>>"%MANIFEST%" echo ^</assembly^>

set "LOG=%~dp0build.log"
if exist "%LOG%" del /q "%LOG%" >nul 2>&1

if exist "%~dp0Zapret.ico" (
    "%CSC%" /nologo /target:winexe /codepage:65001 /win32icon:"%~dp0Zapret.ico" /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~dp0ZapretShell.cs" >"%LOG%" 2>&1
) else (
    "%CSC%" /nologo /target:winexe /codepage:65001 /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~dp0ZapretShell.cs" >"%LOG%" 2>&1
)

if not exist "%~dp0Zapret.exe" if exist "%~dp0Zapret.ico" (
    findstr /i "CS1583 CS7064" "%LOG%" >nul 2>&1
    if not errorlevel 1 (
        powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "try { Add-Type -AssemblyName System.Drawing; $src = [System.Drawing.Bitmap]::FromFile('%~dp0Zapret.ico'); $bmp = New-Object System.Drawing.Bitmap($src, 256, 256); $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray(); $src.Dispose(); $bmp.Dispose(); $fs = [System.IO.File]::Create('%~dp0Zapret_fixed.ico'); $bw = New-Object System.IO.BinaryWriter($fs); $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$png.Length); $bw.Write([uint32]22); $bw.Write($png); $bw.Close(); $fs.Close() } catch {}"
        if exist "%~dp0Zapret_fixed.ico" (
            move /y "%~dp0Zapret_fixed.ico" "%~dp0Zapret.ico" >nul 2>&1
            "%CSC%" /nologo /target:winexe /codepage:65001 /win32icon:"%~dp0Zapret.ico" /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~dp0ZapretShell.cs" >"%LOG%" 2>&1
        ) else (
            "%CSC%" /nologo /target:winexe /codepage:65001 /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~dp0ZapretShell.cs" >"%LOG%" 2>&1
        )
    )
)

del /q "%MANIFEST%" >nul 2>&1

if exist "%~dp0Zapret.exe" (
    del /q "%LOG%" >nul 2>&1
    ie4uinit.exe -show >nul 2>&1
    start "" "%~dp0Zapret.exe"
    exit /b 0
)

echo.
echo [ERROR] Build failed. Compiler output:
echo ----------------------------------------
type "%LOG%"
echo ----------------------------------------
pause
exit /b 1