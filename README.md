<p align="center">
  <img src="docs/img/banner-en.png" alt="Tidewrench: PC health check and safe cleanup">
</p>

<p align="center">
  <a href="https://github.com/OlegChe77/tidewrench/releases/latest"><b>⬇ Download for Windows</b></a>
</p>

<p align="center">
  <a href="https://dalink.to/olegche"><b>❤ Support the project</b></a> ·
  <a href="https://t.me/PravDoruB"><b>✈ Contact (Telegram)</b></a>
</p>

<p align="center">
  <a href="https://github.com/OlegChe77/tidewrench/releases/latest"><img src="https://img.shields.io/github/v/release/OlegChe77/tidewrench?label=version" alt="Version"></a>
  <a href="https://github.com/OlegChe77/tidewrench/releases"><img src="https://img.shields.io/github/downloads/OlegChe77/tidewrench/total?label=downloads" alt="Downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/OlegChe77/tidewrench?label=license" alt="MIT license"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white" alt="Windows 10/11">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/C%23%20%2B%20WPF-239120?logo=csharp&logoColor=white" alt="C# + WPF">
  <a href="https://github.com/OlegChe77/tidewrench/stargazers"><img src="https://img.shields.io/github/stars/OlegChe77/tidewrench?style=flat&label=stars" alt="Stars"></a>
  <a href="https://github.com/OlegChe77/tidewrench/commits/main"><img src="https://img.shields.io/github/last-commit/OlegChe77/tidewrench?label=last%20commit" alt="Last commit"></a>
</p>

<p align="center"><b>English</b> · <a href="README.ru.md">Русский</a></p>

# Tidewrench

A small Windows program for ordinary people: check how healthy your PC is, clean it safely, see what fills the disk, find big files and duplicates, and tame startup programs. No installer, no account, no telemetry (the only network requests are the update check and the driver search). The interface is in English and Russian (switch in the sidebar).

![Overview](docs/img/overview-en.png)

## What it does

- **Overview**: live CPU and memory chart, an overall score from 0 to 100, and a short list of what to fix.
- **Cleanup**: temporary files, browser cache, thumbnails, error dumps and more. Only known safe locations are touched; your documents, photos, passwords and bookmarks are not. Files you remove by hand (large files, duplicates, tidy-up) go to the Recycle Bin, with an Undo bar.
- **Programs**: the list of installed programs and Store apps with size and install date. **Remove** runs the program's own uninstaller and then looks for leftovers (folders, shortcuts, startup entries, services, scheduled tasks, registry keys): only what surely belongs to the program is ticked, files go to the Recycle Bin, a `.reg` backup is saved before registry keys and services are removed. **Disable** keeps the program installed but switches off its startup entries, services and scheduled tasks; **Enable** puts everything back as it was.
- **Registry**: leftovers of removed programs (uninstall records and app paths pointing to missing files, dead startup entries, the program-name cache) and the history of recent commands and files. Every entry is shown with its key, value and reason; only the ones you tick are deleted, a `.reg` backup is saved first and can be restored with a button.
- **Disk map**: a treemap of what takes up space, plus a list of the largest files.
- **Duplicates**: finds identical files (size, then a 64 KB check, then SHA-256; files from 1 MB).
- **Tidy up**: empty folders and broken shortcuts.
- **Startup**: turn programs off and on without deleting anything (reversible). With administrator rights it also shows the Windows boot time.
- **Disks**: health, wear and temperature of physical drives.
- **Hardware**: live sensors, a list of components, a 15 second processor test.
- **Drivers and BIOS**: every device with its driver version and date, plus the BIOS/UEFI version, date and board model. It looks for newer drivers in Windows Update and, for NVIDIA graphics, on NVIDIA's own service, and installs them with a button (confirmation, restore point, signature check). For everything else it opens the maker's official download page. The BIOS is never flashed by the program.
- **Reminder** to clean up (optional, a Task Scheduler task that only shows a notification) and an **HTML report**.
- **Updates**: the program checks GitHub for a new release at start and offers to update.

| Cleanup | Disk map | Hardware |
|---|---|---|
| ![Cleanup](docs/img/clean-en.png) | ![Disk map](docs/img/disk-en.png) | ![Hardware](docs/img/hw-en.png) |

![Drivers and BIOS](docs/img/drivers-en.png)

![Programs: leftovers after removal (made-up example program)](docs/img/programs-en.png)

## Requirements

- Windows 10 version 1903 or newer, or Windows 11, 64-bit.
- .NET Framework 4.8. It is built into Windows 10 1903+ and Windows 11. On older Windows 10 and on Windows 7 you need to install it first.
- **Windows 7 SP1 and 8.1**: there is a separate build, [Tidewrench-win7-1.3.0.zip](https://github.com/OlegChe77/tidewrench/releases/download/win7-1.3.0/Tidewrench-win7-1.3.0.zip) (it has a short note inside). It updates itself only from its own Windows 7 builds. Disks show the SMART status without wear and temperature, and disabled startup programs are moved to a backup registry key or folder, because these versions of Windows have no switch for that.

## How to run

1. Download `Tidewrench-<version>.zip` from [Releases](https://github.com/OlegChe77/tidewrench/releases/latest).
2. **Extract the whole archive** into a folder of your choice (the `lib` folder next to the exe is required).
3. Run `Tidewrench.exe` from that folder. Do not run it from inside the ZIP.

Your settings are stored in `%AppData%\Tidewrench`. Updates do not touch them.

## Heads-up

- **Drivers: what is automatic and what is not.** Automatic search and in-app install: **Windows Update** (any driver it offers, except firmware and updates that need a license agreement) and **NVIDIA GeForce** (the version comes from NVIDIA's public driver lookup, the installer from `download.nvidia.com`). Intel, AMD, Realtek, Qualcomm, MediaTek, Broadcom and the board and laptop makers (ASUS, MSI, GIGABYTE, ASRock, Dell, HP, Lenovo, Acer) offer no public way for a program to check versions, so for them the program shows the official download page and the exact model to look for; it does not guess model-specific addresses. Only HTTPS and an explicit allow-list of domains are used (`Core/Trust.cs`), and every redirect is checked again. Nothing is installed without your confirmation, a downloaded installer must carry a valid digital signature of the expected publisher, and a restore point is created first. The queries carry only the graphics card's catalog name and the Windows version, never serial numbers or IDs of yours. Installing needs administrator rights (the program offers to restart).
- **BIOS/UEFI is information only.** The program shows the version, date and board model and links to the maker's page. Flashing a BIOS is risky (a power cut halfway can leave the PC unable to start), so it is left to you.
- **The exe is not code-signed.** Windows SmartScreen or Defender may warn about an "unknown publisher". The program is small and its source is in this repository; if you would rather not trust a binary, build it yourself (below).
- **CPU and motherboard temperatures** are read only when the program runs **as administrator** and the free open-source, signed **PawnIO** driver is installed. The program offers to install it with a button on the Hardware page (it downloads the official installer, checks its signature and starts it). Without this everything else works; you still get load, frequency, GPU data via Windows counters and `nvidia-smi`, and disk data.
- Two cleanup categories (Windows update cache and `Windows\Temp`) and the boot time need administrator rights; the program shows a restart button when they are needed.

## Build from source

```powershell
dotnet build -c Release          # bin\Release\net48\Tidewrench.exe + lib\
powershell -File tools\build.ps1 # dist\Tidewrench-<version>.zip
bin\Release\net48\Tidewrench.exe --selftest out.txt   # engine check, should end with ALL OK
```

C# and WPF on .NET Framework 4.8. The only third-party package is [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) for temperatures, fans and voltages. On Windows 7 and 8.1 the icons come from [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (MIT, `Fonts/`).

## Support the project

If the program is useful, you can support the author here: **<https://dalink.to/olegche>**

## Contact

Author's Telegram channel: **<https://t.me/PravDoruB>**

## License

[MIT](LICENSE). LibreHardwareMonitorLib keeps its own license (MPL-2.0). © 2026 OlegChe77.
