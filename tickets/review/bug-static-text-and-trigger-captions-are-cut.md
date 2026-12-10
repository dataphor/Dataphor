description: A fresh measurement showed that the plain text label and the button captions on a test form are drawn in full, so the two faults recorded against them were not real; the two documents that recorded them have been corrected and a test now states the rule they accused.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/TextElementSizeTest.cs, docs/architecture/frontend.md, docs/contributing/node-type-checklist.md
difficulty: easy
repro: none
----
# Neither symptom reproduces: the record is corrected and the sizes are pinned

**No client code changed.** The fix stage had already established by live measurement that the two reported symptoms - a `statictext` drawn 11 dots high for a 13-dot font, and a trigger caption cut to *Assign Gri* - do not happen. This stage did the three things that follow from that: corrected the two documents that still recorded them as live defects, and added the one test that states the invariant both symptoms accused.

The diff is three files: two prose edits and one new test fixture. There is no change under `src/`, so no migration note (nothing an application, a deployment script or a C# extension could notice) and no `docs/architecture/` page beyond the one sentence corrected in place.

## What to review

### `tests/UI.Tests/TextElementSizeTest.cs` - the only code

Two cases, both deliberately putting the container under pressure, because an allocation with room to spare proves nothing:

- `AColumnShortOfRoomStillFitsAStaticTextsOwnText` - a `Column` holding a `StaticText` ("Nothing has run yet.") and a squeezable `Filler`, laid out in 40 dots more than the static text alone asks for and far less than the two together ask for, and in exactly the width the static text asked for. Asserts the rectangle the column handed the static text is at least as tall and as wide as the text the static text itself measured. A guard assertion first checks the column really was short of room, so the case cannot pass vacuously.
- `ARowShortOfRoomStillFitsEveryTriggersOwnCaption` - a `Row` of four `Trigger`s with captions of different lengths, laid out in half the width the four together ask for. Asserts each trigger's rectangle is at least as wide and tall as `TextRenderer.MeasureText(..., NoPadding)` of its caption - which is what a Windows Forms button actually draws with, not the `Graphics.MeasureString` the element sizes itself by, so the two sides of the comparison are independent.

Both cases assert against a measurement taken at run time from a real control, never against a dot count written into the test, for the reason `CharacterWidthTest` and `CalendarPopupGeometryTest` give: a pixel figure would be a statement about this machine's font and display.

**The two things worth a reviewer's attention.** First, what is stood in for. Each element needs a host for exactly two things and the fixture replaces exactly those two: the control it draws on (activation creates it; the fixture creates one and hands it over, and owns its disposal, because the shipped `DisposeLabel`/`Deactivate` path asks the host session to unregister the control) and `InternalLayout`, overridden to record the rectangle instead of assigning to that control. This is `ScheduleElementSizeTest.RecordingSchedule`'s shape, for the same reason. Everything under test is shipped: `StaticText.SetLabelText` does the label's own measuring, and the sizes and the allocation are `Element.MinSize`/`MaxSize`/`NaturalSize`, `Column.InternalLayout`, `Row.InternalLayout` and `ContainerElement.AllocateProportionally`.

Second, the one piece of reflection, which is the honest gap in the fixture: `Trigger` keeps its button in a **private** field `_button`, its only setter registers the control with the host session, and `Trigger.InternalNaturalSize` reads `Button.Image` and `Button.Text` - so the field has to be filled for the shipped natural size to be exercised at all. `RecordingTrigger` sets it through `FieldInfo`, with a throwing null check so a rename fails the fixture with a sentence rather than a `NullReferenceException`. The ticket said to change no client code, so widening that field to `protected` was not done; if a reviewer would rather have the visibility change than the reflection, that is a judgement call this stage deliberately did not make on its own.

### `docs/architecture/frontend.md`

The layout paragraph's trailing clause used to say the short-height and cut-caption elements were "a separate defect in their own measuring (`bug-static-text-and-trigger-captions-are-cut`)" - wrong twice over, since there is no such defect and the ticket named is this one. It now says that an element measuring its own text is given what that measurement asks for, re-measured 2026-12-09 at 96 and 192 dots per inch, and names the new fixture. `python tools/docs-size-check/check_size.py`: 49 files, 0 over the limit.

### `docs/contributing/node-type-checklist.md`

The defect row beginning "Element natural sizes are computed from an average character width..." keeps its first two cells - the record of what was reported and where - and its resolution cell is rewritten: neither symptom reproduces, with the four measured numbers (label asks 124x26, handed 426x22 for text 18 tall; trigger asks 127x30, handed 127x30 for a caption 106 wide), the states that were also checked (192 dots per inch, after the script action lengthens the label to two lines, and a window narrower than the form asked for), the explanation offered as an explanation rather than a measurement (the original numbers were most likely read off glyph ink in a screenshot of a resolution-unaware window Windows had stretched), and the surviving half of the row - the horizontal clipping, which *was* the character-count arithmetic and is fixed. The row is not deleted on purpose: it is the record that the question was asked and answered. `NodeTypeChecklistTest` only parses rows whose first cell is a backquoted identifier, so this row is outside its reach; it was run anyway and passes.

## Known gaps, honestly

- **The old client was never rebuilt and driven.** The claim that the symptoms were never real rests on today's live measurement plus `git diff 0361d36b HEAD` over the layout path being inert at 96 dots per inch. That is what the documents now assert; the screenshot-ink explanation is labelled as an explanation in the checklist row, not as a finding.
- **The new fixture does not go through an activated form.** It exercises the size members and the allocator on dormant nodes, which is the lowest layer that shows the behaviour, but it is not the end-to-end probe-form measurement the fix stage did by hand. Nothing in the suite does that, and standing up a hosted client session inside `UI.Tests` is a larger piece of work than this ticket.
- **Nothing was changed in `Container.cs`.** The one known oddity there - a column counting each child's vertical margins twice - already carries an accepted-tradeoff `NOTE:` in `Column.InternalNaturalSize`, so that call has been made. It is also why the static text has four dots of height to spare: `StaticText.InternalNaturalSize` adds `GetOverhead()` and `Element.NaturalSize` adds it again. The fixture passes because of that slack as well as without it - the assertion is `>=`, so it does not pin the double-count either way.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing).

Targeted run, per this project's implement-stage rule: `dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~TextElementSizeTest|FullyQualifiedName~ScheduleElementSizeTest|FullyQualifiedName~CharacterWidthTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~NodeTypeChecklistTest"` - 9 passed, 0 failed, 2 s. That is the new fixture plus the existing tests over the same element-sizing code and the checklist page.

No pre-existing failures surfaced.

## How to measure the running form again

Kept here because the backlog ticket `bug-text-editor-asks-for-no-width` points at it, and because it answers any "what is this form actually doing" question offscreen in about a minute.

A throwaway console program outside the repository: `net10.0-windows`, with `UseWindowsForms`, `UseWPF` and `FrameworkReference Microsoft.AspNetCore.App`, project-referencing `Frontend.Client.Windows`, `Frontend.Client`, `DAE.Client.Controls`, `tests/TestFixtures/Dataphor.TestFixtures.csproj` and `src/engine/Store.SQLite/DAE.SQLite.csproj` - the last two are what the hosted server needs, and without the store reference the server will not start.

`Application.SetHighDpiMode(...)` first, then a `HostedInstance` with the libraries `Frontend`, `SimpleDevice`, `TestFramework` and `TestFramework.Controls`, a `DataSession` on a `ConnectionAlias` to its port, and `EnsureLibraryRegistered('Frontend')` **before** `EnsureLibraryRegistered('TestFramework.Controls')` - the other order fails, because `TestFramework`'s own registration script calls `Frontend.ExecuteScript`. Then `new Session(dataSession, false)`, `SetApplication("ProbeControls")`, `CreateHost()`, `host.NextRequest = new Request(startDocument)`, `host.LoadNext((IWindowsFormInterface)session.CreateForm())`, `host.Open()`, `form.Show()`, `Application.DoEvents()` - and walk `INode.Children`, printing each `IWindowsElement`'s `MinSize`, `MaxSize` and `NaturalSize` beside the `Bounds` of any `Control` the node holds in a field of its own. `Control.DrawToBitmap` on `form.Form` gives a picture without the window ever being raised.

## Not this ticket

`tickets/backlog/bug-text-editor-asks-for-no-width.md` - a `texteditor` asks for no width at all, found while measuring. Different element, different site, and a change with a compatibility footprint.
