description: A fresh measurement showed that the plain text label and the button captions on a test form are drawn in full, so the two faults recorded against them were not real; the two documents that recorded them have been corrected and a test now states the rule they accused.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/TextElementSizeTest.cs, docs/architecture/frontend.md, docs/contributing/node-type-checklist.md
repro: none
----
# Neither symptom reproduces: the record is corrected and the sizes are pinned

**No client code changed, in either stage.** The fix stage established by live measurement that the two reported symptoms - a `statictext` drawn 11 dots high for a 13-dot font, and a trigger caption cut to *Assign Gri* - do not happen. The implement stage (`ticket(implement): bug-static-text-and-trigger-captions-are-cut`) corrected the two documents that still recorded them as live defects and added the one test that states the invariant both symptoms accused. The review stage strengthened that test and corrected two cells of the checklist row it had left standing.

The landed diff is three files: two prose edits and one new test fixture. There is no change under `src/`, so no migration note (nothing an application, a deployment script or a C# extension could notice) and no new `docs/architecture/` text beyond the one sentence corrected in place.

## What landed

### `tests/UI.Tests/TextElementSizeTest.cs`

Two cases, both deliberately putting the container under pressure, because an allocation with room to spare proves nothing:

- `AColumnShortOfRoomStillFitsAStaticTextsOwnText` - a `Column` holding a `StaticText` ("Nothing has run yet.") and a squeezable `Filler`, laid out in 40 dots more than the static text alone asks for and far less than the two together ask for, and in exactly the width the static text asked for. Asserts the rectangle the column handed the static text is at least as tall and as wide as the text the static text itself measured. A guard assertion first checks the column really was short of room, so the case cannot pass vacuously.
- `ARowShortOfRoomStillFitsEveryTriggersOwnCaption` - a `Row` of four `Trigger`s with captions of different lengths, laid out in half the width the four together ask for. Asserts each **button's own bounds after layout** are at least as wide and tall as `TextRenderer.MeasureText(..., NoPadding)` of its caption - which is what a Windows Forms button actually draws with, not the `Graphics.MeasureString` the element sizes itself by, so the two sides of the comparison are independent.

Both cases assert against a measurement taken at run time from a real control, never against a dot count written into the test, for the reason `CharacterWidthTest` and `CalendarPopupGeometryTest` give: a pixel figure would be a statement about this machine's font and display.

What is stood in for: each element needs a host for the control it draws on, which activation creates and the fixture creates and owns instead (it owns the disposal because the shipped `DisposeLabel`/`Deactivate` path asks the host session to unregister the control, and so runs only on a node that was activated). The static text's `InternalLayout` is additionally overridden to record the rectangle rather than assign to the label - deliberately, because a label left at the `AutoSize` that activation turns off would size itself to its own text whatever it was assigned, which would make the assertion true by construction. The trigger's `InternalLayout` is the shipped one. Everything else under test is shipped: `StaticText.SetLabelText` does the label's own measuring, and the sizes and the allocation are `Element.MinSize`/`MaxSize`/`NaturalSize`, `Column.InternalLayout`, `Row.InternalLayout` and `ContainerElement.AllocateProportionally`.

The one piece of reflection is the fixture's honest gap: `Trigger` keeps its button in a **private** field `_button`, its only setter registers the control with the host session, and `Trigger.InternalNaturalSize` reads `Button.Image` and `Button.Text` - so the field has to be filled for the shipped natural size to be exercised at all. `DormantTrigger` sets it through `FieldInfo`, with a throwing null check so a rename fails the fixture with a sentence rather than a `NullReferenceException`. Widening that field to `protected` was not done: this ticket changed no client code, and the visibility of a member a C# extension could name is a compatibility surface, so the reflection is the cheaper of the two.

### `docs/architecture/frontend.md`

The layout paragraph's trailing clause used to say the short-height and cut-caption elements were "a separate defect in their own measuring (`bug-static-text-and-trigger-captions-are-cut`)" - wrong twice over, since there is no such defect and the ticket named is this one. It now says that an element measuring its own text is given what that measurement asks for, re-measured 2026-12-09 at 96 and 192 dots per inch, and names the new fixture.

### `docs/contributing/node-type-checklist.md`

The row in "Defects this record owes its existence to" keeps its place - it is the record that the question was asked and answered - and all three cells now say the same thing. The Resolution cell carries the four measured numbers (label asks 124x26, handed 426x22 for text 18 tall; trigger asks 127x30, handed 127x30 for a caption 106 wide), the states that were also checked (192 dots per inch, after the script action lengthens the label to two lines, and a window narrower than the form asked for), the screenshot-ink account offered explicitly as an explanation rather than a measurement, and the surviving half of the row - the horizontal clipping, which *was* the character-count arithmetic and is fixed.

## Review findings

**The implement-stage diff was read before its handoff, and the shipped layout path (`Element.cs`, `Container.cs`, `StaticElement.cs`) read alongside it to check the fixture's claims against the code rather than against the handoff's description of it.**

Found and fixed in this pass, both in the new fixture and in the checklist row - each minor, and none of them a defect in shipped code:

- **The trigger case stood in for layout it did not have to.** `RecordingTrigger` overrode `InternalLayout` and recorded the rectangle the row handed it. But `Trigger.InternalLayout`, unlike `StaticText`'s, is not a bare assignment: it offsets for `VerticalAlignment` and clamps the height back down to the natural height before assigning to the button. So the case asserted the container's allocation and left the one shipped line that can *shrink* a trigger untested - exactly the shape of the symptom reported ("a caption cut"). The recorder is gone: the shipped `InternalLayout` now runs, the button is the fixture's own so assigning its bounds is harmless, and the case reads `buttons[i].Width`/`Height` - what would be drawn. Class renamed `DormantTrigger`, since it no longer records anything.
- **That change opened a vacuity hole, closed in the same edit.** A Windows Forms button is born 75x23, which is wide enough for two of the four captions, so a button the layout never reached would have passed. Each button is set to `Size.Empty` before layout, so any child the allocator skips now fails. (The case's squeeze itself was never vacuous: the row is laid out in half the width it asked for, and the triggers keep their natural size because `Element.InternalMinSize` defaults to the natural size and `AllocateProportionally` clamps up to the minimum - which is the invariant, that the element overflows its container rather than being clipped.)
- **The checklist row's first two cells still asserted a mechanism its own Resolution cell refutes.** That table's columns are Defect, Where and Resolution, and the house style is a symptom in the first cell - every "not a defect" row in it keeps one. This row's first cell was alone in stating a *cause*: "element natural sizes are computed from an average character width, so text is clipped - vertically as well as horizontally", with the Where cell pointing at `StaticElement.cs` as the site. A reader skimming the first two columns learnt a false mechanism and a non-defect site. Both cells now say what was reported and where each half of it was looked for, with the horizontal half's real site named - `Element.cs`'s `CharacterWidths`, which every element sizing itself from a character count goes through, not `StaticElement.cs` and not `Grid.cs`, which is only one of its callers.
- **The fixture's class remarks were corrected to match**, including the reason the static text keeps its recorder while the trigger does not (the `AutoSize` the fixture does not reproduce).

Checked and found sound, so not changed:

- **The fixture's measurement discipline.** Both cases compare run-time measurements of real controls, and the trigger case deliberately crosses measuring APIs (`Graphics.MeasureString` on the element's side, `TextRenderer.MeasureText` with `NoPadding` on the assertion's), so the two sides are independent. The accelerator marker is measured as a glyph, which only tightens the expectation.
- **Resource cleanup.** The label and the four buttons are created and disposed by the fixture, and the comment saying why is accurate: `StaticText.DisposeLabel` and `Trigger.Deactivate` both dispose the control *and* reach `HostNode.Session`, so a dormant node must not be the one to free it. Disposal order is right in both cases (the container inside the control's `using`/`finally`), and the second dispose of an already-disposed `Control` would be harmless anyway.
- **No duplication to retire.** `Filler` is the assembly's only squeezable stub element, and `ScheduleElementSizeTest` - the only neighbour pinning element sizes - lays out a single child and pins the opposite case (a minimum below the natural size), so there is nothing shared to extract between the two.
- **The aliased `using ExtendedButton`.** Its comment claims the two namespaces collide; measured, eight public names do (`Notebook`, `NotebookPage`, `LookupBase` and five `*Column` types), so the alias is justified and the comment true.
- **`Container.cs`'s double-counted vertical margins** already carry an accepted-tradeoff `NOTE:` in `Column.InternalNaturalSize`, so that call is made; the finding is not re-filed. It is also where the static text's four dots of height to spare come from (`StaticText.InternalNaturalSize` adds `GetOverhead()` and `Element.NaturalSize` adds it again), and because both assertions are `>=`, the fixture neither pins nor depends on that double count.
- **Documentation sweep.** Every file the change touches was read, and the ones it should have touched were searched for: nothing else in `docs/` or `tickets/` still records either symptom as live (`grep` for the slug and for "average character"). `docs/architecture/high-resolution*.md` make no claim about these elements. The one remaining reference to this ticket from an open ticket - `tickets/backlog/bug-text-editor-asks-for-no-width.md`, which points at the measurement recipe by section name - is why that section is carried into this file verbatim.

No tickets filed and no tripwires parked, with a reason for each empty category: nothing found was a defect in shipped code, so there is no instance to file and no class to generalise; and nothing found was conditional ("fine now, a problem if X later"), the two fixture findings being wrong now and fixed now rather than someday. The fixture's own conditional concern - that a rename of `Trigger._button` breaks it - is already a tripwire of the right kind at the right site: the reflection throws with a sentence naming the field.

## Known gaps, honestly

- **The old client was never rebuilt and driven.** The claim that the symptoms were never real rests on the fix stage's live measurement plus `git diff 0361d36b HEAD` over the layout path being inert at 96 dots per inch. That is what the documents now assert; the screenshot-ink explanation is labelled as an explanation in the checklist row, not as a finding.
- **The fixture does not go through an activated form.** It exercises the size members and the allocator on dormant nodes, which is the lowest layer that shows the behaviour, but it is not the end-to-end probe-form measurement the fix stage did by hand. Nothing in the suite does that, and standing up a hosted client session inside `UI.Tests` is a larger piece of work than this ticket.

## How to measure the running form again

Kept here because the backlog ticket `bug-text-editor-asks-for-no-width` points at it, and because it answers any "what is this form actually doing" question offscreen in about a minute.

A throwaway console program outside the repository: `net10.0-windows`, with `UseWindowsForms`, `UseWPF` and `FrameworkReference Microsoft.AspNetCore.App`, project-referencing `Frontend.Client.Windows`, `Frontend.Client`, `DAE.Client.Controls`, `tests/TestFixtures/Dataphor.TestFixtures.csproj` and `src/engine/Store.SQLite/DAE.SQLite.csproj` - the last two are what the hosted server needs, and without the store reference the server will not start.

`Application.SetHighDpiMode(...)` first, then a `HostedInstance` with the libraries `Frontend`, `SimpleDevice`, `TestFramework` and `TestFramework.Controls`, a `DataSession` on a `ConnectionAlias` to its port, and `EnsureLibraryRegistered('Frontend')` **before** `EnsureLibraryRegistered('TestFramework.Controls')` - the other order fails, because `TestFramework`'s own registration script calls `Frontend.ExecuteScript`. Then `new Session(dataSession, false)`, `SetApplication("ProbeControls")`, `CreateHost()`, `host.NextRequest = new Request(startDocument)`, `host.LoadNext((IWindowsFormInterface)session.CreateForm())`, `host.Open()`, `form.Show()`, `Application.DoEvents()` - and walk `INode.Children`, printing each `IWindowsElement`'s `MinSize`, `MaxSize` and `NaturalSize` beside the `Bounds` of any `Control` the node holds in a field of its own. `Control.DrawToBitmap` on `form.Form` gives a picture without the window ever being raised.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing), before and after the review's edits.

One ring wider than the implement stage's set, run once: `dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~TextElementSizeTest|FullyQualifiedName~ScheduleElementSizeTest|FullyQualifiedName~CharacterWidthTest|FullyQualifiedName~CalendarPopupGeometryTest|FullyQualifiedName~PlanSurfaceGeometryTest|FullyQualifiedName~DisplayScaleTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest"` - 21 passed, 0 failed, 4 s. That is the new fixture plus every neighbour that would notice a regression in element sizing or recorded geometry: the other size and geometry fixtures, the two construction records, and the two that parse the checklist page and the node-type table. After the review's own edits, the fixtures covering them were rerun - `TextElementSizeTest`, `ScheduleElementSizeTest`, `CharacterWidthTest`, `NodeTypeChecklistTest` - 7 passed, 0 failed. No part commands: the diff is one test file and two documents, so it does not cut across the build, the lexer, the parser or the compiler.

Docs gates, after each document edit: `python tools/docs-size-check/check_size.py` - 49 files, 0 over the limit; `python tools/docs-link-check/check_links.py` - 4,202 links, 0 errors; `python tools/docs-migration-notes/check_notes.py` - 300 entries, 0 errors (no entry owed, nothing under `src/` changed).

No pre-existing failures surfaced.

## Not this ticket

`tickets/backlog/bug-text-editor-asks-for-no-width.md` - a `texteditor` asks for no width at all, found while measuring. Different element, different site, and a change with a compatibility footprint.
