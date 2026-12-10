description: A data entry box asked to be a given number of characters wide is given exactly enough room for that many characters and nothing for the frame drawn around it; measured, the text is still drawn whole except in the very narrowest boxes, and the fix is to make the one place that ignores the frame match the three places that already allow for it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/TextBox.cs, tests/UI.Tests/CharacterWidthTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend.md
repro: verified
----
# The frame is unaccounted for in one of four elements; measured, it costs a character only at the narrowest widths

## What the reproduction found

The reported shape of this defect - a data entry box one character short, the way the grid column was - **does not happen**, at any width from 1 to 60 characters, for any of the four elements that size themselves from a character count, at 96 or at 192 dots per inch. The one real deficit is at the very bottom of the range: a plain `textbox` declared **one** character wide has a text area 1 dot narrower than one digit, and one declared **two** characters wide has exactly 0 dots to spare. Everything from three characters up is drawn whole with room left over.

Measured 2026-12-09 through two passes, both offscreen and both described under "How this was measured" below.

**A real derived edit form, hosted in process at 96 dots per inch**, over a table whose columns carry `Frontend.Width` tags of 4, 10 and 30 plus an untagged string, a `DateTime`, a `Date` and an `Integer`. Every value was drawn whole; the picture of the form shows `1234567890`, `11/29/2026` and thirty `8`s complete, with no ellipsis and no scrolled-off digit. The numbers behind the picture, in dots:

| element | declares | `DotsFor` | outer width | text area drawn in | ten digits need (as drawn) | result |
|---|---|---|---|---|---|---|
| `textbox` | 4 characters | 32 | 37 | 31 | 24 (four digits) | 7 dots to spare |
| `textbox` | 10 characters | 73 | 76 | 70 | 60 | 10 dots to spare |
| `textbox` | 30 characters | 209 | 209 | 203 | 180 (thirty digits) | 23 dots to spare |
| `numerictextbox` | 10 characters | 73 | 94 | 70 | 60 | 10 dots to spare |
| `datetimebox` | 10 characters | 73 | 94 | 67 | 58 (`11/29/2026`) | 9 dots to spare |

**The worst case the form does not reach**, swept separately: each control pinned to exactly the dots its element computes, with no room to grow into - which is what an element gets when it is the widest thing in its container. Over every count from 1 to 60 characters, at 96 and at 192 dots per inch:

| control | tightest fit at 96 dots per inch | tightest fit at 192 dots per inch |
|---|---|---|
| plain text box (`DBTextBox`) | **1 dot short, at 1 character**; 0 to spare at 2; 1 to spare at 3 | 3 dots to spare, at 1 character |
| numeric box (`NumericScrollBox`) | 6 dots to spare | 13 dots to spare |
| date box (`DateLookup`) | 6 dots to spare | 13 dots to spare |

## Why the original table said otherwise

The table in the fix-stage ticket compared two things that are not comparable. The area was the control's client width, which is a real measurement of the area the native edit control draws in; the need was `Graphics.MeasureString`, which is the **GDI+** text engine. The native edit control draws with **GDI**, which lays the same digits out noticeably tighter: in the client's own font at 96 dots per inch, ten digits are 70.6 dots to GDI+ and 60 to GDI, four digits 30.6 against 24, thirty digits 203.9 against 180.

That matters because the whole character-count arithmetic is calibrated with GDI+ - `CharacterWidths.Measure` reads the advance and the overhead off `Graphics.MeasureString`. So an element asking for N characters asks for a GDI+ sized box and gets a GDI drawn text, and the difference between the two engines is slack that happens to cover the 4 dots of frame several times over. The frame *is* unaccounted for, exactly as the ticket said; it is just smaller than a measuring discrepancy nobody put there on purpose.

Two consequences worth stating plainly, because they are what makes this still worth fixing rather than closing:

- The promise "this box holds ten characters" is currently kept by a coincidence of two text engines rather than by the arithmetic. A font whose GDI and GDI+ layouts agree more closely - or a theme with a thicker frame - takes the slack away and the clipping arrives, with nothing in the code or the tests to notice.
- The code already believes the frame must be added. `NumericTextBox` and `DateTimeBox` both add `Control.Width - Control.DisplayRectangle.Width` to all three of their width answers, and `SearchColumn.PixelWidth` adds `DisplayScale.Dots(BorderWidth)` for "the border and button the search box puts around its text". Three of five places that turn a character count into a control width allow for the frame; two do not. The fix is to make the exception match the rule, not to invent a rule.

## The change

One site: `AlignedElement` in `src/windows/Frontend.Client.Windows/BaseElement.cs`, which is where a declared count of characters becomes a control's **outer** width (`TitledElement.InternalLayout` ends in `LayoutControl(bounds)`, which assigns `Control.Bounds`).

Give `AlignedElement` a virtual `GetControlChromeWidth()` answering `Control.Width - Control.DisplayRectangle.Width` - what the control spends on itself between its outer width and the area its content gets - and add it to all three width answers:

- `GetControlNaturalWidth()` becomes the text width plus the chrome.
- `GetControlMaxWidth()` adds the chrome in its `maxwidth > 0` branch only; the other branch answers the screen's working area, where the chrome is noise. (This is a hair's difference from what the two composite elements do today, which add it to both branches.)
- `GetControlMinWidth()` - inherited from `TitledElement`, one average character's advance - gets a `AlignedElement` override adding the chrome. Leave `TitledElement`'s own answer alone: `Image` inherits it too and is not a character-count element.

Then delete the three overrides each in `NumericTextBox` and `DateTimeBox` (`src/windows/Frontend.Client.Windows/TextBox.cs`), which become exactly what the base now does.

**The trap, and the reason this is not a pure deletion.** `NumericTextBox.LayoutControl` and `DateTimeBox.LayoutControl` both call `base.GetControlNaturalWidth()` to mean *the text width without the chrome* - they are sizing the inner text box, having already subtracted the chrome from the bounds. Once the base answer includes the chrome, those two calls double-count it. So `AlignedElement` needs the raw text width available as its own member (`CharacterWidths.DotsFor(_width)`, named for what it is) and those two call sites must use it. `TextBox.LayoutControl` is the opposite case and needs no edit: its range is on the outer control, so the chrome-inclusive answer is the right one there, and the single-line box's lower bound grows by the chrome, which is intended.

What this costs, measured at 96 and at 192 dots per inch: a `textbox` grows by 4 dots, a `text` element by 0 (its control is a `DBText`, which is a label and has no frame - measured 0), and `numerictextbox` and `datetimebox` do not move at all, since they already did this. One migration-note entry, smaller than and of the same kind as the one `bug-grid-column-clips-its-last-character` already added.

Three facts the reproduction settled so the implementation does not have to re-establish them:

- **There is no handle-creation trap.** `Control.Width - Control.DisplayRectangle.Width` reads 4 on a `DBTextBox` that has never been parented and has no window handle, so a width member that runs before the control is realised still sees the frame. Measured for all four controls: `DBTextBox` 4, `DBText` 0, `NumericScrollBox` 18, `DateLookup` 21.
- **The composite elements' chrome is the button, not the inner box's own frame.** `NumericScrollBox` and `LookupBox` are plain borderless containers that override `DisplayRectangle` to subtract their button; the text box inside keeps its own 4-dot frame *within* that rectangle. So even with this change a numeric or date box's text area sits 3 to 6 dots below `DotsFor(N)`. Leave it: measured, the digits fit by 6 dots at 96 and 13 at 192, and widening those two elements as well is a second layout change for no measured gain. Park it as a `NOTE:` tripwire at `GetControlChromeWidth` saying so, with the revisit condition - a font or theme where the drawn text is no longer comfortably narrower than the computed width.
- **`Image` is not an instance of this class and should not be swept in.** It declares `imagewidth` in dots, not in characters, and its control is a `BorderedControl`, so the frame comes out of the declared number there too - but a pixel count naming the box rather than the picture is a defensible reading, and no measurement here says a picture is clipped. Not a finding; recorded here so it is not re-discovered as one.

## The test, which is the point of the ticket

Nothing in the suite says a control is wide enough to *draw* the characters it was sized for. `CharacterWidthTest` pins the arithmetic - that `DotsFor(n)` is at least what `Graphics.MeasureString` wants for n digits - and stops there, one step short of the control. That step is where this defect lives, and it is also where the next one will.

Add the case that closes it, as a new fixture in `tests/UI.Tests` (or as cases on `CharacterWidthTest`, whose remarks already carry the measurement discipline): for each element that sizes itself from a character count, pin its control to exactly the width the shipped code computes - no room to grow, the worst case above - and assert that the area the control actually draws text in holds that many digits, for every count a form document plausibly declares.

Shape, so that the case is a statement about the code and not about this machine's font or display, which is the rule `CharacterWidthTest` and `CalendarPopupGeometryTest` state at length:

- Drive the shipped width members, not a copy of their arithmetic. The elements can be exercised dormant - a subclass in the test assembly can call its own inherited `GetControlNaturalWidth()`, and the two private fields activation would fill (`ControlElement._control`, `TitledElement._characterWidths`) can be set by reflection, which is the shape `TextElementSizeTest.DormantTrigger` and `ScheduleElementSizeTest.RecordingSchedule` already use. A reflection step that throws with a sentence naming the field, rather than a `NullReferenceException`, is what makes a later rename legible.
- Measure the available area as what the control draws in, not as its client rectangle: for the three text-bearing controls that is the edit control's formatting rectangle (`EM_GETRECT`), which is 2 dots narrower than the client area; for `DBText`, a label, the client width is right.
- Measure the need with the engine that draws: `TextRenderer.MeasureText(..., TextFormatFlags.NoPadding)` for the native edit controls, `Graphics.MeasureString` for the label. Crossing the two engines deliberately is what makes the two sides of the comparison independent - and it is the step whose absence produced the original ticket's table.
- Digits, for the reason `CharacterWidthTest` gives: a count of characters is a count of *average* characters, and digits are no wider than average in the fonts a Windows control is given, so a column of them is exactly the promise a form author makes. A sweep over the sample's own letters was also run and is not a fair test of that promise - a 26-character prefix of the sample is the whole uppercase alphabet, which is well above average - so do not add one.

That case fails on today's code at one character on a plain text box, and passes everywhere else. That failure is the reproduction, and it is the whole of the user-visible gain; the rest of the value is that the promise is kept by construction afterwards.

## Documentation owed

- `docs/migration-notes/forms-and-the-windows-client.md` - an application-visible entry: a `textbox` on a form grows by the width of its frame, 4 dots at 100 % display scaling, so a form carrying several of them is a few dots wider again. The `Look for` cell is the same literals the grid entry uses (`width`, `maxwidth`, `Frontend.Width`). Say explicitly that this is the second, smaller step of the same kind as that entry, and that `numerictextbox` and `datetimebox` do not move.
- `docs/migration-notes/extensions-user-interface.md` - a C# extension can notice two things: `AlignedElement` gains a protected `GetControlChromeWidth()` that its three width members now include, and `NumericTextBox`/`DateTimeBox` lose their own overrides, so a subclass of either that called `base.GetControlNaturalWidth()` now gets a chrome-inclusive answer where it used to get the text width.
- `docs/architecture/frontend.md` - one sentence in the layout paragraph, which currently stops at "an element that sizes itself from a count of characters has room for that many average characters and no more". It should go on to say who owns the difference between a control's outer bounds and the area it draws text in, and that the two measuring engines involved are not the same one. Keep it to a sentence or two; that page is under a 1,500-word cap (`python tools/docs-size-check/check_size.py`).

Leave `tickets/complete/bug-grid-column-clips-its-last-character.md` alone. Its "Not this ticket" paragraph carries the original, wrong, cross-engine numbers, but an archived ticket is a record of what was believed when it was written, and correcting it in place would make the record less honest rather than more. The corrected account belongs in this ticket's own handoff and in the architecture sentence above.

## Use cases

- A `textbox` with `width="10"` over a ten-character value shows all ten characters, because the arithmetic allows for the frame and not because two text engines happen to disagree in its favour.
- A `textbox` with `width="1"` or `width="2"` - a one-letter code column, a two-letter state - shows its character whole at 100 % display scaling.
- A custom element that sizes itself from a character count has one documented member to call for what its control spends on itself, instead of each element re-deriving it or forgetting to.

## How this was measured

Two throwaway programs in one `net10.0-windows` console project outside the repository, following the recipe the completed `bug-static-text-and-trigger-captions-are-cut` ticket records under "How to measure the running form again" (`UseWindowsForms`, `UseWPF`, `FrameworkReference Microsoft.AspNetCore.App`, project references to `Frontend.Client.Windows`, `Frontend.Client`, `DAE.Client.Controls`, `tests/TestFixtures` and `src/engine/Store.SQLite`). `Application.SetHighDpiMode(HighDpiMode.SystemAware)` as the first statement gives the 192-dot-per-inch answers out of the same build.

- *The form pass*: a `HostedInstance` carrying `Frontend` and `SimpleDevice`, a session that creates the tagged table and adds an application whose start document is its derived `Edit` form, then `Session.SetApplication`, `CreateHost`, `LoadNext`, `Open`, `Show`, and a walk of `INode.Children` printing each element's three sizes beside its control's bounds, client size, display rectangle and formatting rectangle. `Control.DrawToBitmap` gives the picture without the window being raised.
- *The sweep pass*: each of `DBTextBox`, `NumericScrollBox` and `DateLookup` built directly, its width pinned to what the element would compute, its width range set the way the element's `LayoutControl` sets it, and the formatting rectangle read against `TextRenderer.MeasureText` for every count from 1 to 60. The data-aware text box refuses a `Text` assignment outside edit mode, so the text is set through the protected `InternalSetText` the data link itself uses.

## TODO

- Add `GetControlChromeWidth()` to `AlignedElement` and include it in `GetControlNaturalWidth`, `GetControlMinWidth` and the `maxwidth > 0` branch of `GetControlMaxWidth`; expose the raw text width as its own member alongside.
- Switch `NumericTextBox.LayoutControl` and `DateTimeBox.LayoutControl` from `base.GetControlNaturalWidth()` to the raw text width, then delete the six now-redundant width overrides in those two classes.
- Park the tripwire `NOTE:` at `GetControlChromeWidth` about the inner text box's own frame inside a composite control, with its revisit condition.
- Add the fixture that pins each character-count element's drawn text area against a GDI measurement of that many digits, over counts 1 to 60, with the dormant-node and reflection shape described above.
- Add the two migration-note entries and the architecture sentence; run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py`.
- Build `dotnet build Dataphor.slnx`, then run the targeted set only: the new fixture plus `CharacterWidthTest`, `TextElementSizeTest`, `ScheduleElementSizeTest`, `WindowsFormConstructionTest` and `ControlConstructionTest`, by `--filter`. Name the filter in the handoff.
