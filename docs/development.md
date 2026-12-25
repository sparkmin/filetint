# Development notes

For people who build FileTint, install it on many PCs or look into a problem. To just use it, see the
[README](../README.md).

## Project layout

| Folder | Contents |
|---|---|
| `settings/` | The settings app (WPF, .NET 10). It follows the Windows theme and, unless you pick a language with its globe button, the Windows display language. |
| `explorer/` | The File Explorer helper DLL (C++). It loads into File Explorer as a Browser Helper Object (BHO), colors the rows and adds FileTint to the right-click menu. The menu follows the Windows display language; `strings.ps1` builds its words into the DLL from `strings/`. |
| `setup/` | `FileTint-Setup.exe`, which installs and removes FileTint. It carries the DLL, the settings app and the words of each language inside it. |
| `strings/` | The words of the settings app, the menu and the setup, one file per language (`en.json`, `de.json`, `ja.json` and so on). |
| `docs/` | These notes, and design notes on the [color picker](color-guidance-design.md) and [rule conditions](rule-conditions-design.md) |

## Building

1. **Settings app.** You need the .NET 10 SDK. Run
   `powershell -ExecutionPolicy Bypass -File settings\build.ps1` to get `settings\FileTint.Settings.exe`, one
   self-contained file of about 60 MB that carries the .NET runtime. The runtime's own notices come out beside it
   (`DOTNET-THIRD-PARTY-NOTICES.txt`).
   - `settings\NuGet.config` lists no package source, so the build never downloads anything. It needs the win-x64 runtime
     packs (`Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`) of your SDK's .NET
     version in the local NuGet package cache. If the build reports them missing, delete that file to let it download
     them from nuget.org.
2. **Helper DLL.** You need Visual Studio 2022, or its Build Tools, with the C++ x64 tools. Run `explorer\build.cmd` to
   get `explorer\FileTint.dll`.
3. **Setup.** After the two above, run `powershell -ExecutionPolicy Bypass -File setup\build.ps1` to get
   `setup\FileTint-Setup.exe`.

If you distribute built binaries, include `LICENSE`, `THIRD-PARTY-NOTICES.md` and `DOTNET-THIRD-PARTY-NOTICES.txt` with
them. The setup carries all three and installs them.

## Adding a language

Add a file to `strings/` named by the language's two- or three-letter code, with at least `LanguageName` in it. That adds
the language to the settings app, the menu and the setup. Texts it lacks show in English, and so does any display
language without a file. A Windows in Traditional Chinese shows English too, because `zh.json` is in Simplified
Chinese. Every build first checks the files (`check.ps1`) and stops on an error.

## Unattended setup

| Option | What it does |
|---|---|
| `/quiet` | Installs without a window |
| `/uninstall /quiet` | Removes without a window |
| `/restart-explorer` | Restarts File Explorer instead of finishing later |
| `/remove-rules` | Deletes the rules on removal |
| `/lang:<code>` | Chooses the language, such as `/lang:ja` |
| `/log:<path>` | Chooses the log file. By default each run writes a new `%TEMP%\FileTint-Setup-<random>.log` |

| Exit code | Meaning |
|---|---|
| 0 | Done |
| 1 | Error |
| 2 | This PC can't run FileTint. It needs Windows 11 (build 22000 or later) on x64 |
| 3010 | Something finishes at the next sign-in or restart |

FileTint is installed into `C:\Program Files\FileTint`.

## How it finishes an update or a removal

File Explorer keeps the helper loaded once a folder window has used it.

- **Update:** the new helper waits beside the old one and takes its place when the PC restarts. Loading it earlier would
  put two copies of the helper into the same File Explorer process.
- **Removal:** new windows stay plain at once, open windows lose their colors at the next sign-in, and the files are
  deleted when the PC restarts.

## How the helper protects itself

The helper relies on functions in `dui70.dll` and on memory layouts that Windows does not document.

- When a check fails for a file list, that list stays plain and the next one is checked again.
- When a read of File Explorer's memory that the coloring depends on fails, the helper turns itself off until File Explorer
  restarts.
- When only the functions for text colors are missing, rows get their background only.

## Diagnostic log

The log is off by default. To turn it on, add a string value `LogFolder` under `HKEY_CURRENT_USER\Software\FileTint` that
names an existing folder, then restart File Explorer. The helper then writes `command.log` and `timeline.csv` there. To turn
it off again, delete the value and restart File Explorer. Removing FileTint with **Also delete my rules** deletes this
setting too.
