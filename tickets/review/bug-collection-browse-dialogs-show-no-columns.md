description: Four small dialogs in the form designer, the ones for listing a table's keys, its orders, its constraints and an adorn's column expressions, showed an empty list instead of what they are meant to be listing; they now show it, and they refresh after a user adds, edits or deletes an entry.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/Editor.cs, src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, tests/UI.Tests/CollectionBrowseListTest.cs, docs/migration-notes/extensions-user-interface.md, docs/migration-notes/extensions-user-interface/resolution-and-dots.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/migration-notes.md, docs/README.md, docs/migrating-to-4.0.md
repro: verified
----
# The collection browse dialogs list what they hold

## What changed

`AbstractCollectionBrowse` in `src/windows/DAE.Client.Controls/Design/Editor.cs` - the base class of the four browse dialogs the development environment's property grid opens - now has the two points it was missing, and all sixteen call sites go through them.

**Columns.** `InitializeComponent()` ends with `InitColumns()`, placed after `ResumeLayout(false)` so the `AutoScaleMode`-before-`AutoScaleDimensions` pair that `ScalingBaselineTest` holds as source text is untouched. Each of the four subclasses already had an override; they are now reached.

**Rows.** A second hook, `protected virtual void RefreshList()`, rebuilds the list from the collection. `AdornColumnExpressionBrowse.ExpressionsChanged`, `ConstraintsBrowse.ConstraintsChanged` and `OrderDefinitionsBrowse.OrdersChanged` became that override, dropping the two parameters all three bodies ignored; `KeyDefinitionsBrowse` gained one, modelled on the order dialog's and rendering a key as its column names joined with `", "` with no direction suffix. Every subclass calls it from the end of its own constructor and after every Add, Edit and Delete - sixteen sites, four of which refreshed before.

Both hooks stayed `virtual` and the class stayed concrete, as the implement ticket required: making either abstract would force `AbstractCollectionBrowse` itself to be abstract, and it is a public type with a public parameterless constructor that `ControlConstruction` in `tests/UI.Tests` constructs. The protection against a fifth subclass forgetting is in the new fixture instead.

`KeyDefinitionsBrowse`'s one column heading reads `"Key"` rather than `"Order"` - it was a verbatim copy of the order dialog's - at the same width of 250.

The `NOTE:` remarks block on `InitColumns`, which recorded that nothing called the method, is replaced by the contract: what each hook is for, when each is called, and why rows cannot be loaded from the base constructor (the collection lives in a subclass field assigned after that constructor returns).

**The second defect in the same assembly.** `MetaDataEditForm.Changed()` in `AdornExpressionDesigner.cs` added its list view's two columns a second time in the branch that runs when `MetaData` is set to null, so the list grew by two columns per clear. The two lines are deleted. **The path is dormant and so the growth was never observed:** `Changed()` is reached only through the public `MetaData` setter and only when the value actually changes, and nothing in the repository sets that property.

## What a reviewer should check by hand

The automated fixture covers what a test can see. What it cannot:

- **The four dialogs on screen.** Start the development environment, open a form designer on a document with an adorn or a table node, select the node, and click the editor button on its `Keys`, `Orders`, `Constraints` or column-expressions property. What a user sees - headings at sensible widths over rows that read correctly - is the part a column count cannot show.
- **The Add, Edit and Delete refresh paths.** Each opens a modal child editor, which a test run has no way to close, so all twelve handlers are unverified by test. Adding, editing and deleting an entry in each of the four dialogs is the check: the list should show the change immediately, and **Delete** on a key should remove the row rather than leave it behind with a null `Tag` (which was the shipped behaviour, and made a later **Edit** on that row open an editor over nothing).
- **The dormant `MetaDataEditForm` path.** Nothing in the product sets `MetaData`, so there is no way to reach it from the running program.

## The test

One new fixture, `tests/UI.Tests/CollectionBrowseListTest.cs`, `[Apartment(ApartmentState.STA)]`, two cases:

| Case | What it verifies |
|---|---|
| `EveryBrowseShowsItsCollectionUnderItsOwnHeadings` | For each of the four dialogs over a collection of two elements: the list is in `View.Details`, its column headings are exactly the recorded ones, it holds one row per element with the recorded first-column text, and every row's `Tag` is set (the Edit and Delete handlers read it) |
| `EveryBrowseDialogIsRecorded` | The recorded table and the `AbstractCollectionBrowse` subclasses reflection finds in the control library are the same set, both ways, so a fifth dialog with no entry fails the run rather than being skipped |

**Both arms were confirmed to fail without the fix**, by disabling each half and running the fixture:

- with the `InitColumns()` call commented out, the headings assertion fails for all four dialogs;
- with the three constructor `RefreshList()` calls removed, the row assertion fails for `ConstraintsBrowse`, `OrderDefinitionsBrowse` and `KeyDefinitionsBrowse` (the adorn dialog loaded its rows already).

The code was restored and rebuilt afterwards.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors.

Targeted, from `tests/UI.Tests`: `dotnet test --filter "FullyQualifiedName~CollectionBrowseListTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~ScalingBaselineTest"` - 5 passed, 0 failed. The two existing fixtures are the ones that record this file's constructible set and its scaling baseline as source text. No pre-existing failures were met.

Documentation checks: `python tools/docs-migration-notes/check_notes.py` (0 errors), `python -m unittest discover -s tools/docs-migration-notes` (9 passed), `python tools/docs-size-check/check_size.py` (0 over the limit), `python tools/docs-link-check/check_links.py docs` (0 errors).

## The migration notes page had to be split first

This is the part of the work the implement ticket did not predict, and the reviewer should weigh it.

The ticket said `docs/migration-notes/extensions-user-interface.md` was well under its 4,000-word cap. It was at **3,798 words** - 202 words of headroom - and the two entries this change owes are 380 words between them, so the append would have broken the gate `.github/workflows/docs.yml` runs. `tools/docs-migration-notes/README.md` prescribes exactly this case: the cut is made *before* the append that would break the gate, two earlier tickets having had to do the same, and it names this page as the one where the next child goes.

So five entries moved onto a new child page, `docs/migration-notes/extensions-user-interface/resolution-and-dots.md` - what the development environment, the design-time dialogs and the control library's settable sizes draw at the display's own resolution rather than at 96 dots per inch, and the drawing engine behind the query analyzer's plan diagram. Parent 3,050 words, child 1,233, both measured after the two new entries landed.

Everything the split pulls along:

- `tools/docs-migration-notes/pages.tsv`: the five keys moved onto the child, the two new entries added, and the key of the one entry whose text the split had to edit (the manifest entry pointed at "the entries on this page about the development environment's resolution", which now links the child).
- `docs/migration-notes.md` and `docs/README.md`: the child is linked from both indexes, which `check_notes.py` gates.
- `docs/migrating-to-4.0.md`: the child is named beside its parent in the page-by-page overview and in the step that opens the screens, the form the two earlier splits used; and the chapter listing the pages that hold an entry with no literal search term now names the child rather than the parent, because the one such entry on that page is among the five that moved.
- `tools/docs-migration-notes/README.md`: the record's entry and page counts, the count of children, the history of which page was cut when, and the paragraph naming the page that will want the next child - which is now `catalog-and-libraries.md` at 3,618 words, the only one of the fullest never cut.

Worth a reviewer's eye on two judgement calls: **which five entries** went to the child (the cut is by subject - drawing at the display's resolution - and keeps all the `DisplayScale.Dots` entries together, which is what a reader greps), and **the child's name and scope sentence**.

## Known gaps

- Twelve of the sixteen refresh sites - every Add, Edit and Delete handler - are verified by reading, not by test, for the modal-dialog reason above.
- The Edit handlers refresh only when the child editor closed with `DialogResult.OK`, which is what the two dialogs that already refreshed after an edit did; each child editor writes its values back in `OnClosing` under the same condition, so a cancelled edit changes nothing to show. `ConstraintsBrowse.btnEdit_Click` gained that guard where it previously did not refresh at all.
- `listViewItem.Tag = null` before the refresh in all four Delete handlers is now dead - `RefreshList` rebuilds every row - and was left in place rather than removed from four handlers for a minimal diff. A reviewer may prefer it gone.
- Nothing in this change was driven on screen. The ticket called for one look at the real dialogs and that is still owed; it is listed above.
