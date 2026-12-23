# Rule conditions: date modified and size — design notes

The screenshots in `rule-conditions/` were taken again on 2026-12-18 from the English settings app of that day
(`3-error-days.png`, `7-ranges.png` and `8-range-error.png` on 2026-12-19, after the number boxes changed), so they
show the current layout rather than the one-rule window this document describes (see "Later changes").
`settings-check.ps1` there is the script that drove the 2026-12-01 app and took the first screenshots; it does not
work with the current app.

- Written: 2026-12-01
- Status: the project owner chose on 2026-12-01: option A for the settings window (three condition rows, each turned
  on with a checkbox), relative dates only, and every condition that is on must match (AND). The DLL uses approach A
  (folder view items, section 2). Built the same day: the settings app (`settings/Window.xaml`, `settings/Settings.cs`,
  screens in `rule-conditions/*.png`) and the DLL (`explorer/command.cpp`), tested in Windows Sandbox (10 steps
  passed). Later the same day, the four remaining tests (hidden extensions, a 600-item folder, tabs, other views) found
  three problems, which were fixed (below).
- Ranges added (2026-12-01): the date and size direction lists gained a "between" choice. Choosing it shows a second
  box ("7 ~ 30 days ago", with the date range on the line below; "1 ~ 10 MB"). The first value must be smaller than
  the second; otherwise the box turns red, a message explains why, and Apply is off. `rules.ini` then holds both keys:
  for dates `ModifiedBeforeDays` (the near end) and `ModifiedWithinDays` (the far end), for sizes `MinSize` and
  `MaxSize`. A one-direction rule is written as before. The DLL reads both keys together and colours a file only when
  both match; an empty range (before ≥ within, or min > max) turns the whole rule off. Screens:
  `rule-conditions/7-ranges.png`, `8-range-error.png`. Tested in Windows Sandbox (6 steps passed).
- Later changes (state on 2026-12-19):
  - The day and size number boxes have no clear (×) button, so their digits stay visible while typing. A box whose
    value is not a whole number in range turns red by itself (`3-error-days.png`); in a range, both boxes turn red
    only when their order is wrong. When the size condition list wraps to the next line, it starts where the row
    starts, as the date's does (`7-ranges.png`).
  - More conditions: the type (files only or folders only, `Kind`), several names (`Keyword`, joined with `|`), how a
    name is compared (contains, starts with or is, `Match`) and whether with the extension (`WithExtension`), the
    extension (`Extensions`), and dates picked from a calendar (`ModifiedFrom`, `ModifiedUntil`).
  - Several rules: `rules.ini` holds `[Rule1]`, `[Rule2]`, ... in list order instead of `[Global]` (the settings app
    still reads a file with only `[Global]` as one rule). A rule can apply to chosen folders (`Folder`, `Folder2`, ...
    with `Subfolders`, `Subfolders2`, ...) and skip folders (`ExcludeFolder1`, ...). Items painted directly are
    `[Item1]`, `[Item2]`, ...
  - The settings app is now WPF on .NET 10, follows the Windows theme, and is in English, Korean and Japanese.
  - Section 2 describes the DLL as it was first built; the comments in `explorer/command.cpp` describe it now.

### What the Windows Sandbox tests showed (2026-12-01)

- In UI Automation, a Details-view row has one child per column. Its name is the column header ("Date modified") and
  its value (ValuePattern) is the visible text.
- The date cell text equals `IShellFolder2::GetDetailsOf`. The size cell does not: the screen shows "1KB" and
  "12,288KB" (always KB), while GetDetailsOf gives "1.00KB". So sizes are compared with
  `PSFormatForDisplayAlloc(System.Size, PDFF_ALWAYSKB)`. Because of this difference the first build's check details
  skipped the list and coloured nothing (and coloured no wrong row).
- Cost (6 files): building the view item table took 124–275 µs, judging one row about 40 µs (64 judgements, 2.8 ms).
  The 600-item folder was measured later (below).
- When the rule changes, a list that check details skipped is connected again with the new rule. At that time, if a
  new window's first connection was skipped, that window did not listen for rule changes (older behaviour; fixed
  later, when windows started to listen for rule changes from the moment they open).
- A deliberately wrong build (`/DGUARD_TEST_ITEM`, where each name points to the item at the next position) was
  stopped by check details every time (log: "view position 1 for <name> holds <another name>"). No row was coloured
  wrongly.
- First implementation: 13 condition test steps passed; the regression tests (basic, sort, tabs, text colour) gave the
  same results as the previous build.

### The four remaining tests (2026-12-01 evening)

- **Other views: two problems found and fixed.** In the Tiles and Content views the size text is "1.00KB", so check
  details skipped the list and nothing was coloured. In the Icons views (small, medium, large) only the items in the
  first column were coloured: the scan before painting hit-tests only a vertical line at the left of the list, and the
  listener callback defers its judgement for rules that need item data. Fixes: a size text counts as equal if it is
  that item's value in either the "1KB" or the "1.00KB" format (dates stay strict). When the rule uses item data and
  the view is not Details, the scan also judges every child row of the container it connected. After the fix 19 steps
  passed, including the text colour.
- **Hidden extensions:** when two items with the same visible name disagree on the conditions, neither is coloured
  (log: "2 items named <name> disagree"); when they agree, both are. When the top two rows had the same name, check
  names skipped the whole list with "two rows both named" (for name rules too, older behaviour). Fix: the second row
  checked is the first following row with a different name (up to 8 rows; if all are the same, skip as before). After
  the fix 8 steps passed. The sandbox has no file types registered for .txt, .log, .ini or .xml, so their extensions
  do not hide; .htm and .html were used instead.
- **Two tabs:** with files of the same name but different dates in two tabs, switching tabs and changing the rule
  passed 8 steps. Check view picked tab 1 and tab 2 in turn, and check details compared with that tab's dates.
- **600-item folder** (with text colour): wheel, dragging the scroll bar thumb, End and Home, then switching the open
  window to a size rule and scrolling again passed 11 steps; the colouring was right within 0.1 s of scrolling. Cost:
  connecting took about 40 ms from the paint to the first colouring (8 ms with a name-only rule), of which building
  the 600-item table took about 23 ms. Judging one row averaged about 40 µs (860 judgements, 34 ms); reading a name
  took 0.3 µs.
- **Wrong build:** with `/DGUARD_TEST_ITEM`, check details stopped it in every view; no item or text was coloured.
- Regression after the fixes: conditions 13, other views 19, 600 items 11 and sort 6 steps passed; basic and tabs
  gave the same results as before.
- Left: a row that crosses the "within N days" boundary as time passes changes at the next paint (it stays as it is
  while the window is left alone). A list skipped by check details in one view stays skipped after switching views
  until the rule changes.

### Icons and List views of the 600-item folder (2026-12-01 night)

- A rule "modified within 7 days + at least 1 MB" (50 items) with a text colour, in the small, medium and large Icons
  views and the List view: switching views in an open window, opening a new window in that view, wheel, dragging the
  scroll bar, End, Home, and changing the rule in an open window all passed. Nothing outside the targets was coloured
  and every target was coloured 0.1 s after each move.
- One scan judges only the items Explorer has created (List at most 145, medium 89, large 77, small 43). Average /
  longest scan: List 3.4 / 15.0 ms, medium 2.3 / 13.0 ms, large 1.8 / 6.4 ms, small 1.0 / 6.2 ms, Details
  0.7 / 4.4 ms. No scan took more than 16 ms (in the first run, List once took 21 ms), so this was left as it is. To
  make it cheaper, the judgement for each item could be kept until the rule, the folder or the item changes (now it is
  kept only 50 ms between scans).
- `command.cpp` writes a scan cost line when a window closes (number of scans, total and longest time, scans over 8
  and 16 ms, rows in container scans).
- Starting point: the project owner's idea that the date modified or the size could also be conditions
  (2026-12-01).

## 1. Conditions

| Condition | What can be chosen | Stored value | Notes |
|---|---|---|---|
| Name | the name contains [word] | `Keyword` | As before, but it can now be turned off (empty value) |
| Date modified | modified within the last [N] days / modified more than [N] days ago | `ModifiedWithinDays` or `ModifiedBeforeDays` (whole days, 1–36500) | The boundary is "N × 24 hours from now". The screen also shows the computed boundary time (for example "after 2026-11-24 18:31") |
| Size | [N] [KB, MB, GB] or more / or less | `MinSize` or `MaxSize` (bytes, 1 KB = 1024 bytes) | The same unit as Explorer's KB display. Whole numbers only |

- **Combination: every condition that is on must match (AND).** With a single rule, OR only serves rare cases such as
  "files containing a word, or large files, in the same colour". With several rules, OR would be two rules.
- At least one condition must be on to save. With the name condition off and only the date on, the rule means "every
  item modified within the last 7 days".
- Folders: a folder has no size value, so a rule with the size condition on never colours folders. The date condition
  uses the folder's date modified.
- Absolute dates (for example "after 2026-11-01") are not part of this design. If needed, a key such as
  `ModifiedAfter=2026-11-01` can be added. (Added later as `ModifiedFrom` and `ModifiedUntil`.)

### rules.ini example

```ini
[Global]
Keyword=invoice
Color=#B6EADA
TextColor=#0028D7
ModifiedWithinDays=7
MinSize=10485760
```

- This is the one-rule file of that time; the keys now sit under `[Rule1]`, `[Rule2]`, ... (see "Later changes").
- UTF-16, one line per key; a missing key means that condition is off. `Keyword`, `Color` and `TextColor` keep their
  meaning.
- Sizes are stored in bytes. When the settings app opens, it shows the largest unit that divides the value
  (10485760 → 10 MB).
- **If a condition key is present but its value is invalid, the DLL does not use the rule at all.** Ignoring an
  invalid condition would colour more rows than intended. This differs from an invalid `TextColor`, which just leaves
  the theme text colour (harmless).
- A DLL from before this change does not know the new keys: given `Keyword=invoice` and `ModifiedWithinDays=7` it
  would ignore the date and colour every "invoice" file, and it would not colour anything for a rule with an empty
  name. The DLL and the settings app therefore change together.

## 2. How the Explorer DLL gets a row's date and size

The DLL knows a row only by its accessible name (dui70 `GetAccName`), which gives the file name. There is no public way
from a row element to the file item (PIDL): the item object behind a row holds no PIDL, and the row's internal index
follows name order, which differs from the view order that public APIs use.

| Approach | What it does | Assessment |
|---|---|---|
| **A. Folder view items (chosen)** | On connecting, find that list window's `IShellView` and take its `IFolderView2`. Find the view item by the row name and read `PKEY_DateModified` and `PKEY_Size` from its `IShellItem2` | Public API. The same source (the values in the item's PIDL) as the "Date modified" and "Size" columns, so the disk is not read again. Independent of sorting, grouping, view type and visible columns |
| B. Text of the row's cells | Parse the "Date modified" and "Size" cell text (UIA value) of a Details row | Works only in the Details view with those columns visible. The date format follows the locale and settings, and the size is rounded up to KB, so it is not exact. Used only for checks |
| C. Path + file name | `GetFileAttributesEx` on the folder path plus the row name | With hidden extensions the row name is not the real file name. Search results and libraries span several folders. Slow on network folders |

### Details of approach A

- **Finding the view:** keep the `IShellBrowser` each tab gives the BHO through `SetSite` on this window's thread.
  On connecting, pick the one whose `QueryActiveShellView` window equals the parent (`SHELLDLL_DefView`) of the list
  window being connected. An earlier build used `QueryActiveShellView` → `IFolderView2` at connection time. It
  returned E_FAIL while a window was just opening (inside `SetSite`).
- **Row → item:** the item whose display name within its folder (`SIGDN_PARENTRELATIVE`) equals the row name. A
  "name → view index" table is built, and each use checks that the item at that index still has the same name. If it
  does not (sorting, renaming, new files), the table is built again. Values are not stored in the table but read from
  the view item each time, so they follow Explorer when it refreshes an item after a file changes.
- **Two or more items with the same name:** with hidden extensions, `report.docx` and `report.pdf` both show as
  "report". If both items give the same result, that result is used; if not, the row is not coloured (logged once in
  command.log).
- **When rows are judged again:** as before, on every paint, scroll and row change. When a file's size changes,
  Explorer repaints that row, so it follows. A row that crosses the "last 7 days" boundary as time passes changes at
  the next paint (it stays as it is while the window is left alone).
- **Rules with only a name condition:** no view is looked up, and everything works exactly as before.

### Checks needed

- **check view:** the window of the chosen `IShellView` must be the parent of the connected list window. If none is
  found, a rule with a date or size condition skips that list.
- **check details:** the two visible rows used by the name check must be found among the view items by name. In the
  Details view, when a "Date modified" or "Size" cell is visible, its UIA text must equal the same column's text for
  the same item (`IShellFolder2::GetDetailsOf`). On a mismatch the list is skipped.
- Reads of Explorer's internal memory do not increase (names come from `GetAccName` as before; dates and sizes come
  from public COM calls). The new check verifies that the item found by name is the item of that row.

### To be confirmed (unverified at the time of writing)

- Whether `GetAccName` always equals the item's `SIGDN_PARENTRELATIVE` name (extensions hidden or shown, `.lnk`
  shortcuts, names localised through desktop.ini).
- The cost of building the table and of judging one row in a 600-item folder. Goal: a few ms for the table and a few
  µs per row. (Measured later; see above.)
- Whether `SetSite` comes once per tab with several tabs, and whether finding the view picks the right tab. (Tested
  later with two tabs; see above.)
- The search results view: search does not work in the Windows Sandbox used for testing, so it could not be tested.

## 3. Settings app layout

Before building, the current look, option A (three condition rows, each with a checkbox; recommended), option B (an
"add condition" button), and the error, empty and narrow-window states were sketched. Option A was chosen, and the
current app still has one row per condition, each turned on with a checkbox (the screenshots in `rule-conditions/`).
Neither option changed the colour picker or the Explorer preview (the decision to have no recommendations or contrast
lines stands).

- The settings app was WPF 4 then, so it did not follow the Windows dark theme. Its window looked the same in the dark
  theme; only the dark list row in the preview showed the dark theme. (Now it follows the Windows theme.)

## 4. Implementation order (as planned before the build)

1. An investigation build for Windows Sandbox: on connecting, find the view and log the visible rows' name → item,
   date, size and cost to command.log (colouring unchanged). Check "To be confirmed" first.
2. `command.cpp`: read the rule (new keys), judge the conditions, check view and check details.
3. Settings app: the chosen layout, saving and loading, error messages.
4. Test modes for conditions: files with different dates and sizes (the test script sets the file times), name + date,
   date only, size only, changing the sort, same names with hidden extensions, and regression (basic and others).
