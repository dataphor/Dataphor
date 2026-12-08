description: Four small dialogs in the form designer, the ones for listing a table's keys, its orders, its constraints and an adorn's column expressions, showed an empty list instead of what they are meant to be listing; they now show it, and they refresh after a user adds, edits or deletes an entry.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/Editor.cs, src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, tests/UI.Tests/CollectionBrowseListTest.cs, tests/UI.Tests/MetaDataEditFormTest.cs, docs/migration-notes/extensions-user-interface.md, docs/migration-notes/extensions-user-interface/resolution-and-dots.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/migration-notes.md, docs/README.md, docs/migrating-to-4.0.md
repro: verified
----
# The collection browse dialogs list what they hold

## What shipped

`AbstractCollectionBrowse` in `src/windows/DAE.Client.Controls/Design/Editor.cs` is the base class of the four browse dialogs the development environment's property grid opens - for an adorn's column expressions, a table's constraints, its orders and its keys. It offered a `protected virtual InitColumns()` for the column headings that nothing ever called, so every one of the four drew a details-view list with no columns, which draws no rows at all whatever the object held. Three of the four never loaded their rows either, each refreshing after some of Add, Edit and Delete and not others.

`ticket(implement): bug-collection-browse-dialogs-show-no-columns` gave the base class the two points it was missing and routed all sixteen call sites through them:

- `InitializeComponent()` ends with `InitColumns()`, after `ResumeLayout(false)` so the `AutoScaleMode`-before-`AutoScaleDimensions` pair that `ScalingBaselineTest` holds as source text is untouched. Each of the four subclasses already had an override; they are now reached.
- A second hook, `protected virtual void RefreshList()`, rebuilds the list from the collection. The three private `…Changed(sender, item)` methods became that override, dropping the two parameters all three bodies ignored; `KeyDefinitionsBrowse` gained one, rendering a key as its column names joined with `", "` and no direction suffix. Every subclass calls it from the end of its own constructor and after every Add, Edit and Delete - sixteen sites, four of which refreshed before.

Both hooks stayed `virtual` and the class stayed concrete: making either abstract would force `AbstractCollectionBrowse` itself to be abstract, and it is a public type with a public parameterless constructor that `ControlConstruction` in `tests/UI.Tests` constructs. `KeyDefinitionsBrowse`'s one heading reads `"Key"` rather than `"Order"`, which was a verbatim copy of the order dialog's.

A second defect in the same assembly: `MetaDataEditForm.Changed()` in `AdornExpressionDesigner.cs` re-added its list's two columns in the branch that runs when `MetaData` is set to null, so the list grew by two columns per clear. The two lines are deleted. The path is dormant - nothing in the repository sets that property - which is why the growth was never observed.

The migration notes page that owed the two entries, `docs/migration-notes/extensions-user-interface.md`, stood at 3,798 words against its 4,000-word cap with 380 words of entries to add, so the ticket cut a child page first: `docs/migration-notes/extensions-user-interface/resolution-and-dots.md`, five entries about drawing at the display's own resolution. Parent 3,050 words after the two new entries, child 1,233.

## Review findings

The implement-stage diff was read first and in full, then driven: the four dialogs were constructed over sample collections, shown, and captured off screen with `PrintWindow` from a throwaway fixture that was deleted afterwards. That answered the part of the handoff's "what a reviewer should check by hand" that does not need a running server.

**Fixed in this pass.**

- **Four dead statements.** `listViewItem.Tag = null;` stands in all four Delete handlers immediately before the `RefreshList()` that clears and rebuilds every row, so it assigns a field of an item nothing will read again. The implement handoff flagged them and left them for a minimal diff; they are removed. Nothing else reads `Tag` between the removal and the rebuild.

**Checked by driving the dialogs, and right.** Each of the four draws its headings over one row per element, with the text the collection holds: the adorn dialog `Column Name` / `Default` / `Constraint` over two rows, the constraints dialog `Constraint Name` / `Expression`, the orders dialog `Order` over `LastName, DateOfBirth desc` and `CustomerID`, the keys dialog `Key` over `CustomerID, LineNumber` and `Code`. The heading correction is visible - the keys dialog says `Key` where the shipped source said `Order`.

That pass did find **two cosmetic facts the column widths produce, both of them the widths as written in 3.1 and neither a regression**: the adorn dialog's three widths total 390 dots against a list 272 wide, so it opens with a horizontal scroll bar and its third column cut; and the constraints dialog's first heading draws as `Constraint Na...` at its 100 dots. These were invisible for as long as nothing called `InitColumns`. They are left as written - a details-view column here is resizable and reorderable, and with no reference run time there is nothing to say what the widths were meant to be - with a `NOTE:` at each of the two overrides so the next reader does not re-discover them as new.

**Added - a contract the implement stage left unverified.** `tests/UI.Tests/MetaDataEditFormTest.cs`, one case, the reproduction of the `MetaDataEditForm` defect: construct the form over a `MetaData`, set `MetaData` to null, assert the tag list still has its two columns. **Confirmed failing against the two re-added lines** (`Expected: 2, But was: 4`) and passing with them gone; the file was restored and rebuilt. The project's testing rule is that a bug fix owes its reproduction, and this half of the diff had none - the path being dormant is the reason nothing else would ever notice the two lines coming back.

**Recorded as a tripwire, not a ticket.** The four `RefreshList` bodies are the same dozen lines around a different element type - begin update, clear, one item per element with its `Tag` set, focus the first, end update - three of them as they were written and the fourth modelled on them. A base skeleton with a row-filling hook would remove the duplication at the cost of a second protected virtual member on a public type, for one subject; the condition that would make it worth paying is a fifth browse dialog. A `NOTE:` on `AbstractCollectionBrowse.RefreshList` says so.

**Checked and clean, with what was checked.**

- *Every Edit handler refreshes only on `DialogResult.OK`.* Read all four child editors: `AdornColumnExpressionEdit`, `ConstraintEdit`, `OrderDefinitionEdit` and `KeyDefinitionEdit` each write back to the definition only inside `if (DialogResult == DialogResult.OK)` in `OnClosing`, and none of them mutates it as the user works. So a cancelled edit genuinely has nothing to show, and the guard `ConstraintsBrowse.btnEdit_Click` newly gained is the right one rather than a way of losing a change.
- *A null collection.* Three subclass constructors now call `RefreshList()` where they did not, which would throw on a null collection. Every property that reaches these editors initializes its field eagerly (`protected ConstraintDefinitions _constraints = new ConstraintDefinitions();` and the same shape for the other three), the editors pass the property grid's value straight through, and the adorn dialog already loaded its rows from its constructor before this change - so the exposure is unchanged and not reachable from the product.
- *A virtual call from the base constructor.* `InitColumns()` runs before any subclass constructor body. All four overrides touch nothing but `_listView`, which `InitializeComponent` has already created, and the remarks block says that is the contract. A subclass that broke it would fail `CollectionBrowseListTest`'s headings assertion.
- *Call-site count.* `InitColumns()` is called once, from the base; `RefreshList()` from sixteen places - four constructors and twelve handlers - which is what the handoff claims. No stale reference to the three removed `…Changed` methods remains anywhere in the tree.
- *Documentation.* Every number the handoff quotes was re-measured rather than taken: `check_notes.py` reports 263 entries on 21 pages, and `check_size.py --limit 0` gives the parent 3,050, the child 1,233, and the three fullest pages `catalog-and-libraries.md` 3,618, `d4-language.md` 3,601 and `extensions-engine/value-ownership.md` 3,422 - all exactly as `tools/docs-migration-notes/README.md` now records them, including its claim about which page wants the next child. The two new entries, the child page, both indexes and the three places in `docs/migrating-to-4.0.md` were read against the change rather than skimmed. `docs/modernization-plan.md` needs nothing: its WS6 row speaks about these dialogs' scaling geometry, which is unchanged, not about their contents, and the two preceding bug tickets amended no plan text either.

**No tickets filed.** Nothing found crossed the filing bar: the dead statements and the missing reproduction were cheaper to fix here than to describe, the duplication is conditional on a fifth dialog, and the two column widths are cosmetic facts of a design-time dialog with no invariant behind them.

**No tests cut.** Both cases of `CollectionBrowseListTest` earn their place: `EveryBrowseShowsItsCollectionUnderItsOwnHeadings` is the bug's reproduction at the lowest layer that shows it, and `EveryBrowseDialogIsRecorded` is the only thing that would notice a fifth subclass shipping empty - it matches the recorded table against the subclasses reflection finds, both ways.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors.

One ring wider than the implement stage's targeted set, run once from `tests/UI.Tests`: `CollectionBrowseListTest`, the new `MetaDataEditFormTest`, the two fixtures that record this file's constructible set and its scaling baseline as source text (`ControlConstructionTest`, `ScalingBaselineTest`), and the neighbouring control-library and design-time fixtures a regression here would show up in (`ControlResourceTest`, `ContextMenuTest`, `DisplayScaleTest`, `DesignerRegistrationTest`, `HardCodedResourceNameTest`, `WindowsFormConstructionTest`, `DataphoriaFormConstructionTest`) - **29 passed, 0 failed, about 3 seconds.** No engine test was run and none is owed: the diff touches no engine source. No pre-existing failure was met.

Documentation gates: `python tools/docs-migration-notes/check_notes.py` (263 entries, 0 errors), `python tools/docs-size-check/check_size.py` (45 files, 0 over the limit), `python tools/docs-link-check/check_links.py docs` (4,171 links, 0 errors).

## Still owed

**Nobody has used these dialogs in the running program.** Driving them off screen shows what they draw; it does not show the twelve Add, Edit and Delete handlers, each of which opens a modal child editor that a test run has no way to close. The check is to start the development environment, open a form designer on a document with an adorn or a table node, and add, edit and delete an entry in each of the four dialogs: the list should show the change immediately, and **Delete** on a key should remove the row rather than leave it behind, which was the shipped behaviour and made a later **Edit** on that row open an editor over nothing. The dormant `MetaDataEditForm` path cannot be reached from the running program at all.

That pass belongs with the one `docs/contributing/running-the-samples.md` already carries for the development environment's scaling, which has also not been done; it is not tracked here as a ticket of its own.
