description: Saving a screen in the visual designer no longer writes back settings the running screen changed on its own: a data source that failed to load is no longer switched off permanently, a source added in the designer now works once it is given its data, and a tabbed screen keeps the tab the author chose rather than the one the designer's user last looked at.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, src/client/Frontend.Client/ElementInterfaces.cs, src/windows/Frontend.Client.Windows/Notebook.cs, src/windows/Dataphoria/DocumentExpressionForm.cs, libraries/Frontend/Documents/DocumentExpressionEditor.dfd, tests/UI.Tests/FormSaveRuntimeStateTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/modernization-plan.md, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv
----
# A save writes the setting the author chose, not the one the run time changed — landed

The form designer edits a **live** node tree — it builds the form, activates it and shows the real controls — and *Save* serializes that same tree. `bug-a-form-save-writes-state-no-document-can-hold` took the two members that are pure run-time state and could simply stop being published. This ticket took the two that are real settings an author writes, so neither could be suppressed: each kept one meaning for the document while the run time's own state moved somewhere else.

Before the fix, a probe form saved as

```
<source enabled="False" expression="NoSuchTableInThisCatalog" bop:name="Failing" />
<source enabled="False" expression="TableDee" bop:name="Added" />
<notebook activepage="Second" bop:name="Tabs">
```

— a source whose view could not be opened, written off permanently; a source added in the designer and then given a real expression, dead in the document from the moment it was created; and the second tab, which was simply the tab the probe had last looked at.

**`Source.Enabled`** (`src/client/Frontend.Client/Data.cs`): the two run-time writes are gone. The `catch` around `_dataView.Open` now does what the re-entrant `Enabled = false` did by its own route — `ClearDataView()` and the `OnUpdateView` notification — and rethrows; `DataView == null` is the state every consumer of a source actually reads. `Activate` no longer disables a source with an empty expression; `InternalUpdateView` declines to build a view instead, which is what fixes the designer gesture, so the expression typed into a new source opens its view. `DisableSourceEvent.Handle` is untouched: that is an author's own event node, and a save writing its effect is the author's own setting.

**`Notebook.ActivePage` and the new `Notebook.SelectedPage`** (`src/windows/Frontend.Client.Windows/Notebook.cs`): `ActivePage` keeps its name, its place in the document and the author's value; `SelectedPage` is the page showing, unpublished and not browsable, on the concrete class and deliberately not on `INotebook` — a member added to a published interface breaks every extension implementing it, and a script action's field for a node is declared with the node's own class, so a script reaches the new member without a cast. The two gestures are told apart **by the path, not by a flag**: assigning the member is a deliberate choice about the document and reaches the setter; clicking a tab reaches the control and comes back through `SetActive`. The shipped `DocumentExpressionEditor` form's script and Dataphoria's document-expression dialog, the two readers that wanted the showing page, now read `SelectedPage`.

The implement stage is commit `ticket(implement): bug-form-designer-save-writes-the-forms-runtime-state`; the principle is on [docs/architecture/frontend.md](../../docs/architecture/frontend.md) and the two application-facing entries are on [forms-and-the-windows-client.md](../../docs/migration-notes/forms-and-the-windows-client.md) and [extensions-user-interface.md](../../docs/migration-notes/extensions-user-interface.md).

## Review findings

The implement diff was read before the handoff was read. The handoff was honest and its three self-flagged departures from the fix ticket each hold up; one regression it had introduced did not, and that was found by reading the designer's own node-move code rather than the diff.

### What was checked

- **The departure the handoff asked be checked hardest** — the `ActivePage` setter recording on *every* assignment rather than only while inactive — is right, and the fix ticket's own prescription would have been a defect. Re-measured from the designer's code rather than taken from the handoff: `FormDesigner.HostFromDocumentData` ends with `host.Open()`, and `FormDesigner.ActivateNode` assigns `FPropertyGrid.SelectedObject = node.Node`, the live node. So the property grid is the *active* case, and a setter that recorded only while inactive would have left an author with no way to set a notebook's opening page at all — the grid would have moved the tab and recorded nothing.
- **The one-word change to a shipped document's script** (`Notebook.ActivePage.Name` to `Notebook.SelectedPage.Name` in `DocumentExpressionEditor.dfd`), which the handoff called the cheapest thing in the diff to get wrong silently. The reasoning holds: `ScriptAction.ScriptVisibleType` returns the node's own class whenever the script's assembly can name it, `Alphora.Dataphor.Frontend.Client.Windows.Notebook` is public, and there is exactly one notebook *node* class in the repository — the other `Notebook.cs` is a client control, not a node type — so no second client could see the member missing. Still unmeasured, and the generalized check for it is now filed rather than written here (below).
- **Every reader of a source's `Enabled`.** Across `src/client` and `src/windows` the only one left is `InternalUpdateView`'s own `_surrogate.Enabled`; `CheckEnabled`, `DataAction.GetEnabled` and `Source.HandleEvent` each test the view. So the handoff's "nothing downstream sees a difference" is measured rather than asserted.
- **That the new `catch` arm is equivalent to the old one.** The `Enabled` setter is `_enabled = value; if (Active) InternalUpdateView();`, and the re-entrant call with `Enabled` false did exactly `ClearDataView()` and one `OnUpdateView` before the `throw;` unwound the outer frame past its own notification. The arm is that, minus the write to `_enabled`. The declined-view path leaves the same end state too: `_dataView` null and `DataSource.DataSet` null.
- **That a detail source of a failed master is unaffected.** `InternalUpdateMaster` reads `Master.DataSource`, not the master's `Enabled` or `DataView`, so nothing there changes with the flag.
- **That Dataphoria's `SelectedPage` reads are live when they run.** `DocumentExpressionForm` reads them after `ShowModal` returns and before the `finally` disposes the form, and that notebook has three pages and an `activepage`, so the member cannot be null there — the same two reasons the old `ActivePage` reads were safe.
- **The customization path**, which the handoff did not run: three `.dfdx` files set `activepage` on a notebook whose pages are merged in from an ancestor, and `FormCustomizationSaveTest` saves the difference over them. It passes.

### Found and fixed in this pass

- **A regression the handoff did not know it had: dragging a notebook page into a new position threw away the author's opening page.** The new `ChildrenChanged` arm dropped `_activePage` whenever the page it named was not among the children — and `DesignerNode.InternalMoveNode` moves a node by **disowning it from its parent and re-inserting it**, so an ordinary reorder of tabs arrives as a removal with the same page coming straight back. `ChildCollection.Removed` calls `ChildrenChanged` on the way through, so the reference was cleared in the gap and never restored: the author's `activepage` was silently gone from the next save. Measured, not inferred — the new case below fails with `Expected: same as <Second> / But was: null` against that arm and passes without it.

  Fixed by moving the invariant from the children-changed notification to the member itself: the `ActivePage` getter answers only a page that is still one of this notebook's children, and the field is kept across the gap, which nothing reads. That is one mechanism rather than two, it is the same invariant the setter already enforces on the way in, and it closes a case the dropped arm covered only by accident — a page dragged into a *different* notebook, where the field would have gone on naming a page this notebook no longer owns. `Activate` reads the property rather than the field for the same reason.
- **The migration note named two properties that do not retry.** Its last sentence said a property set on a source whose load failed — "a filter, an order" — now reopens the data instead of doing nothing silently. Neither example is one: `Filter` is handed to an already-open view and guards on `_dataView != null`, so it did nothing before the fix and does nothing now, and `Order` goes through `CheckEnabled` and throws either way. The properties that *do* retry are the ones the view is built from — the expression, the open state, the cursor settings — and the entry now names those. The claim itself stands; only the examples were wrong, and an application author reading that cell would have gone looking for a change in the wrong place.
- **`INotebook`'s own reference documentation still described the old meaning.** `ActivePage`'s `<doc/>` summary read "The currently active notebook page" — the wording the implementer corrected on the concrete class as "the wrong half" — and `OnActivePageChange`'s read "when the active page changes", which is now the *showing* page rather than the authored one. These are the harvested reference text for the two published members this ticket redefined, so they are the first place an author would look. Both corrected, and the concrete class's `[Description]` for the action brought into line with it.
- **Two stale measurements in the documentation tooling.** Editing the migration-notes entry changed its content hash, so `tools/docs-migration-notes/pages.tsv` needed re-keying — `check_notes.py` reported it, as it is meant to — and `tools/docs-migration-notes/README.md`'s figure for the page that will want the next child moved from 3,981 words to 3,988. The correction was deliberately kept close in length to the text it replaced, because that page has single-digit headroom and a child-page split is not this ticket's work.

### Tests

One case added, none cut. The implementer's six each pin a named piece of the specification against real branching, and none restates the implementation or verifies a mock, so there was nothing to cut; the three that start a server do so because activation is the step that introduces the state, which is not a cost that can be avoided at a lower layer.

- `MovingANotebookPageKeepsTheOpeningPageAndDeletingItClearsIt` is the reproduction of the regression above, with both arms of the one rule: a page moved keeps the setting and the save still writes it, a page deleted clears it and the save writes no name the document cannot resolve. No server — the removal reaches `ChildrenChanged` whether the tree is running or not, and the assertion that matters is on the saved document. It also closes the handoff's own "the `ChildrenChanged` stale-reference drop is untested" gap, from the other direction.

### Parked as a tripwire, not filed

- **The last reader of a source's `Enabled` flag** (`src/client/Frontend.Client/Data.cs`, `InternalUpdateView`'s surrogate arm). With the flag no longer latched, a source sharing a surrogate whose own open failed now shares that surrogate's null view where it used to fall through and open one of its own. The handoff reasoned this and measured it unreachable; the reasoning was nowhere a future reader would meet it, so it is a `NOTE:` at the site now, carrying the measurement and the choice to make if a surrogate link is ever used. Conditional, so not a ticket.

### Filed

- `tickets/backlog/debt-no-check-that-a-shipped-forms-scripts-still-compile.md` — **nothing in the repository compiles any of the 85 script snippets the shipped form documents carry**, and the client declares each named element's field with that element's own class, so a snippet breaks the moment such a member is renamed. This ticket's own `.dfd` change is the instance: it had to be reasoned because there was no way to run it, and had the reasoning been wrong, every use of the development environment's *document expression* dialog would have failed and no test would have said a word. Filed at the generalized rung rather than as a point fix, per *Architecture first*: one check over the corpus retires the class. The obstacle is named in the ticket — composing a snippet's source needs a host, which `FormDocumentNodeTreeTest` deliberately does not have. The site-claim grep over the board found nothing else open on these files; `bug-unlinking-a-shared-data-source-subscribes-to-it-again`, which the implement stage filed from the same read of `Source.Surrogate`, is a different site and stands as filed.

### Left as the implementer left them, deliberately

- **A `setpropertyaction` that sets `activepage` on a running form, followed by *Design* on that form and a save, writes what the action set.** Same category as `DisableSourceEvent` writing `Enabled`, which the fix ticket directed be left alone: an author's own gesture, told from a user's by the path it takes. Stated in the migration-notes entry.
- **Re-assigning `ActivePage` the value it already holds now moves the tab**, where the old outer `if (_activePage != value)` guard made it do nothing while another tab was showing. That is the better reading of "set the active page" and nothing in the repository depends on the old one, so it is not worth a note of its own.
- **Nothing was driven by hand**, by the implement stage or by this one. Every claim about the designer is read off `FormDesigner`'s own code; the cases drive the tab control directly, which is what a click reaches, but no click, no property grid and no real drag was exercised. That is the gap to close whenever the form designer is next driven by hand.

No accepted-tradeoff `NOTE:` was found at any site this diff touches, so nothing was declined on that ground.

## What was run

Build first, then one ring wider than the implement stage's filters, once: its set plus the rest of `tests/UI.Tests`' frontend-client and Dataphoria fixtures and the customization save path, and the two server-side frontend fixtures. The engine is untouched, so the coverage scripts are not the ring, and the part commands were not run — this is three product files, one shipped form document and documentation, none of it the build, test or documentation infrastructure and none of it the lexer, parser or compiler.

```
dotnet build Dataphor.slnx                                                   0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormSaveRuntimeStateTest|
  FormDocumentRoundTripTest|FormDocumentNodeTreeTest|FormCustomizationSaveTest|
  FrontendClientSerializationTest|FrontendClientEditorAttributeTest|AttachedDataViewTest|
  WindowsFormConstructionTest|NodeTypeRegistrationTest|NodeTypeChecklistTest|
  DataphoriaFormConstructionTest|ControlConstructionTest|ScriptCompilerTest|
  CollectionBrowseListTest|ContextMenuTest"                                  152 passed, 13 s
dotnet test tests/DAE.Server.Tests --no-build --filter
  "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FrontendDerivationGoldenTest"
                                                                              85 passed, 7 s
python tools/docs-size-check/check_size.py                                   45 files, 0 over the limit
python tools/docs-migration-notes/check_notes.py                             275 entries on 21 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes                     9 passed
```

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written.
