# Background and text colour guidance: design notes

- Written: 2026-12-01
- Status: on 2026-12-01 the project owner changed the direction (see "Decision" right below). The same day the
  settings app (`settings/Window.xaml`, `settings/Settings.cs`) got the new picker. Screens:
  `color-guidance/picker-1-hsv.png`, `picker-2-hct.png`, `picker-3-text.png`, and `picker-4-keyboard.png` for keyboard
  use. Also the same day, the Explorer DLL started to apply the rule's text colour (TextColor) to every column of a
  coloured row. The four screenshots were taken again on 2026-12-18 and show the English settings app of that day
  (see "Later changes"), not the first build.
- Later changes (state on 2026-12-18):
  - The settings app is now WPF on .NET 10, in English, Korean and Japanese. The picker is the same ring and square
    with the HSV/HCT switch. It edits whichever colour is selected: the row background, the text colour, or, with a
    gradient, the end colour; each also for the dark theme when "Use different colors" is on.
  - On 2026-12-16 a line above the ring started to name the colour being edited ("Editing", its swatch, then for
    example "Light theme · Text color"), and that colour's line among the colour fields got a faint accent mark.
  - On 2026-12-10 the project owner chose to add a low-contrast warning. Under the colour preview, when the text has
    less than 3:1 contrast against the row (at any point along a gradient) in either theme, a warning appears with a
    link that sets black or white text, whichever reads better. The picker itself still shows no recommendations or
    contrast lines. A new rule starts with black text on the default colour.
- Original goal: let the user pick the background colour and the text colour separately, and when one of them is
  set, show the range of colours for the other that read well and go well with it. The "show the range" part was
  dropped by the decision.

## Decision (2026-12-01)

**The picker is a ring and a square with no recommendations. The user chooses freely.**

- **Dropped:** recommended colours, guide lines (including the 3:1, 4.5:1 and 7:1 contrast lines), a "taste" area,
  and harmony grades. There was no warning for low contrast either (one was added on 2026-12-10; see "Later changes"
  above).
- **Picker:** a switch at the top chooses **HSV** or **HCT**.
  - HSV: the ring is hue H (0–360°); the square has saturation S (0–100%) across and value V (0–100%) up. The square
    is always full.
  - HCT: the ring is CAM16 hue (default viewing conditions); the square has chroma C (0–120) across and tone T
    (0–100, CIELAB L*) up. Cells that the screen (sRGB) cannot show are drawn as a checkerboard.
  - Switching the mode keeps the chosen colour and only moves the markers to its coordinates in the other space.
- **What it edits:** the same picker edits either "Row background" or "Text colour", whichever is selected. Both
  boxes also accept a typed `#RRGGBB`.
- **Preview:** the coloured row is shown in a light-theme list and a dark-theme list side by side.
- **Windows common colour dialog:** replaced by this picker (the common dialog cannot hold a ring and square or HCT).
- The expected look (ring + square, HSV/HCT switch, preview) was sketched and confirmed before it was built.

**Why**

- The project owner rated 160 combinations by hand (round 1: 18 backgrounds × 5 text colours; round 2: 10 light
  fills × 7 vivid text colours).
- Every rule in sections 2–4 below disagreed with those ratings.
  - The Material 3 approach (same hue, chroma 36): 0 of 10 light fills liked.
  - Tint and shade tables, and colours right at the 4.5:1 boundary: all disliked.
  - A taste formula fitted to the ratings (chroma 55, 7:1) matched 149 of 160, but its actual recommendations were
    rated "not good".
- So recommendations were removed and the choice was left to the user. The rest of this document is kept as the
  research record.
- Source marks
  - [full text]: the W3C text was read and checked
  - [partly read] / [abstract]: the part of a paper that was actually read
  - [secondary]: as summarised by another paper
  - (unverified): could not be read
- Check scripts: the `color-guidance/` folder next to this document (see "Recompute" below)

## 1. How colours were picked before this change

### Facts from the code (settings app and DLL before the picker)

| Item | What it was | Basis |
|---|---|---|
| Value the user sets | Only "row background". There was no text colour setting | `Window.xaml` |
| Input | A `#RRGGBB` box (regex check, at most 7 characters) and a "Pick colour" button | `Settings.cs`, `Window.xaml` |
| Colour window | The Windows common `ColorDialog` in full mode. The chosen R, G and B bytes become hex | `Settings.cs` |
| Range | 24-bit sRGB, 16,777,216 colours. No alpha (transparency) | same |
| Default colour | `#FFDB6E`. The automatic tests used `#B6EADA` | `Settings.cs` |
| Storage | `Color=` in `%LOCALAPPDATA%\FileTint\rules.ini` | `Settings.cs` |
| Painting | The DLL accepts only `#` and 6 hex digits and fixes alpha at 0xFF, so the fill is fully opaque. There is no background image or translucency | `explorer/command.cpp` |
| Text colour | Explorer's theme colour as it is (measured values below) | measured in Windows Sandbox |
| Text size and weight | At 100% scaling the glyphs are 12 px high, the coloured band 24 px and the row pitch 28 px. Normal weight | measured on screenshots |
| Final background | A coloured row shows its fill colour, not the selection colour, even while selected | measured in Windows Sandbox (89% of the row) |

Measured theme text colours:

| Theme | Name column | Date column | List background |
|---|---|---|---|
| Light | `#000000` | `#6D6D6D` | `#FFFFFF` |
| Dark | `#FFFFFF` | `#DEDEDE` | `#191919` |

### Further assumptions

- The font is taken to be Segoe UI and Malgun Gothic at 9 pt. This agrees with the screen measurements, but the font
  names were not checked.
- The background on mouse hover was not checked.
- A future text colour applies to every column of a coloured row (name, date, type, size). Calling
  `SetForegroundColor` on each column cell inside the row worked in a test build. At that time the text colour went
  missing after an open window was switched from the dark to the light theme, and the cause was not yet known (see
  "Open questions").
- At 125% or 150% display scaling the text is still about 9 pt, so it counts as "normal text".

## 2. Finding the range for the other colour when one is fixed

### Criteria

- **Relative luminance.** Each sRGB channel value c (0–1) becomes c/12.92 when c ≤ 0.04045, and
  ((c+0.055)/1.055)^2.4 otherwise. Then L = 0.2126R + 0.7152G + 0.0722B. The 0.04045 was 0.03928 before May 2021;
  the text says this makes no practical difference. ([G18][g18] [full text])
- **Contrast ratio.** (L1+0.05)/(L2+0.05), with L1 the lighter one. ([G18][g18] [full text])
- **Which level.** Explorer text is 9 pt normal weight, so it is not "large text". Large text is 18 pt or more, or
  14 pt bold or more, roughly 24 px and 18.5 px. ([definition][large], [Understanding 1.4.3][u143] [full text])
  - The pass level is **4.5:1 (AA)**. ([1.4.3][u143])
  - **7:1 (AAA)** is used as the "comfortable" level. ([1.4.6][u146])
  - 4.5:1 compensates for the contrast-sensitivity loss of about 20/40 vision, and 7:1 for about 20/80.
    ([Understanding 1.4.3][u143] [full text])
- **No rounding.** Computed values are not rounded: 4.499:1 fails 4.5:1. ([Understanding 1.4.3][u143] [full text])
- **Margin at the boundary.** Thin fonts can render lighter because of anti-aliasing, so it is better to keep some
  distance from the boundary. ([Understanding 1.4.3][u143] [full text])

### Background fixed → suggest text; text fixed → suggest background

The contrast formula is symmetric, so both directions use the same formula. If the fixed colour has luminance F, the
other colour's luminance L must satisfy one of:

- darker side: L ≤ (F + 0.05) / 4.5 − 0.05
- lighter side: L ≥ 4.5 × (F + 0.05) − 0.05

Only two things depend on the direction: which side to suggest first when both work (section 3: dark text on a light
background), and which colour the hue comes from.

### Does the range split in two at mid luminance? Yes

- The darker side exists only when F ≥ 0.175, and the lighter side only when F ≤ 0.18333. So when F is
  **0.175–0.18333**, both sides work.
  - The only greys in that band are `#757575` and `#767676`. The saturated `#0078D4` is in it too.
  - Both sides are very narrow there. For `#767676`, of the 16.77 million colours only 1,457 pass on the dark side
    and 60 on the light side.
- The two bands overlap, so for any fixed colour some other colour passes 4.5:1 (black or white always does).

By level:

| Level | Fixed luminance where both sides work | Fixed luminance where neither side works |
|---|---|---|
| 3:1 | 0.10–0.30 | none |
| 4.5:1 | 0.175–0.18333 | none |
| 7:1 | none | 0.10–0.30. For example `#FF0000` reaches at most 5.25:1, against black |

### What exactly the "recommended range" is in the picker

- The user can make 16,777,216 `#RRGGBB` values. The recommended range is every one of them whose contrast with the
  fixed colour, computed from the 8-bit values as they are, is ≥ 4.5.
- WCAG luminance uses the same coefficients as CIE Y of sRGB, and CIELAB lightness L* depends on Y alone. So the set
  is described by one or two thresholds, "L* ≤ a or L* ≥ b". **The thresholds do not depend on hue or chroma.**
  - In all 8 cases this matched the full set of 16.77 million colours with zero mismatches (`lstar_check.py`). L*
    must be computed from the same Y as WCAG.
  - What hue and chroma change is only which L* range sRGB can show at that hue and chroma.
- The `ColorDialog` used then shows HLS (0–239, 0–240, 0–240). On its Lum axis the thresholds move with H and S.
  - With H and S fixed, luminance never falls as Lum rises, so there are at most two passing ranges.
  - When H or S changes, the 241 Lum steps are computed again. For example at H30, S240 (`#FFDB6E`) Lum 0–58 passes,
    and at S0 (`#767676`) Lum 0–4 and 239–240 pass.
- The Windows common dialog cannot draw these ranges. Showing guidance needs our own picker with an L* axis. The common
  dialog would stay as the "free choice".

## 3. Which passing colour to suggest first

### What research supports

- **Hue similarity.** The more similar the hues, the higher both harmony and preference ratings of the pair. Pairs
  with a large hue difference, such as complementary colours, were not rated harmonious. Preference depended more on
  lightness contrast.
  - Basis: 48 people; a 100 px square on a 300 px square on screen. ([Schloss & Palmer 2011][sp11] [partly read])
- **Small figures go the other way.** In the same paper, preference for "a figure colour on a background" rose with
  the hue difference from the background. ([Schloss & Palmer 2011][sp11] [partly read])
- **Common principles of harmony.** A harmony model built from data from 12 regions found these common principles:
  hue similarity, chroma similarity, lightness difference and high lightness. ([Ou et al. 2018][ou18] [abstract])
  - The two-colour harmony model was built from 1,431 pairs of 54 colours chosen in CIELAB, shown on a grey
    background. ([Ou & Luo 2006][ou06] [abstract])
- **Chroma.** "Pale, low-chroma pairs are more harmonious, while preferred pairs tend to be saturated and dark."
  ([Schloss & Palmer 2011][sp11], seen in a summary, low confidence)
  - One view is that colour preference comes from how much people like the things associated with the colour.
    ([Palmer & Schloss 2010][ps10] [abstract]) "People prefer saturated colours" was only seen as a [secondary]
    citation.
- **Achromatic colours.** Their effect on harmony was not found in the sources read (unverified).
- **Legibility and aesthetics.** In a study of text and background combinations, higher contrast read better, while
  aesthetic ratings followed preferred colours (such as blue) and moved independently of contrast.
  ([Hall & Hanna 2004][hh04] [abstract], 136 people)
- **Polarity.** Dark text on a light background read better at every age. ([Piepenbrock et al. 2013][pi13]
  [abstract])
- **Luminance contrast.** Low-vision readers read well only with luminance contrast, not with colour contrast.
  ([Legge et al. 1990][le90] [abstract])
- Humar et al. 2008 (`10.1016/j.ergon.2008.03.004`) was not used as a basis because its abstract could not be
  obtained.

### How far this applies to small text on a large background

- The stimuli in harmony studies are solid colour fields. Our text is 12 px high with thin strokes, and in the name
  column the ink covers about 8% of the area (measured).
- So two-colour harmony results apply mainly to "row background against list background" and to the overall
  impression. They apply only weakly to the text colour.
- And preference for small figures went the other way (towards hue contrast). For the text colour, luminance contrast
  comes first. ([Legge et al. 1990][le90], [Hall & Hanna 2004][hh04])

### Rules the product would set (research does not set them directly)

Keeping the hue is about respecting the colour the user chose, not about harmony research. The suggestion order:

1. If the other colour the user chose passes 4.5:1, keep it.
2. Keep its hue and chroma and move only its lightness (L*) to the nearest passing value.
3. Lower the chroma step by step at the same hue.
4. Change to an achromatic colour. At 4.5:1 this is always possible.

Within each step, aim for 7:1 first, then 4.5:1. When both sides work, suggest dark text on a light background.
([Piepenbrock et al. 2013][pi13])

## 4. Checked with real colours

Verdicts use unrounded values. "Δh" is the hue-angle difference from the reference colour.

| Case | Fixed colour | Recommended range for the other colour (L*) | Representative | Contrast | Verdict | Why it comes first |
|---|---|---|---|---|---|---|
| Default background (light) | background `#FFDB6E` | ≤ 41.76 (dark side only, 3,963,729 colours) | `#766000` | 4.5332 | AA | Same hue as the background (Δh 0.4°), 85% of the chroma kept. Full chroma is outside sRGB at that lightness |
| Test fill (light) | background `#B6EADA` | ≤ 42.04 | `#1E4F42` | 7.0021 | AAA | Reaches 7:1 with the same hue and chroma |
| Dark background | background `#1F5F4F` | ≥ 80.84 (light side only) | `#95D6C2` | 4.5140 | AA | Same hue and chroma kept (white gives 7.4785) |
| Mid grey | background `#767676` | ≤ 1.24 or ≥ 99.62 (1,457 + 60 colours) | `#040404` | 4.5137 | AA | Both sides work, so the dark-text side (white also passes at 4.5422) |
| Saturated red | background `#FF0000` | ≤ 7.55 | `#24120C` | 4.5010 | AA (boundary) | The red hue is kept (Δh 2.6°) with only 10% of the chroma left. For a margin, black gives 5.2520 |
| Saturated blue | background `#0078D4` | ≤ 1.38 or ≥ 99.74 (1,870 + 27 colours) | `#000511` | 4.5031 | AA (boundary) | Both sides work. White also passes at 4.5285 |
| Text first | text `#FFFFFF`, hue from background `#FFDB6E` | ≤ 49.90 | background `#8C741C` | 4.5356 | AA | The yellow the user chose (Δh 0.2°), 85% of the chroma kept, only the lightness lowered |
| Text first | text `#C62828` | ≥ 91.25 | background `#F5E2DE` | 4.5019 | AA (boundary) | Follows the text hue |
| No-rounding example | `#777777` / `#FFFFFF` | — | — | 4.478089 | **fails** | Rounds to 4.5 but does not pass |

Picking the nearest lightness often puts the representative right at the 4.5:1 boundary (see "Open questions").

## (Not used) Recommendation rule (pseudocode)

The 2026-12-01 decision means this rule is not used. It is kept only as the proposal made during the research.

```
AA = 4.5; AAA = 7.0                      // WCAG 2.2 1.4.3 / 1.4.6, 9 pt normal text
contrast(a, b) = (max(Y(a),Y(b))+0.05) / (min(Y(a),Y(b))+0.05)  // G18, not rounded

guide(fixed, fixedIsBackground, partner):
  r = contrast(fixed, partner)
  level = r>=AAA ? "AAA" : r>=AA ? "meets AA" : "fails"   // shown rounded down (4.499 -> 4.49)
  seed = partner or fixed                         // without a partner yet, take the fixed colour's hue
  (L0, C0, h0) = LCh(seed)                        // L* computed from the WCAG Y
  for k in [1, .85, .7, .55, .4, .25, .1, 0]:      // lower the chroma a little at a time, 0 = achromatic
    for t in [AAA, AA]:
      cands = { LCh->sRGB(L, C0*k, h0) | in gamut, contrast(fixed, .) >= t }
      if cands:
        side = when both sides work: (fixedIsBackground ? dark side : light side)
        pick = in that side, the one with the smallest |L - L0|
        harmony = k==1 ? "hue kept" : k>0 ? "chroma lowered" : "achromatic"
        return (level, pick, harmony, contrast(fixed, pick))
  // the user can still apply any colour regardless of the suggestion (only a warning when it fails)
```

The screen would show two separate marks:
- **Contrast level:** AAA, AA or fails, with the unrounded value. This is the W3C criterion.
- **Harmony suggestion:** hue kept, chroma lowered or achromatic. This is an order the product sets, informed by the
  research.

## Open questions

- ~~Margin at the boundary.~~ No longer needed once recommendations were dropped.
- **Marks other than colour.** If the fill is the only sign of "a file that matches the rule", it runs into WCAG
  1.4.1, because information must not be conveyed by colour alone. ([1.4.1][u141] [full text])
  - The Understanding text for 1.4.11 says a state shown only by a changed background is outside 1.4.11 but does not
    pass 1.4.1. ([1.4.11][u1411] [full text])
  - The default colour `#FFDB6E` has 1.35:1 against the white list background. Whether to add another mark (such as an
    icon) besides the fill is a separate decision.
- **Text colour gap.** Before the text colour went into the real build, the cause of the text colour going missing
  after an open window switched from the dark to the light theme had to be found. Resolved later: Explorer re-creates
  the column cells after a live theme switch and while scrolling, so the DLL reads the actual text colour back after
  painting and sets it again only where it differs.

## Recompute

The scripts in the `color-guidance/` folder reproduce the numbers in this document. They need Python 3 and numpy.

```powershell
python -X utf8 docs\color-guidance\contrast_design.py
```

```powershell
python -X utf8 docs\color-guidance\lstar_check.py
```

- `contrast_design.py`: prints the two-sided ranges per level, and per case the recommended range, the number of
  passing colours, the representative colour, the ColorDialog Lum ranges and the boundary checks.
- `lstar_check.py`: checks over all 16.77 million colours that the passing set equals one or two L* thresholds.

## Sources

- W3C, Technique G18 "Ensuring that a contrast ratio of at least 4.5:1 exists between text and background behind the text": https://www.w3.org/WAI/WCAG22/Techniques/general/G18 [full text]
- W3C, WCAG 2.2 definition of "large scale (text)": https://www.w3.org/TR/WCAG22/#dfn-large-scale [full text]
- W3C, Understanding SC 1.4.3 Contrast (Minimum): https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html [full text]
- W3C, Understanding SC 1.4.6 Contrast (Enhanced): https://www.w3.org/WAI/WCAG22/Understanding/contrast-enhanced.html [full text]
- W3C, Understanding SC 1.4.11 Non-text Contrast: https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html [full text, first part of the page]
- W3C, Understanding SC 1.4.1 Use of Color: https://www.w3.org/WAI/WCAG22/Understanding/use-of-color.html [full text]
- Schloss, K. B., & Palmer, S. E. (2011). Aesthetic response to color combinations: preference, harmony, and similarity. *Attention, Perception, & Psychophysics*, 73(2), 551–571. https://doi.org/10.3758/s13414-010-0027-0 (PMC3037488) [partly read]
- Ou, L.-C., & Luo, M. R. (2006). A colour harmony model for two-colour combinations. *Color Research & Application*, 31(3), 191–204. https://doi.org/10.1002/col.20208 [abstract]
- Ou, L.-C., Yuan, Y., Sato, T., Lee, W.-Y., Szabó, F., Sueeprasan, S., & Huertas, R. (2018). Universal models of colour emotion and colour harmony. *Color Research & Application*, 43(5), 736–748. https://doi.org/10.1002/col.22243 [abstract]
- Hall, R. H., & Hanna, P. (2004). The impact of web page text-background colour combinations on readability, retention, aesthetics and behavioural intention. *Behaviour & Information Technology*, 23(3), 183–195. https://doi.org/10.1080/01449290410001669932 [abstract]
- Palmer, S. E., & Schloss, K. B. (2010). An ecological valence theory of human color preference. *PNAS*, 107(19), 8877–8882. https://doi.org/10.1073/pnas.0906172107 [abstract]
- Piepenbrock, C., Mayr, S., Mund, I., & Buchner, A. (2013). Positive display polarity is advantageous for both younger and older adults. *Ergonomics*, 56(7), 1116–1124. https://doi.org/10.1080/00140139.2013.790485 [abstract]
- Legge, G. E., Parish, D. H., Luebker, A., & Wurm, L. H. (1990). Psychophysics of reading. XI. Comparing color contrast and luminance contrast. *JOSA A*, 7(10), 2002–2010. https://doi.org/10.1364/JOSAA.7.002002 [abstract]
- Humar, I., Gradišar, M., & Turk, T. (2008). The impact of color combinations on the legibility of a Web page text presented on CRT displays. *International Journal of Industrial Ergonomics*, 38(11–12), 885–899. https://doi.org/10.1016/j.ergon.2008.03.004 (unverified, not used as a basis)

[g18]: https://www.w3.org/WAI/WCAG22/Techniques/general/G18
[large]: https://www.w3.org/TR/WCAG22/#dfn-large-scale
[u143]: https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html
[u146]: https://www.w3.org/WAI/WCAG22/Understanding/contrast-enhanced.html
[u1411]: https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html
[u141]: https://www.w3.org/WAI/WCAG22/Understanding/use-of-color.html
[sp11]: https://pmc.ncbi.nlm.nih.gov/articles/PMC3037488/
[ou06]: https://doi.org/10.1002/col.20208
[ou18]: https://doi.org/10.1002/col.22243
[hh04]: https://doi.org/10.1080/01449290410001669932
[ps10]: https://doi.org/10.1073/pnas.0906172107
[pi13]: https://doi.org/10.1080/00140139.2013.790485
[le90]: https://doi.org/10.1364/JOSAA.7.002002
