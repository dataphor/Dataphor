description: A fresh check found that the plain text label and the button captions on the probe form are in fact drawn in full, so the two faults recorded against them are not real; the record has to be corrected and a test added so the question does not come back.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/TextElementSizeTest.cs, tests/UI.Tests/ScheduleElementSizeTest.cs, docs/contributing/node-type-checklist.md, docs/architecture/frontend.md, src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Container.cs
difficulty: easy
repro: none
----
# Neither symptom reproduces: correct the record, and pin the sizes so the claim cannot come back untested

**There is nothing to fix in the client.** The reproduction pass ran the real probe form, in the real client session, and measured every element on it: the `statictext` is given more height than its text needs and the triggers are given more width than their captions need, at both resolutions, before and after a script action lengthens the label's text, and in a window narrower than the form asked for. The work left is to correct two documents that still record the two symptoms as live defects, and to add the one test that would have answered the question in seconds instead of a stage.

## What was measured, and how

2026-12-09, Debug, .NET SDK 10.0.204, Windows 10 Pro for Workstations 10.0.19045, on a 3840x2160 display at 200% scaling. `Form('TestFramework.Controls', 'ProbeControls')` was loaded and shown by a `Frontend.Client.Windows.Session` built on a `DataSession` against a server hosted in the same process, and every node's `MinSize`, `MaxSize` and `NaturalSize` was read beside the `Bounds` of the control that node created. The form was never put on screen: `Control.DrawToBitmap` renders it for looking at. The recipe is at the end of this ticket.

At 96 dots per inch, with the process resolution-unaware - which is how the client ran when the symptoms were recorded on 2026-11-29 - in `Control.DefaultFont`, Segoe UI 9 point, font height 16:

| Element | Asked (natural = minimum = maximum) | Control it was handed | Its text needs |
|---|---|---|---|
| `Status`, a `statictext` with `width="60"` holding "Nothing has run yet." | {124, 26} | `ExtendedLabel` 426 x 22 | 116 x 18 by `Graphics.MeasureString`, 115 x 15 by `TextRenderer` |
| `AssignMenusTrigger`, caption "Assign &Grid Menus" | {127, 30} | `ExtendedButton` 127 x 30 | 117 x 18 by `MeasureString`, 106 x 15 by `TextRenderer`, which is how a button draws |

So the label has four dots of height to spare and the button twenty-one dots of width, against a record of a label **11 dots high for a 13-dot font** and a button **64 dots wide** showing *Assign Gri*. The same at 192 dots per inch with the process system-aware, which is how the client is drawn today: the label is handed 849 x 43 for text 35 dots tall, and the button 253 x 59 for a caption 214 dots wide.

Two further states were measured, because both are reachable on this form and either could have been what was seen:

- **After the form's own script action puts a longer text in the label** ("Grid menus assigned. Right-click a row for one, the column header for the other."), the label re-measures to two lines, the element asks for {415, 42}, and it is handed 426 x 38 for 34 dots of text. Still whole.
- **In a window smaller than the form asked for** (a 300 x 300 client area against a natural 438 x 631), every element keeps the size it asked for and the form's own content panel scrolls. Nothing is squeezed: the first button is still 127 x 30 and the label still 38 high. This is the behaviour `docs/architecture/frontend.md` already describes - a container with less room than its children prefer lays them out at their preference and lets them overflow.

## Why the recorded numbers cannot be what the code produced

The symptoms were recorded while driving the client built at `0361d36b` ("ticket(implement): ui-windows-client-runs"), before any of the resolution work landed later that day. At 96 dots per inch `DisplayScale.Dots` is the identity, and `git diff 0361d36b HEAD` over the layout path - `Element.cs` (margins, overhead, `Layout`), `Container.cs` (`Column`, `Row`, `AllocateProportionally`), `Form.cs`, `Forms/BaseForm*` and `Trigger` in `StaticElement.cs` - is a comment, a description string and a `DisplayScale.Dots` wrapper per constant, with no change in value at that resolution. The one behavioural change to either element at 96 dots per inch is the wrap width `StaticText.SetLabelText` passes to `MeasureString`, which `bug-grid-column-clips-its-last-character` moved from 360 to 374 dots for `width="60"`; the label's one line is 116 dots and wraps at neither. The old client was genuinely resolution-unaware - its project file's own comment records that without the `ApplicationConfiguration.Initialize()` call it reports `DpiUnaware` and `DeviceDpi` 96 - so 96 is the right comparison.

In other words, the code that drew that form on 2026-11-29 gave those two elements the same sizes it gives them today. **What the pass did not do** is rebuild the old client and drive it on screen; the claim above rests on today's live measurement plus the diff being inert at that resolution, which anyone can re-check with the same two commands.

A screenshot of a resolution-unaware window stretched to 200% by Windows is what the pass had to measure from, and what is measurable in one is the ink of the glyphs rather than the bounds of a control; the same pass also took the font to be 8.25-point Microsoft Sans Serif, of height 13, which is where that half of the record comes from and which its grid finding was separately corrected for. That is an explanation and not a measurement, so the documents should not assert it - what they must say is what was measured.

## What this ticket does

**Correct `docs/architecture/frontend.md`.** The layout paragraph (one line, currently the fourth sentence) ends "...and the elements that come out short in height or in caption width are a separate defect in their own measuring (`bug-static-text-and-trigger-captions-are-cut`)". That clause is wrong twice over - there is no such defect, and it names a ticket that will be in `complete/` - and it has to go. Replace it with nothing, or with a clause saying that a static text and a trigger are each given what their own measurement of their own text asks for, re-measured 2026-12-09. Re-run `python tools/docs-size-check/check_size.py` afterwards; the page is under its 1,500-word cap and must stay there.

**Correct the defect row in `docs/contributing/node-type-checklist.md`.** The row beginning "Element natural sizes are computed from an average character width, so text is clipped - vertically as well as horizontally." keeps its first two columns as the record of what was reported, and its resolution column is rewritten to say that the two were re-measured through the running form on 2026-12-09 at both resolutions and do not reproduce, with the four numbers from the table above, and that the horizontal half of the original row - an element narrower than the characters it was asked for - was the character-count arithmetic and is fixed. Do not delete the row: it is the record that the question was asked and answered. The `statictext` and `trigger` rows in the node-type table above it already say "works" and need no change.

**Add one test.** `tests/UI.Tests/TextElementSizeTest.cs`, a sibling of `ScheduleElementSizeTest` and built the same way, stating that a `statictext` and a `trigger` are laid out big enough to draw their own text even when their container is short of room. That is the invariant both symptoms accused, and nothing in the suite holds it: `ScheduleElementSizeTest` pins the opposite case, an element whose minimum is *below* its natural size and which a short container may therefore squeeze.

The mechanics, which are the part worth spelling out:

- Measure the text with a real `ExtendedLabel` and a real `ExtendedButton` of the fixture's own (`Graphics.MeasureString` for the label, as `SetLabelText` does; `TextRenderer.MeasureText` for the button, which is what a Windows Forms button draws with when compatible text rendering is off). Assert against that measurement rather than against a dot count written into the test, so the case holds whatever font and resolution it runs under.
- Stand in for the one thing that needs a host: `StaticText._labelSize` and `Trigger._textPixelSize` are `protected`, so a subclass in the test can set what activation would have measured, and override `InternalLayout` to record the rectangle it is handed - exactly `RecordingSchedule`'s shape, for exactly the same reason, which that fixture's remarks already explain. Nothing else is faked: the sizes under test are the shipped `InternalNaturalSize`, `MinSize` and `MaxSize`, and the allocation is the shipped `Column.InternalLayout`, `Row.InternalLayout` and `ContainerElement.AllocateProportionally`.
- Two cases are enough, and each must put the container under pressure, because an allocation that has room to spare proves nothing: a `Column` holding the static text and a tall sibling, laid out in less height than the two together ask for, hands the static text a rectangle at least as tall as its measured text; and a `Row` of four triggers laid out in less width than the four together ask for hands each of them a rectangle at least as wide as its measured caption. A sibling whose minimum is below its natural size (the recording schedule, or a stub of the fixture's own) is what makes the first case exercise the allocator's shrinking round rather than its first pass.

**Change no client code.** If something looks worth tidying in `Container.cs` while reading it, note it and leave it: the `NOTE:` already in `Column.InternalNaturalSize` records the one known oddity there - a column counts each child's vertical margins twice - as a deliberately accepted tradeoff, and that call has been made.

## Not this ticket

A defect found while measuring, filed separately as `tickets/backlog/bug-text-editor-asks-for-no-width.md`: a `texteditor` asks for no width at all, so it is drawn about four characters wide on the probe form. It is a different element, a different site and a change with a compatibility footprint.

## How to run the measurement again

A throwaway console program is all it takes, and it is worth knowing because it answers any "what is this form actually doing" question offscreen in about a minute:

- A `net10.0-windows` console project outside the repository with `UseWindowsForms`, `UseWPF` and `FrameworkReference Microsoft.AspNetCore.App`, project-referencing `Frontend.Client.Windows`, `Frontend.Client`, `DAE.Client.Controls`, `tests/TestFixtures/Dataphor.TestFixtures.csproj` and `src/engine/Store.SQLite/DAE.SQLite.csproj` (the last two are what the hosted server needs; without the store reference the server will not start).
- `Application.SetHighDpiMode(...)` first, then a `HostedInstance` with the libraries `Frontend`, `SimpleDevice`, `TestFramework` and `TestFramework.Controls`, a `DataSession` on a `ConnectionAlias` to its port, `EnsureLibraryRegistered('Frontend')` **before** `EnsureLibraryRegistered('TestFramework.Controls')` - the other order fails, because `TestFramework`'s own registration script calls `Frontend.ExecuteScript`.
- Then `new Session(dataSession, false)`, `SetApplication("ProbeControls")`, `CreateHost()`, `host.NextRequest = new Request(startDocument)`, `host.LoadNext((IWindowsFormInterface)session.CreateForm())`, `host.Open()`, `form.Show()`, `Application.DoEvents()` - and walk `INode.Children`, printing each `IWindowsElement`'s three sizes beside the `Bounds` of any `Control` the node holds in a field of its own. `Control.DrawToBitmap` on `form.Form` gives a picture without the window ever being raised.

## TODO

- Rewrite the trailing clause of the layout paragraph in `docs/architecture/frontend.md`, and re-run `python tools/docs-size-check/check_size.py`.
- Rewrite the resolution column of the "Element natural sizes are computed from an average character width" defect row in `docs/contributing/node-type-checklist.md`, with the measured numbers.
- Add `tests/UI.Tests/TextElementSizeTest.cs` with the two cases above; no change to `UI.Tests.csproj`, which globs its compilands.
- Build (`dotnet build Dataphor.slnx`) and run the new fixture together with the ones that cover the same code - `ScheduleElementSizeTest`, `CharacterWidthTest`, `WindowsFormConstructionTest` - with a `--filter` naming them; no whole project, and no part command.
