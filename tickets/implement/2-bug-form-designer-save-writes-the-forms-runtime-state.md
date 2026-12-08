description: Saving a screen in the visual designer writes back settings the running screen changed on its own rather than the ones the author chose — a data source that failed to load is written off permanently, a source added in the designer is written off before it is ever used, and a tabbed screen is written back opening on whichever tab the designer's user last looked at.
prereq: bug-a-form-save-writes-state-no-document-can-hold
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, src/windows/Frontend.Client.Windows/Notebook.cs, src/windows/Dataphoria/DocumentExpressionForm.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/modernization-plan.md
difficulty: hard
repro: verified
----
# A save writes a setting the run time changed, not the setting the author chose

The form designer edits a **live** node tree: it builds the form, activates it, and shows the real controls in a pane. *Save* serializes that same tree, so a setting the running form changed on its own is written to the file as if the author had chosen it.

The prerequisite ticket takes the two members that are pure run-time state and can simply stop being written. What is left is the harder half, and the reason this ticket is `hard`: **`enabled` and `activepage` are real settings that authors use**, so neither member can be suppressed. Each has to keep one meaning for the code that reads it at run time while the document gets the author's value - which means deciding, for each run-time write, what that write was actually *for*.

## Arm one: `Source.Enabled`

`Source.Enabled` (`src/client/Frontend.Client/Data.cs:347`) is an ordinary published setting, `[DefaultValue(true)]`. Three places write it at run time:

| Site | What it is for |
|---|---|
| `InternalUpdateView`'s `catch` around `_dataView.Open` (`Data.cs:1172`) | the view could not be opened; stop the rest of the form asking a source that is not there |
| `Activate` (`Data.cs:1770`): `if (_expression == String.Empty) Enabled = false;` | there is nothing to open yet, so do not try |
| `DisableSourceEvent.Handle` (`Data.cs:2068`) | an author's own event node, which exists to disable sources |

The first two make the save write `enabled="False"`, and the saved form is then **permanently** off: the source stays disabled on every later load, including after whatever made it fail has been fixed, and nothing in the document says why.

The second is worse than the ticket this one came from recorded, and it is an everyday designer gesture rather than a failure. A source dropped into the designer's tree is activated immediately - `Node`'s child collection calls `ActivateAll` on a child added to an active node (`src/client/Frontend.Client/Node.cs:505`) - and at that moment it has no expression, so it is disabled. Typing the expression afterwards does **not** revive it: every property setter guards on `if (Active && Enabled)` (`Data.cs:165, 184, 203, 231, 252`), which is now false. Measured: after typing the expression the source's `DataView` is still null in the same session, and the save writes `enabled="False" expression="TableDee"` - a source that is dead in the document from the moment it was created.

Readers of `Enabled` are few, which is what makes this arm tractable:

- `InternalUpdateView` itself (`Data.cs:1138`), and the five property guards above.
- `_surrogate.Enabled` (`Data.cs:1140`) - the only cross-instance read, through `ISource`.
- Nothing else in the repository reads it. In particular `CheckEnabled` (`Data.cs:1549`) does **not**: it tests `DataView == null`, and so does `DataAction.GetEnabled` (`DataAction.cs:65`). The run-time signal for "this source has no data" is already the absence of a view, not this flag.

**Recommended shape: do not write the setting at all, and say directly what each write was for.** No new published member, no second meaning for `Enabled`, nothing added to `ISource`:

- In the `catch`, do what `Enabled = false` did by its re-entrant route - `ClearDataView()` and fire `OnUpdateView` - and then rethrow, instead of assigning the property. The state every consumer reads (`DataView == null`) is then exactly what it is today.
- For the empty expression, drop the assignment in `Activate` and make `InternalUpdateView` decline to build a view when there is nothing to build from: `_enabled && ((_surrogate != null) || (_expression != String.Empty))`. This also fixes the designer gesture above, because the `Expression` setter's guard stays true and the next update opens the view.
- Leave `DisableSourceEvent` alone. It is an author's deliberate gesture; a live-designer save writing it is the author's own setting.

One behaviour change comes with this and it is deliberate, so state it in the handoff and in the migration notes: today a source whose open failed is latched off, and a later property set on it does nothing; afterwards, that property set retries the open and raises the same error again. In the designer that is the point - correcting the expression revives the source. In the running client it means an action that sets, say, `Filter` on a source whose load already failed now reports the failure again instead of silently doing nothing. If that is judged too loud, the alternative is a private latch cleared whenever a property that feeds the view changes; it is more code and more state, and the retry is the honest behaviour, so it is not the recommendation.

The surrogate read is the one place where behaviour is not identical. A source whose `Surrogate` is set and whose surrogate's own open failed today falls through to building its own view; afterwards it shares the surrogate's (null) view. No document in the repository reaches it - measured: every `sourcelinktype` in all 54 form documents is `Detail`, and nothing under `libraries`, `samples` or `tests/libraries` mentions a surrogate - so this is a read of the code rather than a measured change. Record it in the handoff either way.

## Arm two: `Notebook.ActivePage`

`Notebook.ActivePage` (`src/windows/Frontend.Client.Windows/Notebook.cs:88`) is the page a tabbed form opens on - a setting 15 notebook elements in this repository carry. Three places write the backing field at run time:

| Site | What it is for |
|---|---|
| `Activate` (`Notebook.cs:146`) | if the document named no active page, use the first child |
| `ChildrenChanged` (`Notebook.cs:168`) | the same default, on a child added to an active notebook or removed from any |
| `SetActive` (`Notebook.cs:64`), from `SelectionChanged` | the user clicked a tab |

The first two mean **every notebook the designer opens gains an `activepage` the author never wrote**, naming its first page. Harmless in itself - it states what a notebook with no `activepage` already does - but it is how the attribute gets there, and the repository shows it: all 15 notebook elements in all 54 form documents carry `activepage`, and in every single one it names that notebook's own first page. Measured 2026-12-08.

The third is the damaging one: the designer shows a live form, so the designer's user clicks tabs to see them. Whichever tab they last looked at is then written as the form's opening page for every user of that application. (Measured for the first two; the tab click is read from the code - `SelectionChanged` runs only while the control is live, which a case would need a shown form to reach.)

Readers: `Activate` (`Notebook.cs:151`), the removal path (`Notebook.cs:191`), `BaseNotebookPage` asking whether it is the page on top (`Notebook.cs:530`), and Dataphoria's `DocumentExpressionForm` (`src/windows/Dataphoria/DocumentExpressionForm.cs:36-70`), which sets it to switch pages and reads `ActivePage.Name` after the dialog closes to learn which tab the user ended on.

**Recommended shape:** `ActivePage` keeps its name, its place in the document and the authored value; a second member carries what is on top.

- The two default-fills stop assigning, and the page to select is computed where it is needed (`_activePage ?? first child`). A notebook the document gave no `activepage` then never gains one.
- `SetActive` assigns the new member - call it `SelectedPage` - and the readers that mean "which page is showing" move to it: `BaseNotebookPage`'s check, the removal path, and `DocumentExpressionForm`'s three reads. Mark it `[Publish(PublishMethod.None)]` and `[Browsable(false)]`.
- The `ActivePage` setter needs no change for run-time callers: while `Active` it already assigns nothing and drives `TabControl.Selected` instead, so `DocumentExpressionForm`'s *writes* keep working and do not author anything. While inactive it assigns, which is the property grid and the deserializer, and that is right.
- Put `SelectedPage` on the concrete `Notebook` class, **not** on `INotebook`. `DocumentExpressionForm` holds the node as `Frontend.Client.INotebook` and would need a cast to `Frontend.Client.Windows.Notebook`; Dataphoria already references that assembly and `FindNode` returns that class. Adding a member to a public interface breaks every extension that implements it, and this fix does not need it. **If a reader turns up that genuinely cannot be served without an interface member, stop and route that one question to `blocked/`** rather than changing `INotebook` here.

## What this ticket does not claim

Four members were found; the four are not a proof that there are no others. The search that found them was a reflection pass over every class in the shipped node-type table, asking which members BOP would write: 1,033 published members across the table, of which exactly three are published as lists (`Children`, which is the document's own content, plus the prerequisite ticket's two) and the rest as attributes. Reading 1,000 attribute members for "does the run time write this" by hand was not done and should not be: `debt-a-saved-form-is-not-checked-against-the-form-it-read` in `backlog/` holds the generalized check that answers it mechanically, and would have caught all four of these. Fix these two arms; do not open the audit inside this ticket.

## How to know it is fixed

Add to `tests/UI.Tests/FormSaveRuntimeStateTest.cs`, which the prerequisite ticket creates. These two arms need an **activated** tree, which is the step that introduces the state, so this is the part that needs a server. One case covers both, and cost about 5 s when it was measured:

- a `HostedInstance` server, a `DataSession`, a `Frontend.Client.Windows.Session`, `session.CreateHost()`, and a form document deserialized through the shipped node-type table (`NodeTypes.Load()`) into `table.CreateInstance("FormInterface")`, added to the host;
- the document holding a source whose expression names no table, a second source with no expression at all, and a notebook with two pages and no `activepage`;
- `host.Open()`, then - for the designer gesture - set the second source's `Expression` to something real;
- serialize with the client's own `Serializer`, as `FormDesigner.RequestSave` does, and assert the saved document carries no `enabled` attribute on either source and no `activepage` on the notebook, and that the second source has a `DataView` after its expression was typed.

Two things that cost time when this was measured. The host's root must be a `FormInterface`: the Windows session's `ReportErrors` falls through to `ErrorListForm.ShowErrorList` under `#if DEBUG` when it cannot find one, and that modal dialog is a hung run rather than a failed case. And `host.Open()` does **not** throw when a source fails to open - `Node.AfterActivate` collects the error and hands it to the session - so the case must not be written as if it does.

`FormDocumentRoundTripTest` still cannot see either arm, and needs no change: it never activates a form. It is worth re-running, because a notebook that stops gaining `activepage` changes nothing for the 15 documents that already carry it and the fixture should stay green.

## TODO

- `Source`: replace the `catch`'s `Enabled = false` with `ClearDataView()` plus the `OnUpdateView` notification, then rethrow; drop `Activate`'s empty-expression assignment and gate `InternalUpdateView` on having an expression or a surrogate; leave `DisableSourceEvent` as it is.
- Check every one of the five `if (Active && Enabled)` guards still reads correctly against the new gate, and the `_surrogate.Enabled` read at `Data.cs:1140`.
- `Notebook`: stop the two default-fills assigning the authored member; add `SelectedPage` (`[Publish(PublishMethod.None)]`, `[Browsable(false)]`) for the live selection, assigned by `SetActive`; move the three "which page is showing" readers onto it, including `DocumentExpressionForm`'s, with a cast to the concrete class rather than a new `INotebook` member.
- Extend `tests/UI.Tests/FormSaveRuntimeStateTest.cs` with the server-backed case above.
- Add the rule to [the frontend architecture page](../../docs/architecture/frontend.md) beside what the prerequisite ticket puts there: a published member has one meaning, the document's, and run-time state lives in a member of its own. The page was at 885 of its 1,500 words before that ticket.
- Migration-notes entries: [forms and the Windows client](../../docs/migration-notes/forms-and-the-windows-client.md) for what a saved form stops gaining and for the retry behaviour of a failed source, and [user-interface extensions](../../docs/migration-notes/extensions-user-interface.md) for the narrowed meaning of `Notebook.ActivePage`'s getter and the new `SelectedPage`. `Look for` cells: the literal strings `enabled="False"` and `activepage` are what an affected document contains, and `ActivePage` is what an affected extension contains. Run `python tools/docs-migration-notes/check_notes.py`.
- Update the WS6 row in [the plan](../../docs/modernization-plan.md) that still says this defect was filed rather than fixed, in that row's established "has since landed" style, and say that the designer-added-source case was found with it.
- Run `python tools/docs-size-check/check_size.py` after editing the architecture page.
- Targeted tests: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~AttachedDataViewTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~NodeTypeRegistrationTest"`, and `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FrontendDerivationGoldenTest"` for the derived forms the source changes reach.
