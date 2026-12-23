<p align="center">
  <img src="src/Assets/app.png" width="112" alt="NingLauncher">
</p>

<h1 align="center">NingLauncher</h1>

<p align="center">
  Лаунчер Minecraft и оболочка сообщества <b>NingMine</b> для Windows.<br>
  Изолированные инстансы, моды с Modrinth, аккаунты, чат и автообновление.
</p>

<p align="center">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white">
  <img alt="WPF" src="https://img.shields.io/badge/UI-WPF-0C54C2">
  <img alt="Windows" src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D4?logo=windows&logoColor=white">
  <img alt="C#" src="https://img.shields.io/badge/C%23-12-239120?logo=csharp&logoColor=white">
</p>

## UI-ревизия

Изменения оформления и исправления без новых функций: [отчёт и проверка](docs/UI-REVIEW.md).
Тесты кэша: `dotnet run --project tests/CacheRegression -c Release`.
Статические проверки: `python tests/check_ui.py`.

## О проекте

**NingLauncher** — настольный клиент для игры на сервере NingMine. Помимо запуска Minecraft он
объединяет новости, чат, косметику, статистику и каталог модов в одном приложении.

Клиент написан на **C# / WPF / .NET 8** и работает на Windows 10 и 11. В репозитории находятся
исходники лаунчера, установщика и скриптов сборки; серверная часть проекта сюда не входит.

## Возможности

| Раздел | Что умеет |
| --- | --- |
| **Главная** | 3D-модель скина, статус сервера NingMine, число игроков и пинг, последние новости, быстрый запуск. |
| **Инстансы** | Отдельные сборки со своими модами, мирами, ресурспаками, конфигами, Java, RAM и JVM-аргументами. Общий кэш библиотек и версий игры не дублируется. |
| **Контент** | Официальный каталог модов NingMine и интеграция с Modrinth: моды, ресурспаки, шейдеры и датапаки с фильтрацией по версии игры и загрузчику. |
| **Аккаунты** | Несколько аккаунтов, вход по нику и паролю сайта, Microsoft-авторизация, смена пароля и автовход в игру. |
| **Сообщество** | Новости, правила, live-чат, косметика, сезоны, события, королевства и карточки игроков. |
| **Админ-панель** | Управление игроками, официальным каталогом модов, наградами и тегами; статистика клиентов и отчёты об ошибках. |
| **Оформление** | Несколько цветовых тем, 3D-эффекты, масштаб интерфейса, звуки и зимнее оформление. |
| **Обновления** | Автообновление лаунчера с проверкой размера и `sha256`, а также автообновление модов. |

## Стек

- **.NET 8** и **WPF** — десктопный интерфейс для Windows.
- **CmlLib.Core** и **CmlLib.Core.Auth.Microsoft** — запуск Minecraft и Microsoft-авторизация.
- **HtmlAgilityPack** — разбор HTML в новостях и других разделах.
- **Modrinth API**, **Mojang API** и **Microsoft API** — каталог контента, скины и профили.
- **Windows DPAPI** — локальное шифрование сохранённых токенов и паролей.

## Требования

- Windows 10 или 11 (x64).
- [.NET SDK 8.0](https://dotnet.microsoft.com/download/dotnet/8.0) для сборки из исходников.
- PowerShell 7 — для скриптов сборки установщика и обновлений.
- Доступ в интернет для восстановления NuGet-пакетов.

## Сборка и запуск

```powershell
dotnet restore src\NingLauncher.csproj
dotnet build src\NingLauncher.csproj -c Release
dotnet run --project src\NingLauncher.csproj -c Release
```

После сборки исполняемый файл находится в `src\bin\Release\net8.0-windows\`.

### Установщик

```powershell
pwsh -File tools\build-installer.ps1
```

Скрипт публикует лаунчер, упаковывает его в `app.zip` и собирает единый
`dist\NingLauncherSetup.exe` через IExpress. Установщик при необходимости сам предлагает
установить .NET Desktop Runtime 8.

### Обновления

```powershell
pwsh -File tools\make-update.ps1 -Version 3.4.3 -Notes "Что нового"
```

Скрипт готовит архив лаунчера и `version.json` в `dist\updates\`. Пример манифеста —
[`updates/version.json.example`](updates/version.json.example), проверить готовый манифест
и архив можно командой `tools\check-update.ps1`.

## Структура проекта

```text
src/
  Assets/        иконки, фоны, звуки и логотип
  Controls/      пользовательские элементы управления
  Helpers/       конвертеры и вспомогательные классы
  Models/        модели данных
  Services/      API, авторизация, запуск игры, обновления, Modrinth, скины
  Themes/        цветовые темы и строковые ресурсы
  Views/         экраны и диалоги приложения
  App.xaml*      точка входа WPF-приложения
  Config.cs      настройки, пути и модель конфигурации
  MainWindow.*   главное окно и навигация

tools/
  NingSetup/     установщик NingLauncherSetup
  *.ps1          сборка установщика, обновлений и проверка манифеста

updates/         пример манифеста автообновления
```

## Данные лаунчера

```text
%LOCALAPPDATA%\NingLauncher\app      установленные файлы лаунчера
%USERPROFILE%\.ninglauncher          данные пользователя
  config.json                        настройки, аккаунты и список инстансов
  shared\                            общий кэш Minecraft, Fabric и Java
  versions\<инстанс>\                отдельные сборки с модами, мирами и конфигами
```

Путь к данным можно переопределить переменной окружения `NINGLAUNCHER_HOME`. Сохранённые
токены и пароли шифруются средствами Windows DPAPI.

## Примечания

- Репозиторий содержит только исходный код клиента и установщика. Серверная часть
  (NingSite / NReg) в него не входит.
- В репозитории нет учётных данных, токенов, логов, резервных копий и артефактов сборки.
- Текущая версия клиента обращается к API по HTTP/WS. Для публичного развёртывания
  рекомендуется перевести сервер на HTTPS/WSS.
