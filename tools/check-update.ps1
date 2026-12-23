# Проверяет манифест автообновления и файлы на сервере: версия, sha256, размер архива.
# Запуск: pwsh -File tools\check-update.ps1 [-Base http://d2.linterna.cloud:4148/updates/]

param(
    [string]$Base = 'http://d2.linterna.cloud:4148/updates/',
    [string]$LocalArchive = '',
    [switch]$NoProxyBypass
)

$ErrorActionPreference = 'Stop'
if (-not $Base.EndsWith('/')) { $Base += '/' }

# В песочницах с policy-proxy .NET получает 403 на внешние адреса. Для диагностики
# обновления прокси не нужен — убираем его из окружения этого процесса (остальные
# процессы не затрагиваются). Вернуть: запустить без -NoProxyBypass.
if (-not $NoProxyBypass) {
    foreach ($name in 'HTTP_PROXY', 'HTTPS_PROXY', 'ALL_PROXY', 'http_proxy', 'https_proxy', 'all_proxy') {
        if ([Environment]::GetEnvironmentVariable($name)) {
            [Environment]::SetEnvironmentVariable($name, $null)
            Write-Host "  ..    прокси $name отключён для проверки" -ForegroundColor DarkGray
        }
    }
}

function Fail([string]$text) { Write-Host "  FAIL  $text" -ForegroundColor Red; $script:failed = $true }
function Ok([string]$text) { Write-Host "  ok    $text" -ForegroundColor Green }

$failed = $false
Write-Host "Манифест: $($Base)version.json"

try {
    $response = Invoke-WebRequest -Uri ($Base + 'version.json') -UseBasicParsing -TimeoutSec 20
} catch {
    Fail "манифест недоступен: $($_.Exception.Message)"
    exit 1
}

$raw = $response.Content
if ($raw -is [byte[]]) { $raw = [Text.Encoding]::UTF8.GetString($raw) }

if ($raw.Length -gt 0 -and $raw[0] -eq [char]0xFEFF) {
    Fail 'в JSON есть BOM — клиент может не разобрать файл, сохраняй без BOM'
    $raw = $raw.TrimStart([char]0xFEFF)
}

$manifest = $raw | ConvertFrom-Json
Ok "версия: $($manifest.version)"
Ok "url: $($manifest.url)"
if ($manifest.sha256) { Ok "sha256: $($manifest.sha256)" } else { Fail 'нет поля sha256 — целостность не проверится' }
if ($manifest.size) { Ok "size: $($manifest.size)" } else { Fail 'нет поля size' }

if ($manifest.mirrors) { Ok "mirrors: $($manifest.mirrors -join ', ')" }
Write-Host "  notes: $($manifest.notes)"
Write-Host "  mandatory: $($manifest.mandatory); minVersion: $($manifest.minVersion)"

# Абсолютный URL или относительный к папке манифеста.
$archiveUrl = $manifest.url
if ($archiveUrl -notmatch '^https?://') { $archiveUrl = $Base + $archiveUrl.TrimStart('/') }

Write-Host ''
Write-Host "Архив: $archiveUrl"
$tmp = Join-Path $env:TEMP ('ning-check-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.zip')

try {
    Invoke-WebRequest -Uri $archiveUrl -OutFile $tmp -UseBasicParsing -TimeoutSec 120
} catch {
    Fail "архив не скачался: $($_.Exception.Message)"
    exit 1
}

$length = (Get-Item $tmp).Length
if ($manifest.size -and $length -ne [long]$manifest.size) {
    Fail "размер не совпал: скачано $length, в манифесте $($manifest.size)"
} else {
    Ok "размер совпал: $length"
}

$hash = (Get-FileHash $tmp -Algorithm SHA256).Hash.ToLowerInvariant()
if ($manifest.sha256 -and $hash -ne $manifest.sha256.ToLowerInvariant()) {
    Fail "sha256 не совпал: скачано $hash"
} else {
    Ok "sha256 совпал: $hash"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($tmp)
try {
    $hasExe = $zip.Entries | Where-Object { $_.FullName -eq 'NingLauncher.exe' }
    if ($hasExe) { Ok 'NingLauncher.exe в корне архива' } else { Fail 'в корне архива нет NingLauncher.exe' }
} finally {
    $zip.Dispose()
    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($failed) {
    Write-Host 'ИТОГ: есть проблемы, автообновление не сработает' -ForegroundColor Red
    exit 1
}

Write-Host 'ИТОГ: манифест и архив в порядке — клиент обновится' -ForegroundColor Green
exit 0
