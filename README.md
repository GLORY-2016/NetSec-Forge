# NetSec Forge

A Windows x64 setup tool for fresh PCs. Choose a preset, adjust the selection and review the full install order before making changes. The 1.3.0 build has 34 catalog entries. It uses WinGet, Windows features and verified publisher downloads.

## Start here

1. Extract the Windows build into a new folder. The new `NetSecSetup.exe` includes its catalog and logo and also works by itself. Keep it separate from older catalog files.
2. Use a supported Windows 10 or 11 x64 installation with .NET Framework 4.8 and current App Installer (WinGet). Administrator approval and internet access are needed for installation. Source builds are unsigned unless a publisher signs them.
3. **Fresh PC** is selected on startup. To switch, choose a preset and press **Use preset**. This replaces the current selection. Review the checkboxes and click **Install selected apps**. If WinGet is missing, you can open Microsoft’s [App Installer page](https://apps.microsoft.com/detail/9nblggh4nns1) from the prompt and retry once it is ready. Some vendors require a separate sign-in, driver or first-run setup.
4. Check the final summary. Save a text log if anything needs attention. Avoid publishing a log without reviewing it for local names and paths.

| Preset | Selection |
|---|---|
| Fresh PC | 7-Zip, Chrome, VLC, SumatraPDF, Notepad++, Visual C++ runtimes for x64 and x86 |
| Office & study | 7-Zip, Firefox, LibreOffice, SumatraPDF, VLC, Everything |
| Developer | 7-Zip, Git, Python, VS Code, Node.js LTS, .NET SDK, Windows Terminal |
| Network student | 7-Zip, Windows Terminal, Wireshark, GNS3, VS Code, Python |

To reuse your own setup after formatting, select the apps and choose **Save profile**. Keep the JSON file on another drive or in your cloud storage. On the new installation choose **Load profile** and review the matched apps before installing. The profile only contains application names. It does not back up application data or licenses.

You can also search the catalog, switch themes or use **Select recommended** for the original development selection. Windows updates, hardware drivers, account provisioning and paid licenses are outside the scope of the presets.

## How results work

| Result | Meaning |
|---|---|
| Present | The application or prerequisite was already detected. |
| Installed | Setup passed its configured verification check. This does not test every feature of the installed application. |
| Restart | Restart Windows to finish, then rerun the selection for any waiting applications. |
| Blocked | A prerequisite did not complete. Fix it first. |
| Unverified | The installer returned success but a matching installation could not be confirmed. Check Installed apps and the log. |
| Failed | A required download, verification or setup step failed. Review the error before retrying. |
| Manual | Files were staged for manual review only. In particular, Win11Debloat scripts are never run automatically. |

Installers run sequentially to avoid Windows Installer contention. Busy installer and interrupted file transfers have bounded retries. The retry prompt rechecks failures and waits for their dependencies. It does not repeat successful installations.

## Ghidra and Java

The [Ghidra 12.2 installation guide](https://github.com/NationalSecurityAgency/ghidra/blob/Ghidra_12.2_build/GhidraDocs/GettingStarted.md) specifies a 64-bit JDK 25. Selecting Ghidra includes Temurin 25. JDK 21 remains available for other projects. A runtime alone is insufficient. Forge checks the JDK release metadata and looks for both `java.exe` and `javac.exe` under standard Program Files locations.

Use **Open tools** and open `Ghidra\Start Ghidra.cmd` as a normal user. It sets Java for that launch only. A previous installation is kept in a sibling folder when replaced. Review backups before manually removing them. The launcher is generated only after the expected files and Java version range have been checked.

## Command line

From an elevated terminal, use `--plan` for a read-only dependency preview. From PowerShell, wait for the Windows GUI executable by piping to `Out-Host`.

```powershell
.\NetSecSetup.exe --plan "Docker Desktop" "Git" | Out-Host
.\NetSecSetup.exe --install "Python" "Git" --yes | Out-Host
```

`--yes` skips the confirmation. WinGet accepts the selected packages' agreements. Exit code 0 means all checks passed, 1 indicates failure or an unverified result, 2 means cancelled or manual work remains, and 3010 indicates a restart. The CLI uses the same dependency and verification code as the GUI.

## Catalog and builds

Only use catalog files that you trust. The installer runs elevated. A matching `packages.json` beside the executable replaces the embedded catalog. Optional `custom-packages.json` entries can add or replace packages by name. Use the same JSON schema. Malformed catalogs, missing prerequisites and cycles are rejected. GitHub downloads require the expected release asset and a published SHA-256. Direct EXE/MSI downloads require valid Authenticode signatures. Chrome also requires a Google publisher signature.

See [BUILD.md](BUILD.md) for build and test commands. The MIT license covers this installer. The bundled catalog points to software with separate licenses.
