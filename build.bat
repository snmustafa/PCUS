@echo off
rem ============================================================
rem  PCUS - build a single self-contained PCUS.exe into .\dist
rem  Usage: double-click, or "build.bat --ci" (no pause / no launch)
rem ============================================================
chcp 65001 >nul
title PCUS - build
cd /d "%~dp0"
set "CI=%~1"

echo.
echo  ============================================
echo    PCUS - building PCUS.exe
echo  ============================================
echo.

where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
dotnet --list-sdks | findstr /r "^[89]\. ^1[0-9]\." >nul
if errorlevel 1 goto nosdk

echo [%date% %time%] Build started> "%~dp0build.log"

rem --- PawnIO sensor driver installer: embedded into the exe, installed silently on first run if needed ---
set "PAWN=%~dp0src\PCUS\Assets\PawnIO_setup.exe"
if exist "%PAWN%" goto pawnok
echo  Downloading PawnIO sensor driver...
curl.exe -L -f -s -S --retry 2 -o "%PAWN%" "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe" >> "%~dp0build.log" 2>&1
if errorlevel 1 (
    echo  WARNING: PawnIO could not be downloaded. PCUS will still build; the driver can be installed later from Settings.
    echo PAWNIO_DOWNLOAD_FAILED>> "%~dp0build.log"
    if exist "%PAWN%" del "%PAWN%"
)
:pawnok

rem --- PCUS may be running in the tray: a running exe cannot be deleted, but it can be renamed ---
del /f /q "%~dp0dist\PCUS.old*.exe" >nul 2>nul
if exist "%~dp0dist\PCUS.exe" ren "%~dp0dist\PCUS.exe" "PCUS.old%RANDOM%.exe" >nul 2>nul

echo  Building (the first build can take a few minutes)...
echo  Full output is written to build.log
echo.
dotnet publish "src\PCUS\PCUS.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o "%~dp0dist" >> "%~dp0build.log" 2>&1
if errorlevel 1 goto failed

del /f /q "%~dp0dist\*.pdb" >nul 2>nul
echo BUILD_OK>> "%~dp0build.log"
echo  ============================================
echo    Done: dist\PCUS.exe
echo  ============================================
echo.
if /i "%CI%"=="--ci" exit /b 0
rem Start the new version; a running older PCUS hands over and closes itself
start "" "%~dp0dist\PCUS.exe" --replace
timeout /t 4 >nul
exit /b 0

:nosdk
echo  .NET 8 SDK not found.>"%~dp0build.log"
echo  .NET 8 SDK not found. Install "SDK 8.0 - Windows x64" from the page that opens, then run this again.
start "" "https://dotnet.microsoft.com/download/dotnet/8.0"
if /i not "%CI%"=="--ci" pause
exit /b 1

:failed
echo BUILD_FAILED>> "%~dp0build.log"
echo  Build failed. See build.log for details.
echo.
if /i not "%CI%"=="--ci" pause
exit /b 1
