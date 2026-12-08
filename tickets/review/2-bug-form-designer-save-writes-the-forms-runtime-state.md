description: Saving a screen in the visual designer no longer writes back settings the running screen changed on its own: a data source that failed to load is no longer switched off permanently, a source added in the designer now works once it is given its data, and a tabbed screen keeps the tab the author chose rather than the one the designer's user last looked at.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, src/windows/Frontend.Client.Windows/Notebook.cs, src/windows/Dataphoria/DocumentExpressionForm.cs, libraries/Frontend/Documents/DocumentExpressionEditor.dfd, tests/UI.Tests/FormSaveRuntimeStateTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/modernization-plan.md, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A save writes the setting the author chose, not the one the run time changed

The form designer edits a **live** node tree - it builds the form, activates it and shows the real controls - and *Save* serializes that same tree. The prerequisite ticket took the two members that are pure run-time state and could simply stop being published. This ticket took the two that are real settings an author writes, so neither can be suppressed: each had to keep one meaning for the document while the run time's own state moved somewhere else.

Measured before the fix, from the saved document a case produced:

```
<source enabled="False" expression="NoSuchTableInThisCatalog" bop:name="Failing" />
<source enabled="False" expression="TableDee" bop:name="Added" />
<notebook activepage="Second" bop:name="Tabs">
```

The first is a source whose view could not be opened, written off permanently. The second is a source added in the designer and then given a real expression - dead in the document from the moment it was created. The third is the second tab, which is simply the tab the case had last looked at.

## What changed

**`Source.Enabled` (`src/client/Frontend.Client/Data.cs`).** Three places wrote it at run time; two of them are gone.

- The `catch` around `_dataView.Open` no longer assigns the property. It does what the re-entrant `Enabled = false` did by its own route - `ClearDataView()` and the `OnUpdateView` notification - and then rethrows. `DataView == null` is the state every consumer of a source actually reads (`CheckEnabled`, `DataAction.GetEnabled` and `HandleEvent` all test the view, not the flag), so nothing downstream sees a difference.
- `Activate` no longer disables a source with an empty expression. `InternalUpdateView` declines to build a view instead: its inner `else` is now `else if (_expression != String.Empty)`. This is what fixes the designer gesture - the five `if (Active && Enabled)` property guards stay true, so the expression typed into a new source opens its view.
- `DisableSourceEvent.Handle` is untouched. That is an author's own event node, and a save writing its effect is the author's own setting.

**`Notebook.ActivePage` / the new `Notebook.SelectedPage` (`src/windows/Frontend.Client.Windows/Notebook.cs`).** `ActivePage` keeps its name, its place in the document and the author's value; `SelectedPage` is the page showing, `[Publish(PublishMethod.None)]` and `[Browsable(false)]`, on the concrete class and deliberately not on `INotebook`.

- `Activate` and `ChildrenChanged` compute the page to show into `_selectedPage` (`_activePage` or the first child) instead of recording it, so a notebook the author gave no `activepage` never gains one.
- `SetActive` - reached only from the tab control's selection-changed event, which is what a tab click reaches - writes `_selectedPage`.
- `InternalLayout` and `BaseNotebookPage.IsSelected` moved onto `SelectedPage`, as did Dataphoria's three reads in `DocumentExpressionForm`, with the local typed as the concrete `Frontend.Client.Windows.Notebook`.
- `ChildrenChanged` also drops an `_activePage` or `_selectedPage` that is no longer a child.

## The three places this departs from the ticket, each worth the reviewer's attention

**1. The `ActivePage` setter records always, not only while inactive - and this is the change the reviewer should check hardest.** The ticket said "while inactive it assigns, which is the property grid and the deserializer, and that is right". The property grid is **not** the inactive case: `FormDesigner.HostFromDocumentData` calls `host.Open()` before handing the host over, and `FormDesigner.ActivateNode` binds `FPropertyGrid.SelectedObject` straight to that live node. Had the setter been written as the ticket described, an author would have had no way to set a notebook's opening page at all - the grid would have switched the tab and recorded nothing, and the save would have written nothing. So the setter now validates, records `_activePage`, and then drives the tab control if the form is running.

The two gestures are told apart **by the path, not by a flag**: assigning the member is a deliberate choice about the document and reaches the setter; clicking a tab reaches the control and comes back through `SetActive`. `ASaveWritesTheOpeningPageTheAuthorChoseAfterAnotherTabWasLookedAt` is the case that pins this, and it could not have been written before the fix, the two having been one member.

A residual case follows from that choice and is **not** fixed: a `setpropertyaction` that sets `activepage` on a running form, followed by **Design** on that form and a save, writes what the action set. That is the same category as `DisableSourceEvent` writing `Enabled`, which the ticket directed be left alone - an author's own gesture - so it is deliberate rather than overlooked. It is stated in the migration-notes entry.

**2. A reader the ticket did not list, in a shipped document.** `libraries/Frontend/Documents/DocumentExpressionEditor.dfd` holds a `scriptaction` whose script reads `Notebook.ActivePage.Name` to validate whichever page the user is on. A script action's generated class declares each named node's field with **the node's own class** (`ScriptAction.ScriptVisibleType`), so `SelectedPage` is reachable from a script with no cast and no interface member - which is why this did not have to go to `blocked/`. The script now reads `Notebook.SelectedPage.Name`. **Nothing in the suite compiles the shipped documents' scripts** (`ScriptCompilerTest` compiles a sample's script and literals of its own), so this one-word change is reasoned rather than measured. It is the cheapest thing in this diff to get wrong silently, and a reviewer may judge it worth a case.

**3. `InternalUpdateView`'s gate is the restructure, not the literal condition.** The ticket asked for `_enabled && ((_surrogate != null) || (_expression != String.Empty))`. Written that way, a source with a surrogate that is itself disabled and no expression of its own would fall to the `else` and build a view from an empty expression, which `DataView.Open` refuses. The `else if` declines instead, which is the same intent stated more precisely.

## Known gaps, honestly

- **Nothing was driven by hand.** No designer, no Dataphoria, no property grid, no real tab click. Every claim about the designer is read off `FormDesigner`'s own code (`host.Open()`, the property-grid binding, `RequestSave`). The case drives the tab control directly, which is what a click reaches, but a click itself is unexercised.
- **The `ChildrenChanged` stale-reference drop is untested.** It is there because, with `_activePage` no longer following the tab control, deleting the authored active page in the designer would otherwise leave a reference to a removed node for the serializer to write as a name no document can resolve - a new way to spoil a document. Reproducing it needs a page removal from a live tree, which no case here does.
- **One behaviour change in the `Surrogate` path is reasoned, not measured.** A source whose surrogate's own open failed used to fall through and build its own view, because the failure latched the surrogate's `Enabled` off; now the surrogate stays enabled and the source shares its (null) view. Nothing can reach it here: measured 2026-12-08, all 39 `sourcelinktype` attributes in the 54 form documents and their customizations under `libraries`, `samples` and `tests/libraries` say `Detail`, and the word surrogate appears in none of those three trees.
- **`forms-and-the-windows-client.md` is at 3,981 words of its 4,000.** This ticket's entry took it there. The next entry that page is given has to cut a child first; `tools/docs-migration-notes/README.md`'s "page that will want the next child" paragraph has been rewritten to say so, with the figures re-measured.
- **The `[Description]` text on `ActivePage` changed** from "The currently active notebook page." to "The notebook page the form opens on.  Defaults to the first page.", the old wording now being the wrong half. That string is the designer property grid's hint; nothing asserts it.

## The deliberate behaviour change to look at

A source whose load failed is **no longer latched off**. Today a later property set on it did nothing; now it retries the open and raises the same error again. In the designer that is the point - correcting the expression revives the source. In the running client it means an action that sets, say, `Filter` on a source whose load already failed reports the failure again instead of failing silently. The ticket weighed this and chose the retry as the honest behaviour over a private latch cleared on each view-feeding property; it is in the migration notes for applications to read.

## How to validate

`tests/UI.Tests/FormSaveRuntimeStateTest.cs` now has six cases: the prerequisite's three, which need no server, and three that start one. One hosted server and one Windows frontend session for the fixture, created lazily by the first case that needs one so the first three still cost nothing.

| Case | What it verifies |
|---|---|
| `ASaveDoesNotWriteWhyASourceCouldNotOpen` | a source naming a table that is not there and a source given its expression after the form was up are both saved with no `enabled` attribute, and the second one has a `DataView` - that last assertion being the designer gesture, which a clean document alone would not prove |
| `ASaveDoesNotWriteWhichNotebookPageWasBeingLookedAt` | a notebook with two pages and no `activepage` shows its first page, has a null `ActivePage` after activation and after the tab control changes pages, and is saved with no `activepage` |
| `ASaveWritesTheOpeningPageTheAuthorChoseAfterAnotherTabWasLookedAt` | assigning `ActivePage` on the running notebook brings that page to the front **and** is written to the document, and a tab change afterwards does not overwrite it |

Each was measured failing against the unfixed code, and the failures are the defect verbatim - the two `enabled="False"` attributes, the `activepage="Second"`, and `ActivePage` reading `First` after the tab moved. The first two needed their early guards relaxed to reach the document assertions, which was done under measurement and reverted.

Two things cost time and are recorded in the fixture's remarks: the host's root must be a `FormInterface`, or the Windows session's `ReportErrors` falls through to a modal `ErrorListForm` under `#if DEBUG` and the run hangs; and `host.Open()` does **not** throw when a source fails to open, `Node.AfterActivate` collecting the error and handing it to the session.

`FormDocumentRoundTripTest` needed no change and stays green, which is the check that the 15 notebooks already carrying `activepage` and the one source carrying `enabled="False"` (`libraries/Frontend/Documents/DropDependents.dfd`, deliberately disabled until Dataphoria fills its expression) still round-trip.

## What was filed

`tickets/backlog/bug-unlinking-a-shared-data-source-subscribes-to-it-again.md` - a defect met while reading `Source.Surrogate` for arm one and untouched by it: the setter's unlink arm **adds** a second data-notification handler where it should remove one (`src/client/Frontend.Client/Data.cs:1369`), so an unlinked source keeps following the source it used to share and can be asked to rebuild after it has been shut down. Filed rather than fixed because this project's rules ask a bug fix for its reproduction and there is nothing in the repository to reproduce it with - no document anywhere uses a surrogate link - so the reproduction would be a purpose-written document and a server-backed case, more work than the one-operator fix. `repro: static`. The site-claim grep over the board found nothing else open on `Data.cs` or on surrogates.

## What was run

Build, then the ticket's targeted filters plus `DataphoriaFormConstructionTest`, which the `DocumentExpressionForm` change sits beside.

```
dotnet build Dataphor.slnx                                                              0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~AttachedDataViewTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~DataphoriaFormConstructionTest"
                                                                                        126 passed, 9 s
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FrontendDerivationGoldenTest"
                                                                                        85 passed, 9 s
python tools/docs-size-check/check_size.py                                              45 files, 0 over the limit
python tools/docs-migration-notes/check_notes.py                                        275 entries on 21 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes                               9 passed
```

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written. The part commands were not run: this is three product files, one shipped form document and documentation, none of it the build, test or documentation infrastructure and none of it the lexer, parser or compiler.

## What review should widen to

One ring: the fixtures above together with the rest of `tests/UI.Tests`'s frontend-client and Dataphoria fixtures, and `FormCustomizationTest` and `FormCustomizationSaveTest` for the customization path over the same documents. The engine is untouched, so the coverage scripts are not the ring - `FrontendDerivationGoldenTest` above is the derivation side the source change could reach. The one judgement call to make with fresh eyes is item 1 above: whether the `ActivePage` setter recording on every assignment is the right line between an author's gesture and a user's, given that the designer's tree is live.
