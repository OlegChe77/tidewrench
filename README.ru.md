<p align="center">
  <img src="docs/img/banner-ru.png" alt="Tidewrench: проверка и безопасная очистка ПК">
</p>

<p align="center">
  <a href="https://github.com/OlegChe77/tidewrench/releases/latest"><b>⬇ Скачать для Windows</b></a>
</p>

<p align="center">
  <a href="https://dalink.to/olegche"><b>❤ Помощь проекту</b></a> ·
  <a href="https://t.me/PravDoruB"><b>✈ Контакты (Telegram)</b></a>
</p>

<p align="center">
  <a href="https://github.com/OlegChe77/tidewrench/releases/latest"><img src="https://img.shields.io/github/v/release/OlegChe77/tidewrench?label=%D0%B2%D0%B5%D1%80%D1%81%D0%B8%D1%8F" alt="Версия"></a>
  <a href="https://github.com/OlegChe77/tidewrench/releases"><img src="https://img.shields.io/github/downloads/OlegChe77/tidewrench/total?label=%D1%81%D0%BA%D0%B0%D1%87%D0%B8%D0%B2%D0%B0%D0%BD%D0%B8%D0%B9" alt="Скачиваний"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/OlegChe77/tidewrench?label=%D0%BB%D0%B8%D1%86%D0%B5%D0%BD%D0%B7%D0%B8%D1%8F" alt="Лицензия MIT"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white" alt="Windows 10/11">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/C%23%20%2B%20WPF-239120?logo=csharp&logoColor=white" alt="C# + WPF">
  <a href="https://github.com/OlegChe77/tidewrench/stargazers"><img src="https://img.shields.io/github/stars/OlegChe77/tidewrench?style=flat&label=%D0%B7%D0%B2%D1%91%D0%B7%D0%B4%D1%8B" alt="Звёзды"></a>
  <a href="https://github.com/OlegChe77/tidewrench/commits/main"><img src="https://img.shields.io/github/last-commit/OlegChe77/tidewrench?label=%D0%BE%D0%B1%D0%BD%D0%BE%D0%B2%D0%BB%D0%B5%D0%BD%D0%BE" alt="Последний коммит"></a>
</p>

<p align="center"><a href="README.md">English</a> · <b>Русский</b></p>

# Tidewrench

Небольшая программа для Windows для обычных людей: оценка здоровья ПК, безопасная очистка, карта диска, крупные файлы и дубликаты, автозагрузка. Без установщика, без регистрации, ничего никуда не отправляется. Интерфейс на русском и английском (переключатель в рейке слева).

![Обзор](docs/img/overview-ru.png)

## Что умеет

- **Обзор**: живой график загрузки процессора и памяти, общая оценка 0–100 и список того, что стоит поправить.
- **Очистка**: временные файлы, кэш браузеров, миниатюры, отчёты об ошибках и другое. Трогаются только известные безопасные места; документы, фото, пароли и закладки не затрагиваются. Файлы, которые вы удаляете вручную (крупные, дубликаты, порядок в папках), уходят в Корзину, есть плашка «Вернуть».
- **Карта диска**: что занимает место, и список самых больших файлов.
- **Дубликаты**: одинаковые файлы (размер, затем 64 КБ, затем SHA-256; файлы от 1 МБ).
- **Порядок в папках**: пустые папки и битые ярлыки.
- **Автозагрузка**: выключение и включение программ без удаления (обратимо). От администратора показывает ещё и время загрузки Windows.
- **Диски**: состояние, износ и температура физических дисков.
- **Железо и драйверы**: живые датчики, опись комплектующих, установленные драйверы, 15-секундный тест процессора. Новые драйверы ищет через Центр обновления Windows, но сам ничего не ставит.
- **Напоминание** о чистке (по желанию, задача планировщика, только показывает уведомление) и **HTML-отчёт**.
- **Обновления**: при запуске программа сверяется с GitHub и предлагает обновиться.

| Очистка | Карта диска | Железо |
|---|---|---|
| ![Очистка](docs/img/clean-ru.png) | ![Карта диска](docs/img/disk-ru.png) | ![Железо](docs/img/hw-ru.png) |

## Требования

- Windows 10 версии 1903 и новее или Windows 11, 64-разрядная.
- .NET Framework 4.8. В Windows 10 1903+ и Windows 11 он уже встроен. На более старой Windows 10 и на Windows 7 его нужно доустановить.

## Как запустить

1. Скачайте `Tidewrench-<версия>.zip` из [Releases](https://github.com/OlegChe77/tidewrench/releases/latest).
2. **Распакуйте архив целиком** в любую папку (папка `lib` рядом с exe обязательна).
3. Запускайте `Tidewrench.exe` из этой папки, не из самого ZIP.

Настройки лежат в `%AppData%\Tidewrench` и при обновлении не трогаются.

## Что важно знать

- **Exe не подписан.** SmartScreen или Defender может предупредить о «неизвестном издателе». Программа небольшая, исходники лежат в этом репозитории; если бинарному файлу не доверяете, соберите её сами (ниже).
- **Температуры процессора и платы** читаются только когда программа запущена **от администратора** и установлен бесплатный подписанный драйвер **PawnIO** с открытым кодом. Программа предлагает поставить его кнопкой на странице «Железо» (скачивает официальный установщик, проверяет подпись и запускает его). Без этого всё остальное работает: загрузка, частоты и данные видеокарты через счётчики Windows и `nvidia-smi`, данные дисков.
- Две категории очистки (кэш обновлений Windows и `Windows\Temp`) и время загрузки требуют прав администратора; когда они нужны, программа показывает кнопку перезапуска.

## Сборка из исходников

```powershell
dotnet build -c Release          # bin\Release\net48\Tidewrench.exe + lib\
powershell -File tools\build.ps1 # dist\Tidewrench-<версия>.zip
bin\Release\net48\Tidewrench.exe --selftest out.txt   # проверка движка, в конце должно быть ALL OK
```

C# и WPF на .NET Framework 4.8. Единственный сторонний пакет: [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) для температур, вентиляторов и напряжений.

## Помощь проекту

Если программа пригодилась, поддержать автора можно здесь: **<https://dalink.to/olegche>**

## Контакты

Telegram-канал автора: **<https://t.me/PravDoruB>**

## Лицензия

[MIT](LICENSE). LibreHardwareMonitorLib распространяется по своей лицензии (MPL-2.0). © 2026 OlegChe77.
