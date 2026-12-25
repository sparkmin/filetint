# FileTint

**Color-code files and folders in Windows 11 File Explorer.**

https://github.com/user-attachments/assets/91bb1bb3-d8c6-4cbf-8543-bb55835a0fbf

FileTint paints whole rows in File Explorer, so the items that matter stand out in a long list. Shift+right-click
one file and pick a color, or make a rule such as "names that contain *invoice* are yellow" and let it paint new files
too.

### [Download FileTint for Windows 11](https://github.com/sparkmin/filetint/releases/latest/download/FileTint-Setup.exe)

Windows 11 on an x64 PC · English, Chinese (Simplified), French, German, Japanese, Korean, Portuguese (Brazil) and Spanish · Free and open source (MIT) · [Release notes](https://github.com/sparkmin/filetint/releases/latest)

> [!NOTE]
> FileTint is new. It is not code-signed yet, and outside its automatic tests it has been used on one PC so far.
> Please read [Before you install](#before-you-install).

The video is drawn. This is a real File Explorer window with three rules:

![File Explorer on Windows 11 showing a project folder: .claude is orange, .env is pink, AGENTS.md and CLAUDE.md are yellow](docs/explorer.png)

<sub>Screenshots of File Explorer on this page: Microsoft Windows 11. Used with permission from Microsoft.</sub>

You can also paint with any other color or a gradient of two, and pick the text color. These rows are drawn:

<p>
<img src="docs/colors-solid.png" width="396" alt="Six rows in one color each: Invoices yellow, Family photos pink, Travel plan.docx light blue, Recipes orange, Demo.mp4 purple with white text, Contract.pdf pale blue with blue text">
<img src="docs/colors-gradient.png" width="396" alt="Six rows in two colors each: Garden white to green, Night sky.jpg blue to purple with white text, Summer 2026 yellow to pink, Novel draft.docx light blue to lilac, Budget.xlsx pale yellow to orange from top to bottom, Backup navy to teal with light blue text">
</p>

## What you can do with it

| When you want to | Paint |
|---|---|
| Find the files that matter in a code project | `.env` pink, `AGENTS.md` and `CLAUDE.md` yellow, the `.claude` folder orange, as in the File Explorer window above |
| See what you worked on this week | Documents modified in the last 7 days |
| Clean up your Downloads folder | Files of 1 GB or more, in that folder only |
| Spot every invoice | Names that contain "invoice", in all folders |
| Keep one folder in sight | That folder, with Shift+right-click |

## Install

1. [Download `FileTint-Setup.exe`](https://github.com/sparkmin/filetint/releases/latest/download/FileTint-Setup.exe)
   (about 60 MB) and run it.
2. Allow it to make changes, then choose **Install**.
3. Open a new File Explorer window. Windows that were already open need to be closed and opened again.

You don't need to install .NET or anything else.

### Before you install

- **Your files stay as they are.** FileTint draws the color in File Explorer and keeps your rules in a file of its own.
  It doesn't change your files, and it doesn't connect to the internet.
- **Windows may warn you.** FileTint is not code-signed yet, so you may see "Windows protected your PC". If you
  downloaded the file from this page and trust it, choose **More info**, then **Run anyway**. On a PC with Smart App
  Control turned on, FileTint is likely not to work for now.
- **It asks for administrator rights.** File Explorer reads its add-ons from a part of the registry shared by everyone
  on the PC, and only an administrator can write there.
- **It has been tested on two versions of Windows 11:** 24H2 (build 26100), by automatic tests in Windows Sandbox, and
  26H2 (build 26300), in use on one PC. Other versions may work, but they are untested. To see yours, press
  **Windows+R**, type `winver` and press **Enter**.
- **It runs inside File Explorer**, so a fault in FileTint could slow File Explorer down or make it close. You can
  remove FileTint from Windows Settings without opening a File Explorer window. A Windows update can also stop
  the coloring. See [Questions](#questions) and [Known limitations](#known-limitations).

## Quick start

### Paint one file or folder

1. In File Explorer, hold **Shift** and right-click the item.
2. Choose **FileTint** > **Paint another color**, then a color.

The row changes right away. To take the color off, open the same menu and choose **Remove the direct color**.

![File Explorer with the right-click menu open on Budget 2027.xlsx: FileTint, Paint another color, and a list of six colors](docs/menu.png)

### Make a rule

This one paints every file and folder with "invoice" in its name:

1. Open **FileTint Settings** from the Start menu and choose **Add rule**.
2. Type `invoice` and press **Enter**. Capital letters don't matter unless you turn on **Match case**.
3. Under **Color**, pick another color if you don't want yellow.

There is no Save button. Changes are saved as you make them, and open File Explorer windows follow right away.

![FileTint Settings with one rule, whose name condition contains "invoice"](docs/settings.png)

## Features

- **Conditions.** Match by type (file or folder), name, extension, date modified and size. An item must meet every
  condition you turn on.
- **Places.** A rule can apply everywhere or only in folders you choose, with or without their subfolders, and it can
  skip folders.
- **Colors.** Pick any background color, a gradient between two colors, and a text color. A rule can use other colors
  in the dark theme. FileTint warns you when text would be hard to read.
- **Single items.** Paint one or several selected items directly, or keep an item from being painted by the rules.
- **Order.** When more than one color fits, an item's direct color comes first, then rules for the innermost folder. In
  the same folder, the rule higher in the list wins. Drag rules to reorder them, or switch one off without deleting it.
  **Undo** or Ctrl+Z brings back the rule you just deleted.

It works in the Details, List, Tiles, Content and Icons views, in the light and the dark theme. Colors show only in File
Explorer windows, not on the desktop or in the Open and Save windows of other programs.

<details>
<summary>Limits</summary>

- You can have 100 rules and 500 directly painted items. **Change limits** under the rule list raises this to 1,000 and
  5,000, but high limits can make File Explorer pause briefly.
- A rule can list up to 20 folders and skip up to 20. The list of folders that "All folders" rules leave out holds 50.
- A rule with a mistake in it is not saved. File Explorer keeps its last working version until you fix it.

</details>

## Questions

**I installed it, but nothing is colored.**
Close your File Explorer windows and open them again. Then check in FileTint Settings that the rule is switched on and
says "Applied in File Explorer". If there is still no color, a Windows update may have changed something FileTint relies
on. Please [open an issue](https://github.com/sparkmin/filetint/issues).

**File Explorer has become slow or keeps closing. What can I do?**
Remove FileTint and see if that helps. Press **Windows+I**, go to **Apps > Installed apps > FileTint > Uninstall**, and
choose **Restart File Explorer now** if the setup offers it. Your rules stay on the PC, so you can install FileTint again
later. If removing it helped, please [open an issue](https://github.com/sparkmin/filetint/issues) with your Windows build.

**I don't see FileTint when I right-click.**
Hold Shift while you right-click. To have it without Shift, turn on **Show more options** in Windows under
**Settings > Personalization > Context menu**; FileTint is then under that entry.

**Does an item keep its color when I rename or move it?**
A directly painted item does, as long as it stays on the same drive. On network locations and on FAT or exFAT drives
(many USB sticks), renaming or moving it removes the color.

**Will other people see my colors?**
No. The colors are not part of the files. They show only on your PC, in your Windows account.

**Where are my rules?**
In `%LOCALAPPDATA%\FileTint\rules.ini`. Copy that file to back them up.

## Update or uninstall

- **Update:** download the new setup and run it. Your rules stay.
- **Uninstall:** go to **Settings > Apps > Installed apps > FileTint > Uninstall**. Your rules stay on the PC unless you
  select **Also delete my rules**.

File Explorer may still be using FileTint at that moment. The setup then lets you choose:

| | Finish later (default) | Restart File Explorer now |
|---|---|---|
| **Update** | The new version takes over when the PC restarts | It takes over at once; open File Explorer windows close |
| **Uninstall** | Open windows may stay colored until you next sign in | Colors go away at once; open File Explorer windows close |

## Known limitations

- FileTint relies on functions and memory layouts inside File Explorer that Microsoft does not document. **A Windows
  update can stop the coloring.** FileTint checks itself so as not to color the wrong files: when a check fails, the list
  stays plain, and after some failures FileTint turns itself off until File Explorer restarts.
- It is still in development. Its automatic tests run only in Windows Sandbox on Windows 11.
- It comes with no warranty of any kind (see [LICENSE](LICENSE)).

## For developers

[Development notes](docs/development.md) cover the project layout, building from source, unattended setup, the
diagnostic log and how to add a language.

## License

FileTint is under the [MIT License](LICENSE). Parts from others, such as Google's Material Color Utilities (Apache
License 2.0), the .NET runtime and the Visual C++ runtime, keep their own terms, listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Microsoft, OneDrive and Windows are trademarks of the Microsoft group of companies. FileTint is an independent project
and is not affiliated with or endorsed by Microsoft.
