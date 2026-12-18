<div align="center">

<img src="docs/assets/clearpulse-logo.png" alt="Логотип ClearPulse" width="76" />

# ClearPulse

**Очистка, обслуживание и настройка Windows - быстро, локально и с откатом.**

Нативное WPF-приложение для Windows 10 и 11. Сначала сканирует и показывает список найденного,
перед изменением реестра записывает проверенную резервную копию `.reg`, а удаляет только то,
что остаётся отмеченным.

[![Latest release](https://img.shields.io/github/v/release/IlyasZiganshn/clearpulse?label=latest&sort=semver&color=2ea043)](https://github.com/IlyasZiganshn/clearpulse/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/IlyasZiganshn/clearpulse/total)](https://github.com/IlyasZiganshn/clearpulse/releases)
[![Build](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml/badge.svg)](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[English](README.md) · Русский

[Скачать](#скачать) · [Скриншоты](#скриншоты) · [Модули](#модули) · [Модель безопасности](#модель-безопасности) · [Сборка из исходников](#сборка-из-исходников)

<br />

<img src="docs/screenshots/dashboard-dark.png" alt="Главная панель ClearPulse в тёмной теме" width="880" />

</div>

---

## Скачать

Релизы публикуются на [странице релизов](https://github.com/IlyasZiganshn/clearpulse/releases/latest).
Обе сборки автономные - **устанавливать .NET отдельно не нужно**.

### Установка одной командой в PowerShell

```powershell
irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1 | iex
```

Скрипт находит свежий релиз, скачивает файл, **сверяет SHA-256** по `SHA256SUMS.txt` и запускает
установку. Откройте PowerShell от имени администратора для обычного MSI-инсталлятора, либо добавьте
`-Portable` для установки в папку пользователя без UAC:

```powershell
& ([scriptblock]::Create((irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1))) -Portable
```

### Файлы сборки 1.1.0

Соберите текущую версию по инструкции ниже или выберите опубликованную версию на странице релизов.

| Файл | Размер | Описание |
| --- | --- | --- |
| `ClearPulse-1.1.0-win-x64.msi` | ~55 МБ | Мастер установки с выбором папки, ярлыков на рабочем столе и в меню «Пуск». В конце можно запустить программу. |
| `ClearPulse-1.1.0-win-x64-portable.zip` | ~64 МБ | Портативный архив - распакуйте в любую папку и запускайте `ClearPulse.exe`. |
| `SHA256SUMS.txt` | 1 КБ | Контрольные суммы для обоих архивов. |

[Выбор ярлыков](docs/screenshots/installer-shortcuts.png) · [Папка установки](docs/screenshots/installer-folder.png)

Проверка скачанного файла перед запуском:

```powershell
Get-FileHash .\ClearPulse-1.1.0-win-x64.msi -Algorithm SHA256
```

> **Сборка без цифровой подписи.** Сертификат Authenticode пока не подключён, поэтому при первом
> запуске Windows SmartScreen покажет предупреждение. Сверьте хеш с `SHA256SUMS.txt`, затем
> нажмите *Подробнее → Выполнить в любом случае*. План подписи описан в [docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).

**Требования:** 64-разрядная Windows 10 (1809+) или Windows 11. Программа запускается без прав
администратора и запрашивает повышение только там, где это требует Windows (MSI-установка, запись в
HKLM, точки восстановления, DISM).

---

## Скриншоты

| Быстрая очистка (тёмная тема, EN) | Быстрая очистка (светлая тема, RU) |
| --- | --- |
| ![Результаты Быстрой очистки](docs/screenshots/quick-clean-results.png) | ![Быстрая очистка на русском языке](docs/screenshots/quick-clean-ru.png) |

| Анализ диска (выбор папки) | Очистка реестра (аудит и инспектор ключа) |
| --- | --- |
| ![Карта диска ClearPulse](docs/screenshots/disk-analyzer.png) | ![Очистка реестра ClearPulse](docs/screenshots/registry-cleaner.png) |

<details>
<summary>Главная панель в светлой теме</summary>

<p align="center">
  <img src="docs/screenshots/dashboard-light.png" alt="Главная панель ClearPulse в светлой теме" width="840" />
</p>

</details>

---

## Модули

По умолчанию в боковом меню показаны **5 понятных разделов** (**Главная**, **Очистка**, **Диск и программы**, **Автозагрузка и память**, **Настройки**). Переключатель **Расширенный режим** внизу меню или в Настройках открывает доступ к **Реестру**, **Обслуживанию Windows**, **Сведениям о системе** и **Резервным копиям** - всего **15 экранов**:

| Раздел | Назначение |
| --- | --- |
| **Быстрая очистка** | Сканирование в один проход, переключатели категорий, просмотр файлов и создание точки восстановления |
| **Главная панель** | Загрузка ЦП, памяти и диска, быстрые переходы и журнал недавних операций |
| **Проверка системы** | Безопасный аудит временных файлов, кэшей браузеров, автозагрузки и компонентов Windows |
| **Выборочная очистка** | Точечный выбор системного и программного кэша с удалением в Корзину или безвозвратно |
| **Реестр** | Консервативный поиск битых и устаревших записей с обязательной резервной копией `.reg` |
| **Удаление программ** | Список классических Win32/MSI и Store-приложений с поиском оставшихся папок |
| **Автозагрузка** | Включение и отключение программ при входе и задач планировщика; системные записи защищены |
| **Анализ диска** | Карта папок (treemap), распределение по типам файлов и 100 самых крупных файлов |
| **Поиск дубликатов** | Поиск точных копий по хешу SHA-256, а не по совпадению имени |
| **Сведения о системе** | Процессор, память, видеокарты, накопители, разделы и сетевые адаптеры |
| **Обслуживание Windows** | Очистка хранилища компонентов DISM и кэша Центра обновления Windows |
| **Оптимизация работы** | Таблица процессов по расходу памяти; системные процессы защищены от завершения |
| **Конфиденциальность** | Выборочная очистка кэша, cookie и истории поддерживаемых браузеров |
| **Резервные копии** | Журнал снимков `.reg`, откат изменений, логи операций и точки восстановления Windows |
| **Настройки** | Светлая и тёмная темы, русский и английский интерфейсы (`377` строк), простой/расширенный режим, исключения |

Вся обработка идёт локально. ClearPulse не отправляет данные в сеть и не содержит телеметрии.

---

## Модель безопасности

Ни одно разрушительное действие не запускается без предварительного списка, подтверждения и, где
это предусмотрено в Windows, способа отката. Подробности устройства защиты - в [docs/SAFETY.md](docs/SAFETY.md).

- **Сканирование ничего не удаляет.** Проверка только собирает список файлов или ключей.
- **Безопасный выбор по умолчанию.** В «Быстрой очистке» заранее включены только безопасные
  временные файлы и кэш; журналы, корзина и история браузера выключены до явного выбора.
- **Обязательный снимок `.reg`.** Перед правкой реестра создаётся и проверяется копия в
  `%LOCALAPPDATA%\ClearPulse\Backups`; откатить её можно прямо в приложении.
- **Точка восстановления.** Если выбраны системные области Windows, перед очисткой предлагается
  создать точку восстановления системы.
- **Защита критических путей.** `ProtectedPathGuard` блокирует корни дисков, системные каталоги
  Windows, критические ветки реестра и пользовательские исключения.

Заметки визуальной проверки и история тестов - в [docs/visual-qa-report.md](docs/visual-qa-report.md).

---

## Обновление и удаление

Новый MSI устанавливается поверх старого автоматически и сохраняет настройки и копии `.reg` в
`%LOCALAPPDATA%\ClearPulse`.

Удаление - через **Параметры → Приложения → ClearPulse** или командой PowerShell:

```powershell
Get-Package ClearPulse | Uninstall-Package
```

Портативная версия не пишет в реестр - достаточно удалить папку с программой.

---

## Сборка из исходников

Для сборки на Windows 10/11 нужен [.NET 10 SDK](https://dotnet.microsoft.com/download), а для сборки
установщика - [WiX Toolset v5](https://wixtoolset.org/) (`dotnet tool install --global wix --version 5.0.2`).

```powershell
dotnet restore ClearPulse.sln
dotnet build ClearPulse.sln -c Release -warnaserror
dotnet run --project src/ClearPulse.App/ClearPulse.App.csproj -c Release
```

Полная сборка автономной папки, MSI, портативного ZIP, контрольных сумм и манифеста в
`artifacts/release/`:

```powershell
.\scripts\release.ps1 -Version 1.1.0
```

Автоматизация релизов CI и подпись кода описаны в [docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).

### Тестирование

```powershell
# Модульные и интеграционные тесты (23)
dotnet test tests/ClearPulse.Tests/ClearPulse.Tests.csproj -c Release --filter "FullyQualifiedName!~SystemRestorePointCreation"

# Автоматизация интерфейса pywinauto (12 сценариев по собранному ClearPulse.exe)
pip install -r tests/e2e/requirements.txt
$env:APP_PATH = "artifacts\release\app\win-x64\ClearPulse.exe"
python -m pytest tests/e2e/tests -v
```

Эта команда пропускает тест, который создаёт точку восстановления Windows. Запускайте полный набор и проверку установщика на тестовой машине. Скрипты для снимков экрана находятся в `tests/visual`, для проверки установки и удаления - в `tests/installer`.

---

## Участие и лицензия

Баг-репорты и pull request'ы принимаются по правилам из [CONTRIBUTING.md](CONTRIBUTING.md).
О проблемах безопасности и обходе защитных ограничений сообщайте приватно через [SECURITY.md](SECURITY.md).

Лицензия - [MIT](LICENSE).
