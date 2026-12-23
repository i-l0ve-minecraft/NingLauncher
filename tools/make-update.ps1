# Готовит файлы автообновления для сервера NingSite.
# Запуск:  pwsh -File tools\make-update.ps1 -Version 3.1.0 -Notes "Что нового"
# Результат:
#   dist\updates\NingLauncher-<version>.zip  -> залить в /updates/ на сайте
#   dist\updates\version.json               -> залить в /updates/version.json
#
# На сервере должны лежать:
#   http://d2.linterna.cloud:4148/updates/version.json
#   http://d2.linterna.cloud:4148/updates/NingLauncher-<version>.zip

param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = '',
    [switch]$Mandatory,
    [string]$MinVersion = '',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'src\NingLauncher.csproj'
$publishDir = Join-Path $env:TEMP 'ning-update-publish'
$outDir = Join-Path $repo 'dist\updates'

Write-Host "==> Публикация $Version"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -c $Configuration -p:Version=$Version -o $publishDir | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'publish провалился' }

# Версия должна попасть в exe — иначе лаунчер не поймёт, что обновился.
$exe = Join-Path $publishDir 'NingLauncher.exe'
$fileVersion = (Get-Item $exe).VersionInfo.FileVersion
if ($fileVersion -notlike "$Version*") {
    Write-Warning "Версия exe ($fileVersion) не совпадает с $Version"
}

Write-Host '==> Упаковка архива (NingLauncher.exe должен быть в корне)'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$name = "NingLauncher-$Version.zip"
$zipPath = Join-Path $outDir $name
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$size = (Get-Item $zipPath).Length

$manifest = [ordered]@{
    version    = $Version
    url        = $name
    mirrors    = @()
    sha256     = $hash
    size       = $size
    notes      = $Notes
    mandatory  = [bool]$Mandatory
    minVersion = $MinVersion
}

$jsonPath = Join-Path $outDir 'version.json'
$manifest | ConvertTo-Json -Depth 5 | Set-Content -Path $jsonPath -Encoding UTF8

Write-Host ''
Write-Host "Готово:"
Write-Host "  $zipPath ($([math]::Round($size / 1MB, 1)) МБ)"
Write-Host "  $jsonPath"
Write-Host "  sha256: $hash"
Write-Host ''
Write-Host 'Залить оба файла в /updates/ на сайте (папку updates рядом с api).'
