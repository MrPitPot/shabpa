<div align="center">

<img src="src/Shabpa/Assets/logo.png" width="96" alt="Shabpa logo">

# Shabpa

**Schedule what your PC does after hours. See what it does while you play.**

[![Latest release](https://img.shields.io/github/v/release/MrPitPot/shabpa?label=Latest%20release)](https://github.com/MrPitPot/shabpa/releases/latest)
[![MIT license](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)

[**Download for Windows**](https://github.com/MrPitPot/shabpa/releases/latest/download/ShabpaSetup.exe) · [**فارسی**](README.fa.md) · [Website](https://shabpa.ir/en/) · [Release notes](https://github.com/MrPitPot/shabpa/releases)

<img src="docs/screenshots/v3.20.4/en/home.png" width="900" alt="Shabpa 3.20.4: English Home dashboard">

<sub>Public Windows release 3.20.4 · English interface · Demo data</sub>

</div>

Shabpa is a free, open-source app for Windows 10 and 11. It sits in the system tray and brings game monitoring, scheduled downloads, conditional shutdown, backups and PC maintenance together.

## What you can do

| Use it to… | How it works |
| --- | --- |
| **Run queued game downloads later** | Queue the download in a supported launcher first. Shabpa opens the selected launcher at your chosen time. It can optionally request a shutdown once traffic has stayed below your configured threshold. |
| **Shut down after a job** | Schedule sleep, hibernate, restart or shutdown, or set a rule based on activity such as sustained low network traffic or a program closing. Review the action and cancel it from the countdown. |
| **See what's happening while you play** | Configure the in-game overlay, track playtime and review per-session hardware usage and temperature where available. The overlay does not inject code into the game; visibility depends on the game and display mode. |
| **Keep background traffic in check** | See network use per app and limit or block selected apps while you play. Live ping measures the selected destination; it is not necessarily your game server's latency. |
| **Keep your folders and PC in order** | Schedule verified folder backups, review large files and temporary files, and update supported installed apps together through Windows Package Manager (winget). |
| **Clean up mic audio and control your PC remotely** | Try live mic noise suppression with RNNoise. Link [the Shabpa Telegram bot](https://t.me/ShabPa_Bot) with a one-time code if you want remote control. |
| **Make Shabpa yours** | Switch between Persian and English, customize the overlay and theme, or use reminders, the focus timer, night light, weather and profiles. |

## Screenshots

<p>
<img src="docs/screenshots/v3.20.4/en/downloads.png" width="49%" alt="English scheduled downloads page">
<img src="docs/screenshots/v3.20.4/en/overlay.png" width="49%" alt="English game overlay customization">
</p>

## Install and verify

Download `ShabpaSetup.exe` from the [latest release](https://github.com/MrPitPot/shabpa/releases/latest). Use 64-bit Windows 10 or 11. The installer can fetch Microsoft's .NET 10 Desktop Runtime if it is missing.

To check the download, run `Get-FileHash .\ShabpaSetup.exe -Algorithm SHA256` in PowerShell and compare the result with the checksum provided for that release. The 3.20.4 installer is not Authenticode-signed, so Windows may show a publisher or SmartScreen warning. See the [code-signing policy](CODE_SIGNING_POLICY.md). Per-app network limits use the bundled [WinDivert](https://github.com/basil00/WinDivert) driver.

## Privacy and updates

Core PC tools don't require an account and save their settings locally in `%AppData%\Shabpa`. Features such as update checks, weather, Telegram, support, and optional cloud save or rating can contact online services. Remote control is opt-in. Mic noise filtering runs locally. See the [security notes](SECURITY.md) and [signed update documentation](docs/UPDATES.md).

## Build and contribute

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Git Bash.

```bash
dotnet test Shabpa.slnx
bash build-installer.sh
```

The WPF app is in `src/Shabpa`; installer code is in `src/Setup`. For bugs and ideas, open an [issue](https://github.com/MrPitPot/shabpa/issues). See [CONTRIBUTING.md](CONTRIBUTING.md), the [changelog](CHANGELOG.md) and the [Telegram channel](https://t.me/ShabPa_App).

[MIT license](LICENSE). Bundled components retain their [own licenses](THIRD-PARTY-NOTICES.md). Made by [MrPitPot](https://github.com/MrPitPot).
