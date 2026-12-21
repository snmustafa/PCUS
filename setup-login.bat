@echo off
setlocal
cd /d "%~dp0"
rem Writes src\PCUS\oauth.json with the sign-in client ids. The file is embedded into PCUS.exe by build.bat
rem and is listed in .gitignore, so it is never uploaded to GitHub. See docs\LOGIN_SETUP.md for how to get the ids.
echo.
echo  PCUS - sign-in setup
echo  See docs\LOGIN_SETUP.md for how to create the ids (about 5 minutes).
echo  Leave a value empty to skip that provider.
echo.
set "GH="
set "GID="
set "GSEC="
set /p "GH=  GitHub OAuth App Client ID: "
set /p "GID=  Google Client ID (...apps.googleusercontent.com): "
set /p "GSEC=  Google Client secret (GOCSPX-...): "
(
echo {
echo   "GitHubClientId": "%GH%",
echo   "GoogleClientId": "%GID%",
echo   "GoogleClientSecret": "%GSEC%"
echo }
) > "src\PCUS\oauth.json"
echo.
echo  Saved src\PCUS\oauth.json. Now run build.bat (or publish-github.bat) to build PCUS with sign-in enabled.
echo.
pause
