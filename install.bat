@echo off
chcp 65001 >nul
setlocal
title Установка NingLauncher

set "SETUP=%~dp0dist\NingLauncherSetup.exe"

if exist "%SETUP%" goto :install

echo Установщик не найден, собираю из исходников...
where dotnet >nul 2>nul
if errorlevel 1 goto :nodotnet

pwsh -NoProfile -File "%~dp0tools\build-installer.ps1"
if errorlevel 1 goto :buildfail
if not exist "%SETUP%" goto :buildfail
goto :install

:nodotnet
echo .NET SDK 8 или новее не найден. Ставлю через winget...
winget install -e --id Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements
echo Если установка прошла успешно - запустите install.bat ещё раз.
pause
exit /b 1

:buildfail
echo.
echo Не удалось собрать установщик. Смотрите вывод выше.
echo Можно поставить вручную: скачайте NingLauncherSetup.exe и запустите его.
pause
exit /b 1

:install
echo Запускаю установщик NingLauncher...
start "" "%SETUP%"
exit /b 0
