# NetSec Forge 2.0 · Windows x64 preview

Set up a clean Windows PC from one application. Start with a collection, add individual tools and confirm the exact packages before WinGet makes changes.

![NetSec Forge home](docs/forge-home.png)

[Windows builds and checks](https://github.com/GLORY-2016/NetSec-Forge/actions/workflows/forge-v2.yml) · [Arabic preview](docs/forge-ar.png) · [Catalog](src/Forge/catalog.json) · [Icon credits](src/Forge/NOTICE.md)

## Get started

1. Select a successful **Forge 2 Windows** run on the **feature/forge-2** branch. Download **NetSec-Forge-Windows-x64** under Artifacts and extract the ZIP. GitHub may ask you to sign in.
2. Open **NetSecForge.exe** directly or use **NetSecForge-Setup.exe** to install for your account. The preview is unsigned. The .NET desktop runtime is included. Use an up-to-date x64 Windows 10 or Windows 11 PC with Microsoft App Installer and the community WinGet source.
3. Choose EN, عربي or FR at the top. Scan **Installed** to see recognized packages and update offers. Use **Collections** or select apps manually. Ctrl+F filters locally. Press Enter for a live WinGet search.
4. Choose **Review & install** to review package IDs, dependencies and agreements. Individual installers may request elevation. A restart or an unverified dependency can pause the queue. Rescan and review the remaining apps after reboot.
5. **Save** writes a selection to JSON. **Collections → Back up installed** exports a previously scanned WinGet inventory. **Import** selects IDs for review. No settings, files or license keys are included. Classic name lists are supported for recognized names. Legacy custom installer commands are never imported.

## Coverage and limitations

- 240 curated entries. The WinGet audit on 2026-12-29 matched 229 package IDs. Eleven entries link to manual setup pages. Detection in the source does not establish compatibility with every PC. A version marked **Catalog** comes from that audit. Current offers can differ by Windows version, CPU, publisher channel or selected major version.
- Visible apps refresh through WinGet and selected GitHub releases. Details can fetch version history and request installer size from the download host. Settings can check the project feed for new IDs. The feed cannot supply installer commands. Additional WinGet results can be selected too.
- The app stores settings, profiles, inventory, favorites, cached metadata and job history under %LOCALAPPDATA%\NetSecForge. Optional website icons contact publisher sites. 161 entries have bundled brand icons. Other tiles fall back to initials.
- Installations run one at a time. WinGet handles installer verification. A matching detected version is required for a verified result. Localized or truncated CLI output and installers with different version formats may produce an unknown or pending result. Use the exact WinGet ID to investigate.
- **Offline files** saves supported primary installers without executing them. Requires a compatible HTTPS URL and SHA-256 from WinGet. Files must match the declared digest. Authenticode is checked locally for supported non-ZIP formats when present. A hash is not a publisher signature. Interrupted transfers can resume when the server honors byte ranges. Offline files do not include an entire dependency tree. Some installers need the internet. Respect distribution licenses.
- **Pause** waits for a running system installer. It can interrupt standalone transfers. Rate and remaining time apply to these transfers only. Resume the saved queue after restart. The classic build remains in its original directory and the existing published release is unchanged.

## Build and test

From a Windows machine with the .NET 10 SDK, run these commands from the repository root.

```powershell
dotnet publish src/Forge -c Release -o dist
Copy-Item src/Forge/NOTICE.md,LICENSE dist
Start-Process .\dist\NetSecForge.exe -ArgumentList '--test' -Wait
Get-Content checks/passed.txt
```

Add `--online` after `--test` to run read-only WinGet checks and create checks/audit.tsv. The Windows workflow additionally tests a single reader installation on a disposable runner. The optional installer uses Inno Setup 6 and packaging/Forge.iss.

## Command line

`NetSecForge.exe --install Git.Git 7zip.7zip` opens a preselected list. Add `--yes` only to explicitly accept installation and package/source agreements without review. The silent path supports known, automated catalog entries. Exit codes include 0 for verified, 2 for unresolved, 3 for invalid input or errors, 4 for unfinished work and 3010 for a required restart.

---

## Classic 1.2 documentation

### NetSec Windows Setup

A standalone Windows application that automates the installation of essential development, networking, and security tools on a fresh Windows installation.

## Purpose

Moving to a new computer, formatting a machine, setting up a fresh Windows install, or provisioning a VM/VPS usually means manually downloading and installing dozens of tools one by one. This application eliminates that repetitive work — select the tools you need, click **Install**, and let Windows handle the rest.

The goal is to significantly improve productivity and reduce the time wasted on repetitive software setup.

## Features

- **Organized categories**: Essentials, Development, Web Browsers, Networking & Security, Reverse Engineering, System Utilities
- **21 tools** covering development, networking, security, and system maintenance
- **Search box** to quickly filter the tool list
- **Save / load install profiles** as JSON, so you can reuse the same tool set on another machine
- **Smart dependencies**: Docker Desktop auto-installs WSL+Ubuntu; Ghidra auto-installs Java JDK 21
- **Default selection**: Python, Git, .NET SDK, Visual Studio Community, WinRAR (recommended baseline)
- **Per-package progress bars and status icons** during installation
- **Bounded concurrent installs** (up to 2 at a time) to speed up large batches without overloading Windows Installer
- **Checksum verification** for GitHub-hosted downloads (Win11Debloat, GNS3, Ghidra) when the project publishes one
- **Best-effort post-install confirmation** via `winget list`, on top of the installer's own exit code
- **Retry failed packages** with one click
- **Select All / Deselect All** buttons for quick selection
- **Dark/Light mode**
- **Update notice**: a small link appears if a newer release is available on GitHub
- **Silent/CLI mode** for automation: `NetSecSetup.exe --install "Python" "Git" --yes`
- **Configurable packages**: edit `packages.json`, or drop a `custom-packages.json` next to the EXE to add/override tools without touching the main catalog

## Included Tools

| Category | Tools |
|----------|-------|
| **Essentials** | WinRAR (default), 7-Zip |
| **Development** | Python, Git, .NET SDK, Visual Studio Community (default), VS Code, Docker Desktop, WSL+Ubuntu |
| **Web Browsers** | Google Chrome, Brave, Mozilla Firefox, DuckDuckGo Browser |
| **Networking & Security** | Wireshark, Nmap, GNS3, Proton VPN, Maltego CE |
| **System Utilities** | Win11Debloat (removes bloatware/telemetry — recommended for advanced users) |
| **Reverse Engineering** | Ghidra (auto-installs Java JDK 21) |

## Requirements

- Windows 10 / 11 (64-bit)
- Administrator rights (UAC prompt)
- Internet connection
- `winget` / **App Installer** (built into Windows 11; auto-prompts to install if missing)

## Usage

### GUI Mode
1. Download `NetSecSetup.exe` from the [Releases](../../releases) page
2. Run as Administrator
3. Select desired tools (or click **Select recommended** for defaults)
4. Click **Install selected apps**

### Silent/CLI Mode
```cmd
# Install specific packages without prompts
NetSecSetup.exe --install "Python" "Git" ".NET SDK" "Visual Studio Community" "WinRAR" --yes

# Install with confirmation prompt
NetSecSetup.exe --install "Wireshark" "Nmap" "Ghidra"
```

### Customizing Packages
Edit `packages.json` (next to the EXE) to add, remove, or reorder tools. No rebuild needed.

For a smaller change — fixing a broken package id, or adding one tool of your own — drop a `custom-packages.json` file next to the EXE with the same `Packages`/`Dependencies` shape. Any entry whose `Name` matches an existing one overrides it; anything else is appended. This file is optional and ignored if absent.

## Building from Source

```cmd
Build-PortableExe.cmd
```
Output: `publish\NetSecSetup.exe` + `publish\packages.json`

Uses Windows' built-in .NET Framework compiler — no SDK, NuGet, or internet required for the build.

## License

MIT License — see [LICENSE](LICENSE).