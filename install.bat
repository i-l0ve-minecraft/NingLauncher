@echo off
chcp 65001 >nul
setlocal
rem Compatibility entry point for an already built installer; no SDK or winget installation.
for /f "delims=" %%F in ('dir /b /o-d "%~dp0dist\NingLauncherSetup-*.exe" 2^>nul') do (
    start "" "%~dp0dist\%%F"
    exit /b 0
)
echo Готового установщика в dist нет.
echo Для обычного запуска распакуйте готовый Windows-пакет и откройте NingLauncher.exe.
echo Разработчикам: tools\build-installer.ps1 требует .NET SDK 8 и Inno Setup 6.3+.
pause
exit /b 1
