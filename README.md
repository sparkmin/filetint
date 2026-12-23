# FileTint

https://github.com/user-attachments/assets/ceb2a065-0d6b-4e84-9ab5-e2deb0d0d0f8

FileTint colours the rows of matching files and folders in Windows File Explorer. The video is drawn; this is a real File
Explorer window with three rules:

![File Explorer on Windows 11 showing a project folder: .claude is orange, .env is pink, AGENTS.md and CLAUDE.md are yellow](docs/explorer.png)

<sub>Screenshot of File Explorer in Microsoft Windows 11. Used with permission from Microsoft.</sub>

## What it does

- You make rules. A rule matches an item when every condition you turned on matches.
  - Type: files only or folders only
  - Name: contains, starts with or is one of the names you list, with or without the extension
  - Extension: one of the extensions you list
  - Date modified: within N days, more than N days ago or between two such ages, or on or after, on or before, or
    between dates you pick
  - Size: at least, at most, or between two sizes
- A rule applies to all folders or to the folders you list (up to 20, each with or without its subfolders), and it can
  skip folders (up to 20). Rules for all folders also leave out the folders on a shared exclusion list (up to 50).
- You can also paint single files and folders directly. In File Explorer, Shift+right-click them (or use "Show more
  options") and choose FileTint. That menu paints one or several selected items, sets an item not to be painted by
  the rules, starts a rule from an item's name or for a folder, excludes a folder from the rules for all folders, and
  opens the rule that paints an item. An item painted directly keeps its colour when it is renamed or moved within its
  drive (not on network locations or FAT and exFAT drives). The settings app lists these items too.
- Which colour an item gets: its direct colour first, then rules for an inner folder before rules for the folders
  around it, and in one folder the rule higher in the list. You order the rules by dragging them or from their menu. A
  rule can be turned off without deleting it.
- In the settings app, the rule or directly painted item you deleted last comes back with Undo on the bar that appears,
  or with Ctrl+Z, until that bar closes.
- The row gets the background colour you chose, or a horizontal or vertical gradient between two colours, and, if you
  want, a text colour. A rule can have other colours for the dark theme. The settings app warns when the text would be
  hard to read and offers readable text colours.
- By default there can be 100 rules and 500 items painted directly. You can raise these limits (up to 1,000 and 5,000)
  under the rule list; higher limits can make File Explorer pause briefly when rules change and when a window opens.
- It works in the Details, Icons, List, Tiles and Content views, in both the light and the dark theme.
- The rules are saved in `%LOCALAPPDATA%\FileTint\rules.ini` as you change them, and Explorer windows that are already
  open pick them up right away. A rule with an invalid condition is not saved: File Explorer keeps its last valid
  version until you fix it.

## Layout

| Folder | Contents |
|---|---|
| `settings/` | The settings app: the window where you set the rules and pick colours (WPF, .NET 10). It follows the Windows theme and, unless you pick a language with its globe button, the Windows display language. Its languages are those in `strings/` (English, Korean and Japanese for now); any other display language shows English. |
| `explorer/` | The Explorer helper DLL. It loads into File Explorer as a Browser Helper Object (BHO), colours the rows and adds FileTint to the right-click menu (C++). The menu follows the Windows display language; `strings.ps1` builds its words into the DLL from `strings/`. |
| `setup/` | `FileTint-Setup.exe`, which installs and removes FileTint. It carries the DLL, the settings app and the words of each language inside it. |
| `strings/` | Each language's words for the settings app, the Explorer menu and the setup, one file per language (`en.json`, `ko.json`, `ja.json`). A new file named by a language's two- or three-letter code, with at least `LanguageName`, adds that language to all three; texts it lacks show in English. Every build first checks the files (`check.ps1`) and stops on an error. |
| `docs/` | Design notes (colour picker, rule conditions) with screenshots |

## Building

- Settings app: you need the .NET 10 SDK. Run `powershell -ExecutionPolicy Bypass -File settings\build.ps1` to get
  `settings\FileTint.Settings.exe`, one self-contained file of about 60 MB that carries the .NET runtime, so the PC it
  runs on needs no .NET install. The runtime's own notices come out beside it (`DOTNET-THIRD-PARTY-NOTICES.txt`).
  - `settings\NuGet.config` lists no package source, so the build never downloads anything. It needs the win-x64
    runtime packs (`Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`) of your
    SDK's .NET version in the local NuGet package cache. If the build reports them missing, delete that file to let it
    download them from nuget.org.
- Helper DLL: you need Visual Studio 2022, or its Build Tools, with the C++ x64 tools.
  Run `explorer\build.cmd` to get `explorer\FileTint.dll`.
- Setup: build the two above first, then run `powershell -ExecutionPolicy Bypass -File setup\build.ps1` to get
  `setup\FileTint-Setup.exe`.

## Installing and removing

- FileTint needs Windows 11 (build 22000 or later) on an x64 PC. The setup checks this first and installs nothing on any
  other PC.
- Run `FileTint-Setup.exe` and allow it to make changes (it needs administrator rights, because File Explorer reads
  its helpers from the machine-wide part of the registry). It installs into `C:\Program Files\FileTint`, adds
  the settings app to the Start menu ("FileTint Settings" in English) and an entry to the Windows app list. New File
  Explorer windows are coloured from then on.
- FileTint is not code-signed yet.
  - When you run the setup, Windows may show "Windows protected your PC". If you trust the file you downloaded, choose
    "More info", then "Run anyway".
  - Smart App Control, when it is on, blocks unsigned apps. FileTint is likely not to work on such a PC for now.
- To remove FileTint, use Settings > Apps > Installed apps > FileTint > Uninstall. You can also delete your rules
  there.
- File Explorer keeps the helper loaded once a folder window has used it. When you update or remove FileTint while
  that is so, you choose between finishing later (the default) and restarting File Explorer right away.
  - Removing: new windows stay plain at once, open windows lose their colours at your next sign-in, and the files are
    deleted when the PC restarts.
  - Updating: the new helper waits beside the old one and takes its place when the PC restarts. Loading it earlier
    would put two copies of the helper into the same File Explorer process.
- Unattended use: `FileTint-Setup.exe /quiet` installs, `FileTint-Setup.exe /uninstall /quiet` removes. Add
  `/restart-explorer` to restart File Explorer instead of finishing later, `/remove-rules` to delete the rules on
  removal, and `/log:<path>` to choose the log file (by default a new `%TEMP%\FileTint-Setup-<random>.log` each time).
  The exit code is 0 when done, 3010 when something finishes at the next sign-in or restart, 1 on an error and 2 when
  the PC cannot run FileTint.
- The setup window follows the Windows display language, in the languages of `strings/` (English, Korean and Japanese
  for now; English for any other). `/lang:<code>`, such as `/lang:ja`, chooses one.

## Status and cautions

- FileTint is still in development. Its automatic tests, setup included, run inside Windows Sandbox on Windows 11;
  outside it, it has been installed and used on one Windows 11 PC so far.
- The helper DLL runs inside File Explorer and relies on functions (`dui70.dll`) and memory layouts that Windows does
  not document.
  - A Windows update that changes them can stop the colouring.
  - The DLL checks itself so as not to colour the wrong files. When a check fails for a file list, that list stays
    plain and the next one is checked again. When a read of Explorer's memory that the colouring depends on fails, the
    DLL turns itself off until File Explorer restarts. When only the functions for text colours are missing, rows get
    their background only.
- Diagnostic log: off by default. To turn it on, add a string value `LogFolder` under
  `HKEY_CURRENT_USER\Software\FileTint` that names an existing folder, then restart File Explorer. The helper then
  writes `command.log` and `timeline.csv` there. Delete the value to turn it off again. Removing FileTint with "Also
  delete my rules" deletes this setting too.
- The software comes with no warranty of any kind (see `LICENSE`).

## Licence

- FileTint is under the MIT License (`LICENSE`).
- The HCT colour maths in the settings app is ported from Google's Material Color Utilities and stays under the
  Apache License 2.0 (`THIRD-PARTY-NOTICES.md`).
- The built settings app carries the .NET runtime and WPF, which are under the MIT License, and the built helper DLL
  carries parts of the Microsoft Visual C++ runtime, which are under Microsoft's terms (`THIRD-PARTY-NOTICES.md`).
- If you distribute built binaries, include `LICENSE`, `THIRD-PARTY-NOTICES.md` and `DOTNET-THIRD-PARTY-NOTICES.txt`
  with them. The setup carries all three and installs them.
- Microsoft, OneDrive and Windows are trademarks of the Microsoft group of companies. FileTint is an independent
  project and is not affiliated with or endorsed by Microsoft.
