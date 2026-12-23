# Собирает установщик NingLauncher одним exe:
#   publish лаунчера -> app.zip -> publish установщика -> склейка через IExpress (есть в Windows)
# Запуск:  pwsh -File tools\build-installer.ps1
# Результат: dist\NingLauncherSetup.exe (требует .NET Desktop Runtime 8 — установщик сам его предложит)

param(
    [string]$Configuration = 'Release',
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$appProject = Join-Path $repo 'src\NingLauncher.csproj'
$setupProject = Join-Path $PSScriptRoot 'NingSetup\NingSetup.csproj'
$resources = Join-Path $PSScriptRoot 'NingSetup\Resources'
$appZip = Join-Path $resources 'app.zip'
$publishDir = Join-Path $env:TEMP 'ning-publish'
$distDir = Join-Path $repo 'dist'
$setupDir = Join-Path $distDir 'setup'
$setupExe = ''
$setupExePlain = Join-Path $distDir 'NingLauncherSetup.exe'

if (-not $SkipPublish) {
    Write-Host '==> Публикация лаунчера'
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    dotnet publish $appProject -c $Configuration -o $publishDir | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'publish лаунчера провалился' }
}

if (-not (Test-Path (Join-Path $publishDir 'NingLauncher.exe'))) {
    throw "Нет $publishDir\NingLauncher.exe — сначала выполните publish без -SkipPublish"
}

Write-Host '==> Упаковка app.zip'
New-Item -ItemType Directory -Path $resources -Force | Out-Null
if (Test-Path $appZip) { Remove-Item $appZip -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $appZip -CompressionLevel Optimal
$zipMb = [math]::Round((Get-Item $appZip).Length / 1MB, 1)

# Версия берётся из собранного лаунчера: её же пишем в версию установщика и в имя файла.
$version = (Get-Item (Join-Path $publishDir 'NingLauncher.exe')).VersionInfo.FileVersion
$shortVersion = ($version -split '\.')[0..2] -join '.'
$setupExe = Join-Path $distDir "NingLauncherSetup-$shortVersion.exe"

Write-Host "==> Сборка установщика $shortVersion"
if (Test-Path $setupDir) { Remove-Item $setupDir -Recurse -Force }
dotnet publish $setupProject -c $Configuration -r win-x64 --self-contained false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Version=$shortVersion -p:FileVersion=$version -p:InformationalVersion=$shortVersion `
    -o $setupDir | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'publish установщика провалился' }

# IExpress склеивает папку в один exe — работает без интернета, в отличие от PublishSingleFile.
Write-Host '==> Склейка одного exe (IExpress)'
$work = Join-Path $env:TEMP 'ning-setup-pack'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work -Force | Out-Null

# Скрипт запуска внутри пакета: он на чистом cmd, поэтому может поставить .NET
# ещё до запуска управляемого установщика.
$launcher = @'
@echo off
setlocal
cd /d "%~dp0"

rem Лаунчер и установщик собраны под .NET 8 Desktop Runtime. Проверяем его в реестре папки
rem и, если нет — ставим через winget (есть в Windows 11 и новом 10).
set "FOUND="
for /d %%D in ("%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\*") do (
    for /f "tokens=1 delims=." %%V in ("%%~nxD") do (
        if %%V GEQ 8 set "FOUND=1"
    )
)
if defined FOUND goto run

echo.
echo Для NingLauncher нужен .NET Desktop Runtime 8. Устанавливаю...
where winget >nul 2>nul
if errorlevel 1 goto manual

winget install -e --id Microsoft.DotNet.DesktopRuntime.8 --accept-package-agreements --accept-source-agreements
if errorlevel 1 goto manual
goto run

:manual
echo.
echo Не удалось поставить автоматически. Открываю страницу загрузки:
echo установите ".NET Desktop Runtime 8" и запустите NingLauncherSetup.exe снова.
start "" "https://dotnet.microsoft.com/download/dotnet/8.0"
exit /b 1

:run
start /wait "" "NingLauncherSetup.exe" %*
'@
Set-Content -Path (Join-Path $setupDir 'Install.cmd') -Value $launcher -Encoding ASCII

# IExpress ждёт плоский список файлов: перечисляем всё, что положил publish.
$files = Get-ChildItem $setupDir -File | Select-Object -ExpandProperty Name
$strings = ($files | ForEach-Object -Begin { $i = 0 } -Process {
        "FILE$i=`"$_`""
        $i++
    }) -join "`r`n"
$entries = ($files | ForEach-Object -Begin { $i = 0 } -Process {
        "%FILE$i%="
        $i++
    }) -join "`r`n"

$sed = Join-Path $work 'pack.sed'
$sedText = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=0
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$setupExe
FriendlyName=NingLauncher
AppLaunched=Install.cmd
PostInstallCmd=<None>
AdminQuietInstCmd=
UserQuietInstCmd=
SourceFiles=SourceFiles
[SourceFiles]
SourceFiles0=$setupDir\
[SourceFiles0]
$entries
[Strings]
$strings
"@
Set-Content -Path $sed -Value $sedText -Encoding ASCII

if (Test-Path $setupExe) { Remove-Item $setupExe -Force }
& "$env:SystemRoot\System32\iexpress.exe" /N /Q $sed | Out-Null
Start-Sleep -Seconds 2

if (-not (Test-Path $setupExe)) { throw 'IExpress не создал NingLauncherSetup.exe' }

Remove-Item $setupDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue

$setup = Get-Item $setupExe

# Рядом кладём копию без версии — по ней удобно вести постоянную ссылку /updates/NingLauncherSetup.exe.
Copy-Item $setupExe $setupExePlain -Force

$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host ''
Write-Host "Готово: $($setup.FullName)"
Write-Host "  копия: $setupExePlain"
Write-Host "  версия лаунчера: $shortVersion"
Write-Host "  app.zip: $zipMb МБ"
Write-Host "  установщик: $([math]::Round($setup.Length / 1MB, 1)) МБ"
Write-Host "  sha256: $hash"
