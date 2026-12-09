description: The scheduling calendar used to show up only when it was a form's single element; it now has a default size and stretches, so a form can lay it out beside other things.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Schedule.cs, tests/UI.Tests/ScheduleElementSizeTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/contributing/node-type-checklist.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
# Review: the schedule element has a size of its own

`ScheduleDayGrouped` overrode none of `Element`'s three size members, so a container asked it how big it wanted to be, got zero, and gave it no room. It now answers all three. No form-document attribute was added, as the implement ticket directed.

## What changed

**`src/windows/Frontend.Client.Windows/Schedule.cs`** - four public design-dot constants and a virtual method on `ScheduleDayGrouped` (`DefaultWidth` 400, `DefaultHeight` 400, `MinWidth` 150, `MinHeight` 100, `GetDefaultWidth()`), the three size overrides, and a one-line override of `GetDefaultWidth` on `ScheduleWeekGrouped` returning its own `DefaultWeekWidth` of 650. `InternalNaturalSize` and `InternalMinSize` go through `DisplayScale.Dots`; `InternalMaxSize` returns `System.Windows.Forms.SystemInformation.VirtualScreen.Size`, which is a system metric and deliberately **not** scaled. A new `using DisplayScale = ...` alias at the top, and every `Size` in the new members spelled `System.Drawing.Size` in full, the file's `using System.Windows` otherwise making `Size` the WPF one.

**`tests/UI.Tests/ScheduleElementSizeTest.cs`** - new fixture, two cases, the reproduction.

**`tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd`** - the schedule and a new `statictext` (`bop:name="EchoText"`, `width="60"`) are now inside a `column` named `Root`, which is the arrangement that failed. `ProbeScheduleWeek.dfd` is untouched, so the schedule-as-form-root arrangement stays covered by a probe. **The two echo scripts were reworked** - the optional half of that TODO item: `ReportAccepted` and `ReportVerb` now assign `EchoText.Text` instead of `Form.Text`, and the `beginscript` comment that said a schedule has to be the form's only element now says the answer goes in the element below the schedule. The file keeps its `encoding="utf-16"` declaration, its ASCII bytes, its CRLF endings, its `&#xA;`/`&#x9;` escapes and its missing final newline; it was edited by script, and the bytes before and after were asserted.

**`tests/UI.Tests/FormDocumentRoundTripTest.cs`** - the recorded difference's element path is now `interface/column(Root)/scheduledaygrouped(DaySchedule)`.

**Docs** - the layout paragraph of `docs/architecture/frontend.md` now states the rule that was actually at work (overriding only the natural size is not enough, because the minimum and the maximum inherit it) and uses the two `schedule*` elements as the worked example rather than as the open defect; a migration-notes entry on `docs/migration-notes/forms-and-the-windows-client.md` with its `pages.tsv` line; both `schedule*` rows of `docs/contributing/node-type-checklist.md`.

## What a reviewer should look at first

**The implement ticket's two re-measure-this columns were wrong, and the real numbers are in the test.** `ContainerElement` overrides all four `GetDefaultMargin*` to zero, so a `Column` takes nothing out of the rectangle it is handed - only the child's own four margins of two design dots come off. A column laid out at 877x441 therefore hands the schedule 873x437, not the ticket's 869x433, and one at 877x200 hands it 873x196, not 869x200. The fixture's constant is `ElementMargins = 4` with that reason on it.

**The three numbers each do a different job, and the review question is whether 400/400, 150/100 and 650 are the right ones.** They are a stated default, not a measurement - the hosted control draws as many time blocks as it is given room for, so unconstrained it asks for the whole day and constrained it asks for exactly what it was handed. The widths behind the choice (the day view's ~169-dot time gutter, a group column's 75-dot minimum, the week view's ~613 dots for seven days) are the implement ticket's measurements, quoted in the code comments, not re-measured here.

**`InternalMaxSize` is not the `Screen.FromControl(Control)` idiom `Tree` and `Grid` use**, on purpose: that form throws `NullReferenceException` on a node that has not been activated, and the new fixture reads all three members on a dormant node. The comment at the site says so. Worth checking that `SystemInformation.VirtualScreen.Size` is the right substitute - it is the bounding box of every monitor, so on a single monitor it is slightly larger than the working area, which for a maximum meant to be effectively unbounded is the harmless direction.

## Tests

| Test | What it verifies |
|---|---|
| `ScheduleElementSizeTest.AColumnTallerThanTheElementGivesItTheWholeHeight` | A `Column` laid out at 877x441 over one schedule hands it a height of 437 - the column's height less the element's own margins. Against the shipped code it was handed **0**. |
| `ScheduleElementSizeTest.AColumnShorterThanTheElementShrinksIt` | A `Column` laid out at 877x200 - less than the element's 400-dot preference - hands it 196 rather than 400, so it fits inside the column instead of hanging out of it. That is what the minimum size being a floor *below* the natural size buys; against the shipped code it was handed **0**. |

Both were confirmed to fail without the fix: the three overrides were stripped from `Schedule.cs`, the assembly rebuilt, and both cases reported `But was: 0`; the file was then restored from a byte-for-byte copy and `git diff --stat` re-checked (55 insertions, as before). The fixture uses a `RecordingSchedule` subclass overriding only `InternalLayout` - the one member that needs the `ElementHost` activation creates - so the members under test are the shipped ones.

No other test was added. Nothing was added for the week view's wider default or for the constants themselves: the override is one `return`, and a test of it would be a test of a constant.

## What was run

Built first (`dotnet build Dataphor.slnx`, 0 errors), then, with `--no-build`:

- `dotnet test tests/UI.Tests -- "NUnit.Where=class =~ 'ScheduleElementSizeTest|FormDocumentRoundTripTest|FormDocumentNodeTreeTest|NodeTypeChecklistTest'"` - 115 passed. The last three are the fixtures that read the probe document and the checklist page this ticket changed.
- `dotnet test tests/UI.Tests -- "NUnit.Where=class =~ 'WindowsClientResourceTest|FrontendClientSerializationTest|FrontendClientEditorAttributeTest|NodeTypeRegistrationTest'"` - 14 passed. The fixtures that read what the changed assembly publishes; nothing new is published, the four constants being constants and `GetDefaultWidth` a method.
- `dotnet test tests/DAE.Server.Tests -- "NUnit.Where=class =~ 'FormDocumentCorpusTest|FormCustomizationTest'"` - 109 passed. The engine-side pass over every form document in the repository, which reads the changed `.dfd`.
- `python tools/docs-size-check/check_size.py` - 49 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 297 entries, 0 errors.

No failures of any kind, so nothing was written to `tickets/.pre-existing-error.md`.

## Known gaps, honestly

- **Nothing was observed on screen.** The container arrangement is held by a unit test that lays out a dormant node tree, not by a person looking at the probe form. The checklist row says this in those words.
- **The reworked echo scripts have not been compiled.** Nothing in the suite compiles a form's script actions, so the two `EchoText.Text` assignments are only *statically* sound: `StaticText` is public and `Text` is declared on it, so the field the generated script class declares for the node resolves to a type that has the member. If a person drives the probe and gets `CS0117` or `CS0122` on those two scripts, that is this change. The form's caption no longer reports the echo answers.
- **The 400-dot default height means 8:00 to about 11:20 only at the shipped 10-minute block granularity.** The comment at the site says so; nothing makes that granularity settable today.
- **`docs/architecture/frontend.md` is at 1400 words of its 1500-word cap** after this change (1316 before). The next ticket that adds to that page will likely be told by `check_size.py` to split it. Not parked as a `NOTE:` - the gate already catches it.
- No tripwires were parked in code or docs for this change.
- The `natural+max only` arm of the implement ticket's table - what happens with a natural size and an unbounded maximum but no floor - was not re-measured; the floor is in, and the second test case covers what it is for.

## Reviewer suggestions

- The arithmetic in `Column.InternalLayout` and `AllocateProportionally` is worth reading before second-guessing any of the three numbers; it weights by the natural size, clamps up to the minimum and down to the maximum, and the three therefore are not interchangeable.
- If the review disagrees with *not* publishing a width and a height the way `htmlbox` publishes `pixelwidth`/`pixelheight`, the implement ticket says that is a decision for `blocked/` with proposed attribute wording, not an edit here.
- Regression ring for this stage: the rest of `tests/UI.Tests` (the construction and geometry fixtures in particular) and nothing engine-side beyond the two form-document passes already run - the diff touches one client assembly, one test library document and four documentation files.
