Tidewrench для Windows 7 SP1 и 8.1
==================================

1. Нужен .NET Framework 4.8. Если программа не запускается, установите его с сайта Microsoft:
   https://dotnet.microsoft.com/download/dotnet-framework/net48
2. Распакуйте архив в любую папку и запустите Tidewrench.exe.

Что отличается от Windows 10/11:
- Диски: износа и температуры Windows 7 не сообщает, показывается состояние SMART (норма или «скоро откажет»).
- Автозагрузка: отключённая программа переносится в резервный раздел реестра
  (Software\Tidewrench\DisabledStartup) или папку (Tidewrench\DisabledStartup), включение возвращает её на место.
- Драйверы: кнопки «Центр обновления» открывают его в панели управления.
- Если проверка обновлений программы не работает, установите все обновления Windows 7 (нужен TLS 1.2).


Tidewrench for Windows 7 SP1 and 8.1
====================================

1. .NET Framework 4.8 is required. If the program does not start, install it from Microsoft:
   https://dotnet.microsoft.com/download/dotnet-framework/net48
2. Unzip the archive into any folder and run Tidewrench.exe.

Differences from Windows 10/11:
- Disks: Windows 7 does not report wear and temperature; the SMART status is shown (OK or failure predicted).
- Startup: a disabled program is moved to a backup registry key (Software\Tidewrench\DisabledStartup)
  or folder (Tidewrench\DisabledStartup); enabling it puts it back.
- Drivers: the Windows Update buttons open it in Control Panel.
- If the program's update check does not work, install all Windows 7 updates (TLS 1.2 is needed).
