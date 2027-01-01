<div align="center">

<img src="src/Shabpa/Assets/logo.png" width="96" alt="Shabpa logo">

# Shabpa

**Schedule what your PC does after hours. See what it does while you play.**

[![Latest release](https://img.shields.io/github/v/release/MrPitPot/shabpa?label=Latest%20release)](https://github.com/MrPitPot/shabpa/releases/latest)
[![MIT license](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)

[**Download for Windows**](https://github.com/MrPitPot/shabpa/releases/latest/download/ShabpaSetup.exe) · [**فارسی**](README.fa.md) · [Website](https://shabpa.ir/en/) · [Release notes](https://github.com/MrPitPot/shabpa/releases)

<img src="docs/screenshots/v3.20.49/en/home.webp" width="900" alt="Shabpa 3.20.49: English Home dashboard">

<p><sub>Shabpa 3.20.49 · English · Demonstration data</sub></p>

</div>

Shabpa is a free, open-source app for Windows 10 and 11. It sits in the system tray and brings game monitoring, scheduled downloads, conditional shutdown, backups and PC maintenance together.

## Why install Shabpa?

- **Let an overnight download finish without leaving the PC on till morning.** Queue the game in your launcher, schedule it, and choose what the PC does after the traffic settles.
- **See what's going on while you play.** Use the configurable overlay, then review playtime and available hardware readings. If something is using your bandwidth in the background, you can limit that app without blocking everything.
- **Keep regular PC chores in one place.** Schedule folder backups, review what's taking up space and update supported apps. You can keep optional tools off if you don't need them.

Shabpa is a Windows utility, not a VPN, antivirus, or guaranteed FPS booster. Persian and English are built in. The screenshots show the public 3.20.49 interface with demonstration data.

## What changed in the public release?

**3.20.49** adds independent collapsible navigation groups, refines animations, improves resource management across themes and inactive pages, and updates the guided tour. See the [full 3.20.49 release notes](https://github.com/MrPitPot/shabpa/releases/tag/v3.20.49).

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

| **Check system health** | Review disk and service status, recent Windows errors, startup apps and security settings. Export a diagnostic report for troubleshooting. |
| **Set up profiles and reminders** | Switch profiles for work, study or gaming; use timed triggers, to-do reminders, focus sessions and break reminders. |
| **Use lighting, weather and cosmetic themes** | See local forecasts, use the night light or dimmer, customize the app and try lighting effects on compatible RGB hardware. |

## First run

1. Get the installer from [GitHub Releases](https://github.com/MrPitPot/shabpa/releases/latest) or the [official website](https://shabpa.ir/en/#download). The official download is currently **3.20.49**.
2. Run it on **64-bit Windows 10 or 11**. If needed, the installer can fetch Microsoft's .NET 10 Desktop Runtime. English and Persian can be switched inside the app.
3. Open **Game overlay** to preview a layout, **Scheduled download** to choose a launcher and a time, or **Files & backup** to set up a backup. Try **Only open the launcher** before enabling an unattended shutdown.
4. If you want fewer background tools, turn off the sections you don't use in **Settings**.

## Screenshots

<p>
<img src="docs/screenshots/v3.20.49/en/downloads.webp" width="49%" alt="English scheduled downloads page">
<img src="docs/screenshots/v3.20.49/en/overlay.webp" width="49%" alt="English game overlay customization">
<img src="docs/screenshots/v3.20.49/en/network.webp" width="49%" alt="Network and ping monitoring">
<img src="docs/screenshots/v3.20.49/en/profiles.webp" width="49%" alt="Profiles and automation">
<img src="docs/screenshots/v3.20.49/en/health.webp" width="49%" alt="System health and diagnostics">
</p>

## Is it safe to install?

Shabpa's source is public and you can build it yourself. **The Windows 3.20.49 installer is not Authenticode-signed.** Windows may flag the publisher as unknown. This page does not promise that a binary is risk-free or recommend disabling Defender or SmartScreen.

- **Verify a manual download.** Run the command below and compare the full hash with `ShabpaSetup.exe.sha256` in the matching release. If it differs, do not run it. A checksum is an integrity check; it does not replace a publisher certificate.
- **The in-app updater uses a separate signature.** It verifies the release manifest with the public key built into the app and checks the downloaded file's SHA-256 and size. A mirror cannot make an arbitrary file pass simply by hosting it. This is distinct from Windows code signing.
- **Why might Windows ask for administrator access?** Certain sensors and network controls can require elevation. Per-app traffic limiting uses [WinDivert](https://github.com/basil00/WinDivert); the overlay itself does not inject code into games. Use only the tools you need.
- **Power and clean-up safeguards.** Review the planned action before enabling it; scheduled power actions can be cancelled during the countdown. Review selected files before removal. Windows policies, hardware and display mode can limit some features.

```powershell
Get-FileHash .\ShabpaSetup.exe -Algorithm SHA256
```

[Code-signing policy](CODE_SIGNING_POLICY.md) · [Signed update design](docs/UPDATES.md) · [Third-party components and licenses](THIRD-PARTY-NOTICES.md)

## Privacy: what stays here and what goes online?

| Feature | What to expect |
| --- | --- |
| **PC tools, backups, tasks and profiles** | Core tools don't need an account. Settings and task data are stored locally in `%AppData%\Shabpa`; backup files go to the destination you choose. |
| **Microphone** | Live RNNoise filtering happens on the PC. Shabpa does not save or upload the microphone audio for filtering. |
| **Weather and updates** | Weather sends the searched place or forecast coordinates to Open-Meteo. Update checks contact release servers for version information and the signed manifest. |
| **Telegram remote control** | Optional. You pair the official bot with a one-time code. The project service handles the connection and commands; disconnect if you no longer want remote control. |
| **Support and ratings** | A submitted ticket sends what you enter, optional contact details or diagnostics if included, and a random device identifier. Public ratings are separate and require an explicit opt-in; they send the rating, app version, language and a random install ID. |
| **Cloud save** | The account service is not configured by default in the public release. Core tools don't rely on it. |

Review a report before sharing it. Don't put passwords, tokens, private paths or personal information in a public issue. For a suspected vulnerability, use the **private in-app support route** described in [SECURITY.md](SECURITY.md).

## Frequently asked questions

**Can it update every game or shut down exactly when a download ends?**  
No. A plan opens the selected launcher; the launcher manages its own queue. The shutdown rule uses sustained low traffic, so a pause or connection loss may look like completion. Test with power actions off first. For a render or another workload, choose a process-exit or sustained-low-load rule and verify it with your app.

**Will it boost FPS or reduce ping?**  
There is no guaranteed improvement. The overlay and reports show readings that are available. Limiting background traffic can help when another app is competing for bandwidth. Live ping to a selected host is not necessarily the latency to your matchmaking server.

**Does the overlay work with every game?**  
No. Exclusive fullscreen, anti-cheat or unavailable counters can affect what you see. Try borderless windowed mode if the game supports it. Missing values aren't proof of zero usage.

**Does it need an account or a constant connection?**  
No for core tools like local schedules, backups and reminders. Weather, downloads, remote Telegram control, ticket submission and update checks need a connection.

**Can I try it without letting it shut down my PC? How do I remove it?**  
Start with the overlay or launch-only download mode. For development, the `--demo --dry-run` switches provide sample data and simulate power actions. Uninstall from Windows **Settings → Apps → Installed apps** (or **Apps & features**); back up any settings or folders you want to keep before cleaning up user data.

**Where do I report a bug or request a feature?**  
Use [GitHub Issues](https://github.com/MrPitPot/shabpa/issues). Include the Shabpa version, Windows version, steps and expected result. If the window freezes after returning from the tray, include roughly how long it was hidden. For a security issue, use private support instead.

## Build and contribute

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Git Bash.

```bash
dotnet test Shabpa.slnx
bash build-installer.sh
```

The WPF app is in `src/Shabpa`; installer code is in `src/Setup`. For bugs and ideas, open an [issue](https://github.com/MrPitPot/shabpa/issues). See [CONTRIBUTING.md](CONTRIBUTING.md), the [changelog](CHANGELOG.md) and the [Telegram channel](https://t.me/ShabPa_App).

[MIT license](LICENSE). Bundled components retain their [own licenses](THIRD-PARTY-NOTICES.md). Made by [MrPitPot](https://github.com/MrPitPot).
