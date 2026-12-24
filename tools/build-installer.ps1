# Windows 10/11 x64 + .NET SDK 8 + Inno Setup 6.3+ (ISCC.exe).
# Produces a self-contained GUI installer: no CMD, winget or dependency websites.
param([string]$Configuration = 'Release', [string]$Iscc = '', [switch]$SkipPublish)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $repo 'dist\publish-win-x64'
if (!$SkipPublish) {
    dotnet publish (Join-Path $repo 'src\NingLauncher.csproj') -c $Configuration -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Публикация лаунчера не удалась' }
}
if (!(Test-Path (Join-Path $publish 'coreclr.dll'))) { throw 'Нужна self-contained публикация с .NET Runtime' }
if (!$Iscc) {
    $found = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($found) { $Iscc = $found.Source }
    else { $Iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe' }
}
if (!(Test-Path $Iscc)) { throw 'Укажите -Iscc с путём к компилятору Inno Setup 6' }
$version = ([xml](Get-Content (Join-Path $repo 'src\NingLauncher.csproj'))).Project.PropertyGroup.Version | Select-Object -First 1
& $Iscc "/DAppVersion=$version" "/DPublishDir=$publish" "/DOutputDir=$(Join-Path $repo 'dist')" (Join-Path $repo 'installer\NingLauncher.iss')
if ($LASTEXITCODE -ne 0) { throw 'Сборка Inno Setup не удалась' }
Write-Host "Готово: dist\NingLauncherSetup-$version.exe"
