description: The little calendar that drops down from a date box was cut off, and jumped to the top of the screen when the date box was near the bottom; both are fixed, and this is the review pass over that fix.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/DBDateLookup.cs, tests/UI.Tests/CalendarPopupGeometryTest.cs, tests/UI.Tests/ScalingBaselineTest.cs, tests/UI.Tests/ControlConstruction.cs, docs/architecture/high-resolution.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migrating-to-4.0.md, docs/modernization-plan.md, docs/contributing/running-the-samples.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
# Review: the date lookup's calendar popup is sized from a settled calendar and placed beside the box it belongs to

A date lookup is a date box with a calendar button beside it; clicking the button drops down `CalendarPopup`, a small borderless form in `src/windows/DAE.Client.Controls/DBDateLookup.cs` holding a single `MonthCalendar`. Two defects in the same twenty lines are fixed.

**Arm one - the popup was sized from a calendar that had not settled.** A `MonthCalendar` with no window of its own reports a placeholder size, and only asks Windows how wide a month really is once it has a window, at which point it resizes itself. The constructor read that placeholder, added 20 and 2 dots of slop, and never looked again, so the window was too small: in the client, with visual styles, the Saturday column, the next-month arrow and the Today line were outside it. The constructor now forces the form's handle and then the calendar's, and assigns `ClientSize = _calendar.Size`. The form's handle has to come first, so that the client size accounts for the one-pixel border `CreateParams` adds on each side. The 96-by-96 `AutoScaleMode.Dpi` baseline went with it, because the size now read is a physical one and scaling it a second time doubled the window.

**Arm two - a lookup with no room below it dropped its calendar at the top of the screen.** `OnLayout` computed the flipped-up position from `Top`, the popup form's own top edge, which has never been set when the one layout that positions the window runs. It now computes from `location.Y`, which is the bottom edge of the control the popup drops from, so the popup's bottom edge lands on that control's top edge. The existing clamp to the top of the working area stays as the fallback for a screen with no room either way.

## What to exercise, and what the numbers were

Both defects reproduce and both fixes were measured in the test process, which is pinned at 96 dots per inch with no visual styles (`WindowsFormsSetUp`). Against the shipped code the calendar came back 192 by 175 inside a client area of 196 by 155, and the popup landed at y=0 against a lookup whose top was at y=1017 on a 1920-by-1040 working area - about a thousand pixels from the box it belongs to. With the fix the client area is exactly the calendar's 192 by 175, and the popup's bottom edge is on the lookup's top edge.

The probe that settled the premise, run in the same process configuration and then deleted, confirmed the whole chain the fix rests on: a `MonthCalendar` reports 178 by 155 with no window, `PreferredSize` and `GetPreferredSize` report the same, it stays there after its parent form's handle has been forced and `CreateControl()` called, and it goes to 192 by 175 the moment its own handle is forced.

**Where a reviewer should push.** The one combination these cases cover is 96 dots per inch without visual styles. The real client has visual styles on and may be at any scaling, and the originating investigation measured four combinations whose sizes all differ - which is why nothing here asserts a pixel size, and why both cases assert containment and adjacency instead. Nothing automated covers the other three combinations and nothing in this assembly can: it fixes the process at 96 deliberately, so that a recorded geometry is a statement about the code rather than about the machine. The by-hand pass over the client on a scaled screen has still not happened for anything in this area; `docs/contributing/running-the-samples.md` carries the procedure, and its known-issues line was updated in this change so that a tester now treats a cut-off popup, or one that opens away from its box, as a new finding rather than a known one.

Worth reading alongside that: the popup is constructed fresh on every open, so the `_initialLayout` guard does not strand it at a stale position. `Form.Close()` disposes a form shown non-modally, `DateLookup` nulls its cached reference from the `Disposed` handler, and the next open constructs a new popup. The constructor now creates two window handles, so constructing a `CalendarPopup` needs a desktop where it previously did not; only the Windows client and the development environment construct one, and `DateLookup.Dispose` disposes it, so there is no path that constructs one and leaks it.

## Tests

- `tests/UI.Tests/CalendarPopupGeometryTest.TheCalendarFitsInsideThePopupThatHoldsIt` - the whole calendar is inside the popup's client rectangle. Verified failing on the shipped code (the 192-by-175 calendar in a 196-by-155 client area above) and passing on the fix.
- `tests/UI.Tests/CalendarPopupGeometryTest.APopupOverALookupAtTheBottomOfTheScreenOpensAgainstIt` - a lookup filling a borderless form flush with the bottom of the working area gets its popup inside the working area and touching the lookup. Verified failing on the shipped code (popup at y=0, lookup top at y=1017) and passing on the fix. It calls `Assert.Ignore` rather than failing when the host form did not land where it was put, or when the screen has no room above the lookup, so that it is not a statement about the machine - which also means it covers nothing on such a machine. It ran rather than ignored here.
- `tests/UI.Tests/ScalingBaselineTest` - one line removed from the recorded list of sources carrying a 96-by-96 baseline. That list is matched both ways, so this is the deliberate half of a diff whose other half is the removed assignment in `DBDateLookup.cs`.

No test covers the removal of the baseline at run time, and none can: nothing observable in a 96-pinned process separates a working baseline from an inert one, which is the reason `ScalingBaselineTest` is a source-text pass in the first place.

## What else changed, and why

`tests/UI.Tests/ControlConstruction.cs` - the paragraph describing the construction pass's handle dance claimed that forcing the handle is what makes `Control.CreateControl()` do its work. It is not. Reading the handle does all of it, and `CreateControl()` does nothing under a host form that is never shown, because it needs the control's visible chain, which reading a handle does not provide. Measured with the fixture's exact sequence: `DateLookup` comes back with a window of its own and its `SpeedButton` and `DBDateTextBox` with none. The paragraph is corrected, and a `NOTE:` says what the pass therefore cannot see - a child whose size is decided by its own native window, which is the second reason this defect was invisible. Making the pass see that class is `debt-geometry-pass-reads-children-before-they-have-windows` in `backlog/`, which already carries the same measurement.

`docs/architecture/high-resolution.md` - the calendar popup is out of the list of dialogs carrying a baseline, with one sentence stating the rule that makes it the exception: a window sized from a native control that has already sized itself for the display must not then be scaled again.

`docs/migration-notes/forms-and-the-windows-client.md` - one entry, with its `tools/docs-migration-notes/pages.tsv` line. Its `Look for` cell takes the `nothing literal` form, because the affected set includes every derived form over a date or date-time column and a derived form contains no element name at all; the cell names `datetimebox` inside the how-to-tell text, for the application that writes its form documents by hand. This is a judgement a reviewer may want to re-make: there *is* a literal, and it is right for explicit documents and misses every derived one.

**Two edits outside the ticket's list, both small and both worth a reviewer's eye.** First, `docs/migrating-to-4.0.md` names the pages carrying `nothing literal` entries, and that list had to gain `forms-and-the-windows-client.md`; it was **already** one page short before this change, `extensions-engine/value-ownership.md` being missing, so both were added and the sentence's count re-measured to seventeen entries on nine pages. Second, `docs/modernization-plan.md` recorded the calendar popup among three dialogs whose geometry came out slightly short of twice at 192 dots per inch, and attributed all three to a fixed dot constant that `feat-windows-client-dpi-awareness` would fix; for this popup that attribution was wrong - the cause was the stale size read, which is this ticket - so the row now says so. Neither edit changes behaviour; both are records that would otherwise send the next reader somewhere wrong.

## What was run

`dotnet build Dataphor.slnx` clean, 0 errors and 0 new warnings, then one targeted run:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~CalendarPopupGeometryTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~ControlConstructionTest"
```

Five cases, all passing, about 0.6 s of test time: the new fixture and the two existing fixtures over the files this change touches. Also `python tools/docs-migration-notes/check_notes.py` (260 entries, 0 errors), `python tools/docs-size-check/check_size.py` (44 files, 0 over the limit) and `python tools/docs-link-check/check_links.py docs` (4,165 links, 0 errors). No regression run and no part commands - that ring is review's. The fixtures a regression from this diff would show up in are the other geometry and construction passes of `tests/UI.Tests`: `WindowsFormConstructionTest`, `DataphoriaFormConstructionTest`, `DisplayScaleTest` and `PlanSurfaceGeometryTest`. No pre-existing failure was met.
