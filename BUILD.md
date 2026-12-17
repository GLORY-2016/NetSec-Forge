# Build and test NetSec Forge

## Windows x64 build

Use a Windows 10 or 11 x64 development machine with .NET Framework 4.8. The build uses the Framework compiler under `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`. It does not restore NuGet packages. No network or administrator rights are needed to compile in a writable directory.

Close running copies of the app. In Command Prompt at the repository root, run these two commands in order.

```bat
call Build-PortableExe.cmd
call tests\Run.cmd
```

Check each exit code before continuing. The first command compiles the C# files in `src\NetSecSetupClassic`, applies the manifest, and embeds the logo and catalog. It creates the executable, a matching editable catalog and a logo in `publish`. The executable is self-contained with respect to these assets. Its manifest requests administrator rights at launch.

## Verification

The offline suite compiles the same source with a test entry point and inspects the built executable's resources. It exercises Windows Forms presets and search, dependency order, retry and restart handling, partial transfers, ZIP validation, long paths and Java detection. Installer processes are simulated. Temporary test files are removed after the checks.

An optional integration check downloads the Chrome enterprise MSI and checks its Google signature without installing it. It also checks the reviewed Ghidra 12.2 filename, size and SHA-256 against the latest release, extracts it into a temporary folder and verifies launcher generation with a real 64-bit JDK 25. It does not start the application. Allow several GB of free disk space. Use a standard Program Files JDK location or set `JAVA_HOME_25_X64` to its root. If the upstream release changes, review its requirements and digest before changing the test fixture.

```bat
set "FORGE_PACKAGE_CHECK=1"
call tests\Run.cmd
set "FORGE_PACKAGE_CHECK="
```

## Distribution

GitHub Actions builds a fresh copy on Windows and publishes the three files as a temporary artifact. Download a successful build, check its SHA-256 and extract into a new folder. Keep v1.2 catalogs separate. Windows builds are unsigned by default.

Before publishing a public release, verify on a clean Windows VM with App Installer and a working WinGet alias. Check the standalone EXE and the extracted folder separately. Review the install plan, test the Fresh PC preset, test recovery after a reboot and confirm the selected programs can start as a standard user. Sign the final binary with the publisher's code-signing certificate when available and provide the SHA-256 of the exact archive distributed.
