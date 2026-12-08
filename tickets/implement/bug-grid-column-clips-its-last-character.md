description: A data grid column asked to be a given number of characters wide comes out narrower than that many characters of its own text, so four-digit years and ten-character dates lose their last character; widen the measurement so the characters asked for actually fit.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Element.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/Grid.cs, src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Tree.cs, src/windows/Frontend.Client.Windows/Search.cs, src/windows/Frontend.Client.Windows/WindowsInterfaces.cs, tests/UI.Tests/, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md
difficulty: medium
repro: verified
----
# A column asked for N characters is narrower than N characters of its own text

A form document declares a column's width in **characters** — `Movie.Year` carries `Frontend.Width = "4"`, and the `Date` type carries `Frontend.Width = "10"` for every date column that does not override it. The Windows client turns that into dots, and the number it arrives at is smaller than the text actually needs, so the last character is cut off: the Year column shows `199` for `1999`, and the account browse's JoinedOn column shows `11/29/202` for `11/29/2026`. The same values shown in a text box on the edit form of the same row are complete, so neither the data nor the general text drawing is at fault.

Seen on screen first in `35.1-ui-samples-run-applications` (2026-11-29) driving `Sample.Rental`. Reproduced numerically 2026-12-08, offscreen, at both display resolutions — see *What was measured* below.

## The one thing that is wrong

`Element.GetAverageCharPixelWidth` (`src/windows/Frontend.Client.Windows/Element.cs:585`) measures the 62-character string `A..Za..z0..9`, divides the measured width by 62 and truncates to a whole number. Every caller then multiplies that one number by its own character count.

That arithmetic drops width twice over, and the two losses compound:

- **The measured width of a string is not the sum of its characters.** `Graphics.MeasureString` adds a fixed layout padding to whatever it is given — measured at 4 dots for the font the client actually runs with — and that padding is *in* the 62-character measurement. Dividing by 62 spreads it across 62 characters and then multiplying by 4 recovers 4/62 of it, so a short string never gets the padding it will be drawn with. The honest decomposition is `measured(N characters) = N x advance + overhead`, with `advance` and `overhead` both obtainable by measuring two strings of different lengths and taking the slope.
- **The divide truncates.** That throws away up to a further dot per character — 0.87 of a dot per character for this font.

So a column asked for 10 characters gets `10 x 6 = 60` dots where the text it must hold needs `10 x 6.806 + 4 = 72.1`. The shortfall is about two characters' worth, which is exactly what is on the screen.

**The fix belongs at that one function**, because every element that sizes itself from a character count goes through it, or through a copy of it, and all of them are short by the same arithmetic: the grid column (`Grid.cs:150`), every titled data element's natural and maximum width (`BaseElement.cs:696` and `:702`), the tree (`Tree.cs:211`), the search control (`Search.cs:50`), and `StaticText.SetLabelText` (`StaticElement.cs:576`), which spells the same truncating divide out again inline instead of calling the shared one.

## Two claims in the original report that are wrong, and that an implementer would otherwise act on

**The font is not Microsoft Sans Serif 8.25 point.** `Control.DefaultFont` on .NET 10 answers **Segoe UI 9 point**; nothing in this repository sets a font globally. The earlier figure appears to have been read off a Windows Forms designer file. It matters, because on Microsoft Sans Serif 8.25 the four-character Year column *just* fits (28.9 dots needed against 29 available) and on Segoe UI 9 it does not (30.6 against 29) — so **the Year clipping is a regression the port introduced**, by way of the framework's default-font change, not a defect every release has had. The date column was short on both fonts (60.4 against 60 on the old one, 66.9 against 60 on the new), so that half of the report is as old as the code.

**The cell padding is not taken out of the column's width.** The grid widens the cell rectangle by the padding on both sides before taking it off again: `DBGrid.UpdateHeader` builds each header column at `column.Width + (CellPadding.Width << 1)`, the paint loop draws into exactly that, and `InternalPaintCell` deflates it by one padding per side — so the text area is `column.Width` exactly, and `Grid.InternalNaturalSize` adds the matching four dots per column. There is nothing to repair there. **Do not add the padding to the computed width**: it would widen every column by four more dots for no reader's benefit, and the shipped arrangement is already consistent across the three places that have to agree.

## What was measured

Offscreen, 2026-12-08, with a real `DBGrid` and `Element.GetAverageCharPixelWidth`, at `Control.DefaultFont` (Segoe UI 9 point). `shipped` is the text area a column gets today; `needs` is `Graphics.MeasureString` of the value, which is what the cell draws with; `proposed` is `ceil(N x advance + overhead)`.

At 96 dots per inch — `advance` 6.806, `overhead` 4, shipped per-character value **6**:

| Column | Characters | Value | Needs | Shipped | Proposed |
|---|---|---|---|---|---|
| Year | 4 | `1999` | 30.6 | 29 — clipped | 32 — fits |
| JoinedOn | 10 | `11/29/2026` | 66.9 | 60 — clipped | 73 — fits |
| Balance | 12 | `$1,000.00` | 56.0 | 72 | 86 |
| Name | 30 | `Episode II - Attack of the Clones` | 178.4 | 180 | 209 |
| Rating | 7 | `PG-13` | 37.7 | 42 | 52 |
| State | 5 | `WWWWW` | 61.7 | 33 — clipped | 39 — still clipped |

At the display's own resolution (192 dots per inch on the measuring machine, which is what the client runs at since `ui-client-dpi-mode`) — `advance` 13.612, `overhead` 8, shipped per-character value **13**: Year needs 61.3 against 59 shipped and 63 proposed; JoinedOn needs 133.9 against 130 shipped and 145 proposed. **The defect does not go away at higher resolution** — the truncation's share of it shrinks, but the missing fixed overhead does not scale away.

Rendering `1999` into a 29-dot rectangle leaves 18 dots of ink where the unclipped string leaves 25: a whole digit, not a sliver.

**Rounding the divide up is not enough, and that is measured, not assumed.** Ceiling gives 7 dots per character, so the four-character Year column is still `max(28, title 29) = 29` against the 30.6 it needs. The fixed overhead has to be added once per string, not spread over 62 characters.

## What the fix promises, and what it does not

**Promises:** a column declared N characters wide holds N characters of average text, as drawn. The reported cases — four digits in a four-character column, a ten-character date in a ten-character column — fit at both resolutions, and so does every digit string, because digits in both fonts are no wider than the average character.

**Does not promise no clipping.** A value genuinely wider than its declared width still clips: `Frontend.Width = "5"` with the value `WWWWW` needs 61.7 dots where five average characters is 39. No character-count scheme can promise otherwise, and this ticket does not change what happens then — the grid still cuts mid-character rather than eliding. Showing an ellipsis instead is a separate appearance decision for every grid in every application and nobody has asked for it; leave it alone.

**Measuring a representative string per column type** — digits for an Integer, the widest month name for a Date — was the other option on the table and is rejected: it costs a measurement per column, it still cannot help the `WWWWW` case, and it gives two elements on one form two different sizing rules. One answer for every element that counts characters is the point.

**Every form gets wider.** That is the cost, and it is unavoidable for a fix that keeps the promise: at 96 dots per inch a 10-character element grows 13 dots, a 30-character one 29. Forms whose elements are comfortably larger than their content change size without changing what is legible; forms laid out tightly against the old numbers will reflow. This needs a migration-note entry (below) rather than a mitigation.

## The second arm of the original report does not belong here

`35.2-ui-windows-client-runs` added two observations to this ticket on the grounds that they were the same class: a `statictext` laid out 11 dots high for a font of height 13, and the trigger caption *Assign Grid Menus* drawn as *Assign Gri* in a 64-dot button. **Measured, neither is produced by this arithmetic:**

- `StaticText.SetLabelText` for `ProbeControls.dfd`'s `width="60"` label returns `Size.Ceiling` of `{116, 18}` — a height *above* the font's 16, not below it. The average-character multiply there only sets a generous wrap width (360 dots for 60 characters) and cannot shorten the result.
- `Trigger.InternalUpdateText` measures the caption's own text, not an average character: `MeasureString("Assign Grid Menus")` is 107 dots and the button draws it at 106. The natural width is adequate; a 64-dot button is the layout giving the element less than it asked for.

Both are real defects and both are now `fix/bug-static-text-and-trigger-captions-are-cut`, to get the reproduction pass they need. They are *not* this ticket's work, and this ticket must not be held open for them.

## Where the entries go, and a page that is full

- **`docs/migration-notes/forms-and-the-windows-client.md`** owns the layout change — every form document's elements come out wider. **That page is at 3,988 words of its 4,000-word cap** (measured 2026-12-08), so an entry will overflow it. The index's maintenance rule is explicit that the cap is not raised: split a sub-page under `docs/migration-notes/forms-and-the-windows-client/` the way `d4-language.md` is split, add its line to the *The pages* list in `docs/migration-notes.md`, and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`. `tools/docs-migration-notes/split_record.py` exists for this.
- **`docs/migration-notes/extensions-user-interface.md`** (3,838 words — a short entry fits) owns whatever happens to the public members, if any change.

## Public surface

`Element.GetAverageCharPixelWidth` is a public static, `Grid.AverageCharPixelWidth` a public property and `IWindowsSearch.AverageCharPixelWidth` a public interface member, so a custom C# extension can be built against all three. **Add alongside them rather than replacing them**: keep each member, and let `GetAverageCharPixelWidth` answer the rounded-up per-character advance so an extension that calls it gets a number no smaller than before. Adding a member to `IWindowsSearch` breaks an extension that *implements* the interface, so if the shape needs one, say so in the extensions migration note. Nothing here touches a D4 class name, an operator signature, a file format or a contract, so no `blocked/` question arises — but do not quietly drop a public member to tidy the diff.

## The reproduction

At the lowest layer that shows it: `tests/UI.Tests`, with a real `DBGrid` for its font and no server — the shape `CalendarPopupGeometryTest` already uses. **No test in the repository records a Frontend element's natural size today**, so nothing existing has to be re-baselined; checked 2026-12-08.

Assert the invariant, not a pixel count — the measuring machine's font and resolution must not be in the assertion, exactly as `CalendarPopupGeometryTest` explains for the calendar:

- for every character count from 1 to about 60, the width the client computes for N characters is at least what `Graphics.MeasureString` needs to draw N digits. That is the whole class in one case, and it fails today for nearly every N.
- the two reported instances, at the arithmetic `GridColumn.GetPixelWidth` performs: a four-character column holds `1999`, and a ten-character column holds a ten-character date.

## TODO

- Read the measurements above before editing. The two corrections in *Two claims in the original report that are wrong* are the ones that would otherwise cost a cycle.
- In `src/windows/Frontend.Client.Windows/Element.cs`, add a measurement that decomposes the font into a per-character advance and the fixed layout overhead (measure `AverageChars` and `AverageChars + AverageChars`; the slope is the advance, the remainder the overhead), and an answer for "how many dots do N characters need", ceiled. Every caller caches a value at activation time today, so make the cacheable thing the pair rather than forcing a re-measure per call — and leave the `// TODO: Localize this!` above it alone unless it is being acted on.
- Keep `GetAverageCharPixelWidth` public, answering the rounded-up advance, and stop using it internally.
- Route the six call sites through the new answer: `BaseElement.cs:696` and `:702`, `Grid.cs:150`, `Tree.cs:211`, `Search.cs:50`, and `StaticElement.cs:576` — the last replaces its inline copy of the truncating divide. `BaseElement.GetControlMinWidth` returning one character's worth is fine as one character's worth.
- Do not touch `DBGrid`'s cell-padding arithmetic.
- Add the reproduction fixture to `tests/UI.Tests` in the shape above.
- Add the layout entry to the forms migration notes, splitting a sub-page first because the page is full, and the extensions entry if a public member's answer or shape changed. Run both doc checkers.
- Preserve each file's tabs, line endings and byte-order-mark state.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the new fixture and the neighbouring UI geometry fixtures, by name via `--filter`. Name the filters used in the handoff. No whole test project and no part command — the wider run is review's.
- Say in the handoff that `State`/`WWWWW`-style values still clip by design, and that the trigger and static-text observations went to `fix/bug-static-text-and-trigger-captions-are-cut`.
