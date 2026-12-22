@echo off
rem ============================================================
rem  PCUS - Publish to GitHub
rem   1) Installs Git and GitHub CLI if missing (winget)
rem   2) Asks for GitHub sign-in in the browser (first time only)
rem   3) Creates a public "PCUS" repository and pushes the code
rem   4) Publishes dist\PCUS.exe as a GitHub Release
rem ============================================================
chcp 65001 >nul
title PCUS - Publishing to GitHub
cd /d "%~dp0"
set "REPO=PCUS"
set "LOG=%~dp0publish.log"
echo [%date% %time%] Publish started> "%LOG%"

echo.
echo  ============================================
echo    PCUS - Publish to GitHub
echo  ============================================
echo.

rem ---------- 1) Git ----------
where git >nul 2>nul
if errorlevel 1 (
    echo  Installing Git...
    winget install --id Git.Git -e --source winget --silent --accept-package-agreements --accept-source-agreements >> "%LOG%" 2>&1
    set "PATH=%PATH%;C:\Program Files\Git\cmd"
)
where git >nul 2>nul
if errorlevel 1 (
    echo  ERROR: Git could not be installed. Install it from https://git-scm.com and try again.
    echo GIT_MISSING>> "%LOG%"
    goto fail
)

rem ---------- GitHub CLI ----------
where gh >nul 2>nul
if errorlevel 1 (
    echo  Installing GitHub CLI...
    winget install --id GitHub.cli -e --source winget --silent --accept-package-agreements --accept-source-agreements >> "%LOG%" 2>&1
    set "PATH=%PATH%;C:\Program Files\GitHub CLI"
)
where gh >nul 2>nul
if errorlevel 1 (
    echo  ERROR: GitHub CLI could not be installed. Install it from https://cli.github.com and try again.
    echo GH_MISSING>> "%LOG%"
    goto fail
)

rem ---------- 2) GitHub sign-in ----------
gh auth status >nul 2>nul
if errorlevel 1 (
    echo.
    echo  GitHub sign-in is required. A browser will open shortly:
    echo   - Enter the 8-character code shown here into the browser
    echo   - Click "Authorize"
    echo.
    gh auth login --hostname github.com --git-protocol https --web
    if errorlevel 1 (
        echo  ERROR: GitHub sign-in was not completed.
        echo AUTH_FAILED>> "%LOG%"
        goto fail
    )
)
gh auth setup-git >> "%LOG%" 2>&1

for /f "delims=" %%u in ('gh api user --jq .login') do set "GHUSER=%%u"
for /f "delims=" %%i in ('gh api user --jq .id') do set "GHID=%%i"
if "%GHUSER%"=="" (
    echo  ERROR: Could not read the GitHub username.
    goto fail
)
echo  GitHub account: %GHUSER%
echo GH_USER=%GHUSER%>> "%LOG%"

rem ---------- Version ----------
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" "src\PCUS\PCUS.csproj"') do set "VER=%%v"
if "%VER%"=="" set "VER=0.0.0"
echo  Version: v%VER%

rem ---------- Build a fresh exe from the current code ----------
echo  Building PCUS.exe...
call build.bat --ci
if errorlevel 1 (
    echo  ERROR: Build failed. See build.log.
    goto fail
)

rem ---------- 3) Git repository and commit ----------
if not exist ".git" (
    git init -b main >> "%LOG%" 2>&1
)
git config user.name "%GHUSER%"
git config user.email "%GHID%+%GHUSER%@users.noreply.github.com"
git add -A >> "%LOG%" 2>&1
git diff --cached --quiet
if errorlevel 1 (
    git commit -m "PCUS v%VER%" >> "%LOG%" 2>&1
)

rem ---------- Does the repository exist? ----------
gh repo view "%GHUSER%/%REPO%" >nul 2>nul
if errorlevel 1 (
    echo  Creating the public "%REPO%" repository on GitHub...
    gh repo create "%REPO%" --public --source . --remote origin --push --description "PCUS - PC Control Center: a modern, lightweight real-time hardware monitor for Windows (CPU, GPU, RAM, storage, motherboard, fans)" >> "%LOG%" 2>&1
    if errorlevel 1 (
        echo  ERROR: Could not create the repository. See publish.log.
        goto fail
    )
    gh repo edit "%GHUSER%/%REPO%" --add-topic hardware-monitor --add-topic windows --add-topic wpf --add-topic dotnet --add-topic system-monitor --add-topic temperature --add-topic librehardwaremonitor >> "%LOG%" 2>&1
) else (
    echo  Pushing code...
    git remote get-url origin >nul 2>nul || git remote add origin "https://github.com/%GHUSER%/%REPO%.git"
    git push -u origin main >> "%LOG%" 2>&1
    if errorlevel 1 (
        echo  ERROR: Could not push the code. See publish.log.
        goto fail
    )
)

rem ---------- 4) Release (installer + portable exe) ----------
set ASSETS="dist\PCUS.exe"
if exist "dist\PCUS-Setup.exe" set ASSETS="dist\PCUS-Setup.exe" "dist\PCUS.exe"
echo  Publishing release v%VER% ^(uploading PCUS-Setup.exe and PCUS.exe, this can take a few minutes^)...
gh release view "v%VER%" --repo "%GHUSER%/%REPO%" >nul 2>nul
if errorlevel 1 (
    gh release create "v%VER%" %ASSETS% --repo "%GHUSER%/%REPO%" --title "PCUS v%VER% - PC Control Center" --notes-file RELEASE_NOTES.md --latest >> "%LOG%" 2>&1
) else (
    gh release upload "v%VER%" %ASSETS% --repo "%GHUSER%/%REPO%" --clobber >> "%LOG%" 2>&1
)
if errorlevel 1 (
    echo  ERROR: Could not publish the release. See publish.log.
    goto fail
)

echo PUBLISH_OK https://github.com/%GHUSER%/%REPO%>> "%LOG%"
echo.
echo  ============================================
echo    DONE!
echo    Repository: https://github.com/%GHUSER%/%REPO%
echo    Download:   https://github.com/%GHUSER%/%REPO%/releases/latest
echo  ============================================
echo.
start "" "https://github.com/%GHUSER%/%REPO%"
pause
exit /b 0

:fail
echo PUBLISH_FAILED>> "%LOG%"
echo.
echo  Something went wrong. See publish.log for details.
pause
exit /b 1
