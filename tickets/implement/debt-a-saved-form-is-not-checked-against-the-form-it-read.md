description: Finish the check that opening a screen in the visual designer and saving it with no edits gives back the screen that was opened, by covering the screen elements that show data - grids, text boxes, lookups and the rest.
prereq: debt-a-form-activation-round-trip-harness
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDocumentComparison.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, libraries/Frontend/Documents/Windows.NodeTypes.dnt, docs/architecture/frontend.md
difficulty: hard
----
## What is left

`debt-a-form-activation-round-trip-harness` builds the check - a form opened and saved with no edits is the form that was read, with the form actually started in between - and covers every element in the shipped node-type table that needs no data behind it. It leaves roughly 26 entries excluded with one reason: *needs a source with data*. Those are the elements an application is mostly made of - the grids, the text boxes, the lookups, the trees, the schedules - and until they are covered the check does not yet cover the class. Draining that exclusion list is this ticket, and it is what finishes the work item.

Read the harness ticket for the design; everything in it applies here unchanged. This ticket adds probe documents, the data behind them, and the per-element knowledge of what each one needs in order to start. The mechanism is already written.

## The elements, and what each needs to start

Group them by what starting them requires, because that is also the order in which they get harder:

**Bound to a column of a source.** `text`, `textbox`, `checkbox`, `choice`, `datetimebox`, `numerictextbox`, `texteditor`, `image`, `file`. A container, a source, and a `columnname` naming a column of the right type. The probe table the harness creates in setup is where those columns come from; add whatever column types are missing to it rather than giving each probe a table of its own. `file` also wants an extension column and a name column, as `ProbeControls.dfd` shows; `image` wants a `Graphic` column.

**A grid and its column types.** `grid`, `textcolumn`, `triggercolumn`, `imagecolumn`, `checkboxcolumn`, `sequencecolumn`. One probe per column type, each a grid over the probe source with that one column in it, so that a difference names the column type rather than "the grid". `sequencecolumn` exists to reorder rows and may want a script or a sequence column in the table; find out what it needs to activate rather than assuming.

**A search.** `search`, `searchcolumn`. A search element over the probe source, with one column.

**A lookup.** `quicklookup`, `fulllookup`, `lookupaction`. These reach for another form, so they are the first group that may need a document to exist in the catalog.

**Another document.** `frame`, `notebookframepage`. A frame loads a form document by expression and shows it inside itself, so an activated frame is an activated form inside an activated form. This is the group most likely to need the `Frontend` library registered on the fixture's instance.

**The schedules.** `scheduleweekgrouped`, `scheduledaygrouped`, `scheduleappointmentverb`, `scheduletimeblockverb`. WPF controls hosted in Windows Forms, over a source whose columns are the appointment shape. `tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd` and `ProbeScheduleWeek.dfd` are the two documents in the repository that carry them and are the model for the probes.

**A tree.** `tree` needs a root expression, a child expression and a parent expression over a table shaped to be walked, which is more setup than any other single element here.

Expect this list to be wrong in detail - it is read off the node-type table and the two client assemblies, not off a run. The deliverable is that every entry ends up either probed or excluded with a reason, not that this grouping survives contact.

## The library question, decided

Give the fixture's `HostedInstance` the `Frontend` library and its requisite `SimpleDevice`, and register it in the fixture setup with `EnsureLibraryRegistered('Frontend')` - `WindowsClientSmokeTest` does exactly this and its remarks record why `EnsureLibraryRegistered` rather than `RegisterLibrary`, and why an application has to be bound to `Frontend` rather than to `General`. That is what makes a document expression resolvable, which `frame`, `notebookframepage` and the lookups need.

It costs startup time, once, for the whole fixture. Take that cost rather than excluding four or five of the most-used elements in the product: a check that covers the structural elements and not the grid is not the check this work item asked for.

If an element still will not start with the library there, exclude it with what you actually saw as the reason - never a bare skip - and say in the handoff what would cover it.

## Edge cases & interactions

The harness ticket's list applies in full; these are the ones this tranche adds.

- **A source that did not open.** Every element here is downstream of a source with a `DataView`. A source whose view failed to open leaves its bound element activated-but-empty, and the comparison would then pass on an element that was never really showing anything. Assert the source has a view and the element reports itself active, the way `FormSaveRuntimeStateTest.ASaveDoesNotWriteWhyASourceCouldNotOpen` asserts both halves of its own case. This is the data-bound form of the harness's "a case that never activated" hazard and it is the main way this tranche can quietly prove nothing.
- **An element that reads a column the table does not have.** The load reports a missing column as an error and the element activates against nothing. Assert the load reported nothing, per element.
- **A frame inside a form.** Two interfaces are active at once and the inner one has its own error list. A difference inside a frame has to be reported with a path that says which document it is in, or a failure is unreadable. Decide whether the inner document's own differences are in scope for the frame's case and say which in the fixture's remarks - the honest answer is that a frame's probe checks what the frame element wrote, and the inner document is covered by its own case.
- **Shared state across cases, again.** This tranche adds columns to the one shared probe table and a registered library to the shared instance. It must not add a second shared mutable thing: a case that inserts, updates or deletes rows changes what later cases read, and NUnit's order is not the source order. If a case needs to change data, it needs its own table.
- **The schedules' WPF hosting.** These are the only elements in the table whose control is WPF inside a Windows Forms host. `tests/UI.Tests` already sets `UseWPF` and `ScheduleElementSizeTest` exercises the control library, so the pieces load; what is untested is one of them activating inside a started form with no message pump. If it will not, that is a finding worth its own sentence in the handoff, not a silent exclusion.
- **Cost.** This tranche roughly doubles the number of activated forms and adds a library registration to the fixture's startup. Measure the fixture's wall-clock time before and after and report both. If the whole fixture passes about two minutes, say so and say where the time goes; an expensive pass that nobody can afford to run is worse than a cheaper one that covers less.
- **The exclusion list must actually drain.** The harness records this ticket's slug against every deferred entry. Every entry this ticket covers loses that record; any entry it cannot cover keeps a record with a *new* reason - what was tried and what it needs - and no longer names this ticket, because this ticket will be done. An entry left naming a finished ticket is the blind spot the both-ways assertion exists to prevent.

## Verification, and what not to test

As with the harness, this ticket is a test and most of it is verified by construction. The additions that are not: that a bound element really activated (the source-has-a-view and element-is-active assertions, watched failing once against a probe whose source names a table that is not there), and that the exclusion list drained (the both-ways assertion against the shipped table).

No test for the library registration or the extra columns - wiring, covered by every case that uses them.

## Documentation

Amend the sentence the harness ticket added to `docs/architecture/frontend.md` so that it says what the check now covers, rather than adding a second sentence. Run `python tools/docs-size-check/check_size.py` afterwards: the page was 1,271 words of a 1,500-word cap on 2026-12-13 and the harness adds to that.

No migration note unless a defect found here is fixed in product code, in which case that fix carries its own entry by the usual rule.

## TODO

- Read `tests/UI.Tests/FormActivationRoundTripTest.cs` as the harness ticket leaves it, and `WindowsClientSmokeTest`'s library and application setup.
- Give the fixture's instance the `Frontend` and `SimpleDevice` libraries and register `Frontend` in the fixture setup.
- Extend the shared probe table with the column types the bound elements need, in one place.
- Add probe documents and cases group by group, in the order above, deserializing and activating each: the column-bound elements, the grid and each of its column types, the search, the lookups, the frame pair, the schedules, the tree.
- Assert per case that the load reported nothing, that the source has a view, and that the element under test reports itself active.
- Prove it can fail: point one probe's source at a table that is not there, watch the case fail naming the source, then put it back.
- Drain the harness's exclusion list: every entry covered loses its record; every entry still excluded gets a reason that says what was tried.
- Triage every difference found: fix the locally obvious ones here with their reproduction, record the rest with a verdict and exact lines naming the ticket that answers them, `NOTE:` the conditional ones at their site.
- Amend the `docs/architecture/frontend.md` sentence and run `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set and name the filter in the handoff: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~ScheduleElementSizeTest"`.
- Report the fixture's wall-clock time, before and after this tranche.
