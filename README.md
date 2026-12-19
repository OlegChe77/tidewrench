# Tidewrench

**English** · [Русский](README.ru.md)

[![Support the project](https://img.shields.io/badge/Support_the_project-dalink.to%2Folegche-e11d74?style=for-the-badge)](https://dalink.to/olegche)
[![Contact](https://img.shields.io/badge/Contact-Telegram-26a5e4?style=for-the-badge&logo=telegram&logoColor=white)](https://t.me/PravDoruB)

A small Windows program for ordinary people: check how healthy your PC is, clean it safely, see what fills the disk, find big files and duplicates, and tame startup programs. No installer, no account, nothing is sent anywhere. The interface is in English and Russian (switch in the sidebar).

![Overview](docs/img/overview-en.png)

## What it does

- **Overview**: live CPU and memory chart, an overall score from 0 to 100, and a short list of what to fix.
- **Cleanup**: temporary files, browser cache, thumbnails, error dumps and more. Only known safe locations are touched; your documents, photos, passwords and bookmarks are not. Files you remove by hand (large files, duplicates, tidy-up) go to the Recycle Bin, with an Undo bar.
- **Disk map**: a treemap of what takes up space, plus a list of the largest files.
- **Duplicates**: finds identical files (size, then a 64 KB check, then SHA-256; files from 1 MB).
- **Tidy up**: empty folders and broken shortcuts.
- **Startup**: turn programs off and on without deleting anything (reversible). With administrator rights it also shows the Windows boot time.
- **Disks**: health, wear and temperature of physical drives.
- **Hardware and drivers**: live sensors, a list of components, installed drivers, a 15 second processor test. It can look for new drivers through Windows Update but installs nothing on its own.
- **Reminder** to clean up (optional, a Task Scheduler task that only shows a notification) and an **HTML report**.
- **Updates**: the program checks GitHub for a new release at start and offers to update.

| Cleanup | Disk map | Hardware |
|---|---|---|
| ![Cleanup](docs/img/clean-en.png) | ![Disk map](docs/img/disk-en.png) | ![Hardware](docs/img/hw-en.png) |

## Requirements

- Windows 10 version 1903 or newer, or Windows 11, 64-bit.
- .NET Framework 4.8. It is built into Windows 10 1903+ and Windows 11. On older Windows 10 and on Windows 7 you need to install it first.

## How to run

1. Download `Tidewrench-<version>.zip` from [Releases](https://github.com/OlegChe77/tidewrench/releases/latest).
2. **Extract the whole archive** into a folder of your choice (the `lib` folder next to the exe is required).
3. Run `Tidewrench.exe` from that folder. Do not run it from inside the ZIP.

Your settings are stored in `%AppData%\Tidewrench`. Updates do not touch them.

## Heads-up

- **The exe is not code-signed.** Windows SmartScreen or Defender may warn about an "unknown publisher". The program is small and its source is in this repository; if you would rather not trust a binary, build it yourself (below).
- **CPU and motherboard temperatures** are read only when the program runs **as administrator** and the free open-source, signed **PawnIO** driver is installed. The program offers to install it with a button on the Hardware page (it downloads the official installer, checks its signature and starts it). Without this everything else works; you still get load, frequency, GPU data via Windows counters and `nvidia-smi`, and disk data.
- Two cleanup categories (Windows update cache and `Windows\Temp`) and the boot time need administrator rights; the program shows a restart button when they are needed.

## Build from source

```powershell
dotnet build -c Release          # bin\Release\net48\Tidewrench.exe + lib\
powershell -File tools\build.ps1 # dist\Tidewrench-<version>.zip
bin\Release\net48\Tidewrench.exe --selftest out.txt   # engine check, should end with ALL OK
```

C# and WPF on .NET Framework 4.8. The only third-party package is [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) for temperatures, fans and voltages.

## License

[MIT](LICENSE). LibreHardwareMonitorLib keeps its own license (MPL-2.0).
