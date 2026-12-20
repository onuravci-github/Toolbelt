@echo off
rem Toolbelt - double-click to build. The exe goes to the App\ folder. Output: build.log
rem If the app is running, the running Toolbelt.exe / Toolbelt.dll are renamed to .old first.
setlocal EnableDelayedExpansion
cd /d "%~dp0"
set "OUT=%~dp0App"
set "TMPOUT=%~dp0obj\build-out"
echo Building Toolbelt... (details: build.log)
if exist "%TMPOUT%" rmdir /s /q "%TMPOUT%"
dotnet build Toolbelt.csproj -c Release -o "%TMPOUT%" -nologo > build.log 2>&1
if errorlevel 1 (
  echo.
  echo ERROR: build failed. See build.log for details.
  if not "%1"=="/q" pause
  exit /b 1
)
if not exist "%OUT%" mkdir "%OUT%"
del /q "%OUT%\*.old" 2>nul
rem any exe/dll the running app keeps open is renamed so the new one can be copied
for %%F in ("%OUT%\*.exe" "%OUT%\*.dll" "%OUT%\*.pdb") do (
  if exist "%%~F" (
    del /q "%%~F" >nul 2>&1
    if exist "%%~F" ren "%%~F" "%%~nxF.!RANDOM!.old"
  )
)
xcopy /y /e /q "%TMPOUT%\*" "%OUT%\" >> build.log
if errorlevel 1 (
  echo ERROR: could not copy the files to the App folder. See build.log for details.
  if not "%1"=="/q" pause
  exit /b 1
)
echo Done: %OUT%\Toolbelt.exe
if not "%1"=="/q" "%SystemRoot%\System32\timeout.exe" /t 3 >nul
exit /b 0
