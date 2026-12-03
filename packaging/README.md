# EkranKalem Windows installer

Requires [NSIS 3.13](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/) and a framework-dependent win-x64 `dotnet publish` directory. The installer includes the app binaries, icon and license notices, but no .NET runtime, drivers or FFmpeg. Install those prerequisites separately; this installer does not download them or change firewall rules.

From the `EkranKalem` root (PowerShell):

```powershell
dotnet publish windows/ControlPanel -c Release -r win-x64 --self-contained false -o artifacts/Windows-0.6.0
$compiler = 'C:\path\to\nsis-3.13\makensis.exe'
$publish = (Resolve-Path 'artifacts/Windows-0.6.0').Path
$setup = Join-Path (Resolve-Path 'artifacts').Path 'EkranKalem-Setup-0.6.0-x64.exe'
& $compiler "/DPACKAGE_DIR=$publish" "/DOUTPUT=$setup" /DVERSION=0.6.0 'packaging/ekrankalem.nsi'
```

`PACKAGE_DIR` must contain `EkranKalem.exe` and the complete publish output. `VERSION` is installer/Apps metadata; it does not rebuild or version the payload. For isolated installer QA only, add `/DPRODUCT_ID=EkranKalem-QA /DPRODUCT_NAME=EkranKalem-QA` before the `.nsi` path. These definitions isolate the install folder, HKCU Apps uninstall key, Start menu shortcut and optional desktop shortcut; they do not change the real EkranKalem uninstall entry. Use a different `OUTPUT` for QA.

Install with the UI, or silently with `EkranKalem-Setup-0.6.0-x64.exe /S`. The fixed per-user destination is `%LOCALAPPDATA%\Programs\EkranKalem`; using a different path is rejected. The optional desktop shortcut is **off by default**, and an existing same-name shortcut is never overwritten. An unrelated Start menu shortcut blocks installation. Close the installed program before upgrading; the installer will not kill it.

Uninstall via Windows Installed apps (HKCU entry) or the installed `Uninstall.exe`. It removes the installed binaries and installer-created shortcuts/registry entry, not other files saved in the directory. `%LOCALAPPDATA%\EkranKalem` holds pairing and state separately and is untouched.
