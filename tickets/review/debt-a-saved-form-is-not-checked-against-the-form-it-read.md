description: The check that opening a screen in the visual designer and saving it unchanged gives back the screen that was opened now covers every kind of screen element, including the grids, text boxes, lookups and calendars that show data.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormActivationProbes.cs, tests/UI.Tests/FormActivationRoundTripTest.cs, docs/architecture/frontend.md, AGENTS.md
----
## What landed

`FormActivationRoundTripTest` now covers **68 of the 70 entries** of the shipped node-type table, up from 41. The 27 entries the harness had deferred with *needs a source with data* or *needs another document* are all probed; the exclusion list is down to two entries and neither is an element of a form (`session`, which is not a node, and `module`, which is the root of a different kind of document). Nothing anywhere in the tree still names this ticket's slug.

The 70 cases pass and the fixture's recorded-difference table is **still empty**: no element of the shipped node-type table writes run-time state into a saved document. That is the finding, and it now holds for the elements an application is mostly made of rather than only for the structural ones.

Three things changed to get there:

- **`tests/UI.Tests/FormActivationProbes.cs` is new.** The 68 probe documents and the D4 that creates the data behind them moved out of the fixture, which is what the harness's own `NOTE:` said to do if this tranche landed as written. The fixture is 565 lines of comparison, classification and assertions; the documents are 697 lines beside it.
- **The fixture's instance carries the `Frontend` and `SimpleDevice` libraries** and registers Frontend in its one-time setup, which is what makes a document expression resolvable for the two frame elements. `HostedInstance` copies a library into the instance's own temporary folder, so the probe document the frames load is created in a copy and the repository sees nothing.
- **Two assertions were added** for the states the error list does *not* report (below).

### What each group of probes needed

| group | what it needed |
| --- | --- |
| `text` `textbox` `texteditor` `checkbox` `choice` `datetimebox` `numerictextbox` `image` `file` | one shared session table with a column of each type (String, Boolean, DateTime, Decimal, Binary, Graphic) plus an extension and a name column for `file` |
| `grid` `textcolumn` `imagecolumn` `checkboxcolumn` `triggercolumn` `sequencecolumn` | a grid over that table holding exactly the column under test |
| `search` `searchcolumn` | a search over that table with one column |
| `quicklookup` `fulllookup` `lookupaction` | **only a source** - a lookup resolves its document on a keystroke, not while it activates, so all three were in the wrong exclusion group |
| `frame` `notebookframepage` | a real form document, created by the set-up script with `Frontend.CreateAndSave` |
| `scheduledaygrouped` `scheduleweekgrouped` `scheduleappointmentverb` `scheduletimeblockverb` | appointment and group tables of their own |
| `tree` | a hierarchy table and the three expressions that walk it, modelled on `samples/Sample.Components/Documents/Sample11STH.dfd` |

The schedules do activate with no message pump - all four cases pass, WPF control inside an `ElementHost` and all.

## The two new assertions, and why they are not decoration

Both were watched failing. Both catch a state the product genuinely reaches and the error-list assertion says nothing about:

- **Every source that names an expression has an open view.** A source written `enabled="False"` opens no view, reports no error, and every element bound to it still activates and still reports `Active == true`. Measured: with `enabled="False"` added to the shared probe source, **29 of the 70 cases fail** on this assertion and the form's error list stays empty - so without it those 29 would have passed over an empty form. That is the state `bug-form-designer-save-writes-the-forms-runtime-state` used to write into a saved document.
- **A frame has the document it names loaded inside it.** With the document expression emptied, both frame cases report `Active == true`, report no error, and have a null `FrameInterfaceNode`. Both fail on this assertion.

## Verification, and what to re-check

`dotnet build Dataphor.slnx` - 0 errors, 0 warnings in `UI.Tests`.

Targeted set, the filter this ticket named:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~ScheduleElementSizeTest"
```

**136 passed, 0 failed, 16 s.** `FormActivationRoundTripTest` alone: **70 passed, 11 s** (before this tranche: 43 passed, 6 s). No pre-existing failures surfaced.

**Where the time goes.** Nowhere near the two-minute mark the ticket worried about. The library registration in the one-time setup is part of the 11 s but is not visible as any one case; the slowest case is `scheduledaygrouped` at about 0.6 s, which pays once for the WPF application and its resource dictionary, and the other three schedule cases are about 0.15 s each. Everything else is between 0.14 s and 0.35 s. Nothing is worth optimising.

Documentation gates: `check_size.py` 64 files, 0 over the limit (`docs/architecture/frontend.md` is 1,415 words of 1,500 after the amendment); `check_links.py` 4,308 links, 0 errors; `check_notes.py` 350 entries, 0 errors. `check_paths.py` reports **one finding, and it is an artefact of this stage rather than a problem**: it enumerates with `git ls-files`, which still lists `tickets/implement/debt-a-saved-form-is-not-checked-against-the-form-it-read.md` until the deletion is committed, so it reports that path as "cannot read". It was 0 findings before the ticket file was deleted and will be 0 again once the runner commits. No migration note: no product code changed.

### Breaks run during implementation, and their results

Each was applied, built, run, and removed; `git status` was confirmed clean of them before the final run.

| break | result |
| --- | --- |
| tree probe's source names a table that is not there | exactly the `tree` case fails, error list quoting `Unknown identifier "NoSuchTableInThisCatalog"` |
| shared probe source `enabled="False"` | 29 cases fail on the new source-view assertion, naming the source; error list empty |
| frame document expression emptied | both frame cases fail on the new frame assertion |
| frame document names a document that does not exist | both frame cases fail - `host.Open()` throws, so a missing document is loud |
| `textbox` bound to a column the table has not got | the `textbox` case fails, error list quoting `Object "NoSuchColumn" not found` |
| `textcolumn` bound to a column the table has not got | the `textcolumn` case fails, error list quoting `Error binding data. Column name (NoSuchColumn) not found` |
| `searchcolumn` bound to a column the table has not got | **all 70 still pass** - see the honest gap below |
| `loadasselected="False"` dropped from the notebook frame page | all 70 still pass, so the attribute was not load-bearing and was removed |

## What a reviewer should look at first, and the honest gaps

- **`search` and `searchcolumn` assert less than the rest of the data-bound group.** Measured: a `searchcolumn` naming a column no view carries activates silently and reports nothing, because the search control builds one incremental control per column of the *view's order* and consults a declared search column only for the title and width of the one it matches. So those two cases say the element activated and registered its column, not that it bound one. Recorded as a comment at the probe site. The probes name the key's column (`ID`) so that they are at least over a column the control looks at. Not a product defect - the element is designed that way - but it is the one place in this tranche where a probe's reach is narrower than it looks.
- **Four cases create a `System.Windows.Application` in the test process and nothing tears it down.** `ScheduleDayGrouped.Activate` constructs one when `Application.Current` is null. Harmless today - `tests/UI.Tests` holds no other WPF consumer, `ScheduleElementSizeTest` reading the element's size members without activating it - and parked as a `NOTE:` at the schedule probes: a fixture here that later wants a WPF application must take `Application.Current` rather than construct a second, which throws.
- **`lookupaction`, `quicklookup` and `fulllookup` were excluded for the wrong reason by the harness** (*needs another document*). They need only a source. Worth a reviewer's eye on whether the new grouping of the probe file still reads correctly now that the lookups sit with the ordinary actions.
- **The test method's parameter is now the node type's name, not the probe.** That is what lets the probe documents live in an `internal` class, a public test method not being allowed an internal parameter type. Case names are unchanged (`SetName(nodeType)`), so nothing a report or a filter sees moved.
- **`AGENTS.md` carried a stale claim** that `tests/UI.Tests` "copies no libraries from the runtime layout, an empty library folder being all the hosted server needs". That went stale when `test-ui-smoke` landed; this tranche makes a second fixture depend on the layout. Corrected in place to name the two fixtures that copy `Frontend` and `SimpleDevice` and to say that a run of the project needs the layout built.
- **The frame cases' scope is written down** in the fixture's remarks, as the ticket asked: what those two cases assert is what the frame element wrote into the document it is *in*; the inner document's own round trip belongs to the cases for the node types it is made of, which is why the document the frames load is the smallest form there is.

### Not done, deliberately

- **No shift source and no `groupconditioncolumn` on the schedule probes.** Both are optional and neither changes what activating the element does. Stated at the site.
- **No test for the library registration or the extra columns,** as the ticket says: wiring, covered by every case that uses them.
- **No new product-code change and no defect found.** Every one of the 27 new elements activates clean and round-trips clean, so there was nothing to triage, nothing to fix locally and nothing to file.
