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

rem --- Installer: dist\PCUS-Setup.exe (Inno Setup; downloaded once into .\tools if it is not installed) ---
call :setup
echo  ============================================
echo    Done: dist\PCUS.exe
if exist "%~dp0dist\PCUS-Setup.exe" echo          dist\PCUS-Setup.exe  ^(installer^)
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

rem ============================================================
rem  Builds dist\PCUS-Setup.exe. Never fails the build: without Inno Setup only the portable exe is made.
rem ============================================================
:setup
set "VER="
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" "%~dp0src\PCUS\PCUS.csproj"') do set "VER=%%v"
if "%VER%"=="" set "VER=0.0.0"
del /f /q "%~dp0dist\PCUS-Setup.exe" >nul 2>nul
set "ISCC=%~dp0tools\InnoSetup\ISCC.exe"
if exist "%ISCC%" goto setup_build
set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if exist "%ISCC%" goto setup_build
set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ISCC%" goto setup_build
set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if exist "%ISCC%" goto setup_build
set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if exist "%ISCC%" goto setup_build

echo  Downloading Inno Setup (used to build the installer, only once)...
if not exist "%~dp0tools" mkdir "%~dp0tools"
curl.exe -L -f -s -S --retry 2 -o "%~dp0tools\innosetup.exe" "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe" >> "%~dp0build.log" 2>&1
if errorlevel 1 goto setup_missing
"%~dp0tools\innosetup.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CURRENTUSER /NOICONS /DIR="%~dp0tools\InnoSetup" >> "%~dp0build.log" 2>&1
del /f /q "%~dp0tools\innosetup.exe" >nul 2>nul
set "ISCC=%~dp0tools\InnoSetup\ISCC.exe"
if not exist "%ISCC%" goto setup_missing

:setup_build
echo  Building the installer (PCUS-Setup.exe)...
"%ISCC%" /Q /DMyAppVersion=%VER% "%~dp0installer\PCUS.iss" >> "%~dp0build.log" 2>&1
if errorlevel 1 (
    echo  WARNING: The installer could not be built. See build.log. dist\PCUS.exe works without it.
    echo SETUP_FAILED>> "%~dp0build.log"
    exit /b 0
)
echo SETUP_OK>> "%~dp0build.log"
exit /b 0

:setup_missing
echo  WARNING: Inno Setup could not be installed, so PCUS-Setup.exe was not built. dist\PCUS.exe still works.
echo SETUP_SKIPPED>> "%~dp0build.log"
exit /b 0

