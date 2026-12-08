description: Four small dialogs in the form designer, the ones for listing a table's keys, its orders, its constraints and an adorn's column expressions, show an empty list instead of what they are meant to be listing, and none of them shows an entry a user has just added.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/Editor.cs, src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, tests/UI.Tests/ControlConstructionTest.cs, docs/migration-notes/extensions-user-interface.md
repro: verified
----
# The collection browse dialogs list nothing

## What a user sees

The form designer's property grid opens a small browse dialog for each collection on a node or a D4 language object: the column expressions of an adorn, the constraints, the orders and the keys. Each dialog is a list with **Add**, **Edit** and **Delete** beside it. The list is in details view - the mode that draws rows under column headings - and it has no column headings, so it draws nothing at all. The user sees an empty white box whatever the object holds, and **Edit** and **Delete** act on a selection they cannot see.

Underneath the empty box the four dialogs are in three different states, which the fix stage measured rather than inferred. Only one of them has even loaded its rows, and none of them shows a row the user has just added:

| Dialog | Rows loaded when it opens | Shows a row after **Add** | After **Edit** | After **Delete** |
|---|---|---|---|---|
| `AdornColumnExpressionBrowse` | yes | no | yes | yes |
| `ConstraintsBrowse` | **no** | no | no | yes |
| `OrderDefinitionsBrowse` | **no** | no | yes | yes |
| `KeyDefinitionsBrowse` | **no** | no | no | **no** - and the row it should have removed stays in the list with its `Tag` set to null, so a later **Edit** on it opens an editor over nothing |

So adding the one missing call that the fix ticket named gets *one* of the four dialogs working. The other three would show headings over an empty list.

## Where it comes from

Everything above is one gap in one class: `AbstractCollectionBrowse` in `src/windows/DAE.Client.Controls/Design/Editor.cs` (the base class of all four dialogs) has **no point at which the list is built**. It offers a `protected virtual void InitColumns()` with an empty body, and each of the four subclasses overrides it to add that dialog's headings - but nothing calls it: not the base class, not a subclass, and not Dataphoria, which is the only program that opens these dialogs. And there is no equivalent hook for the rows at all. Three of the subclasses happen to have a private `ExpressionsChanged` / `ConstraintsChanged` / `OrdersChanged` method that rebuilds the list from the collection, each called from a different, incomplete set of places, and `KeyDefinitionsBrowse` has no such method at all. The table above is the shape of sixteen independent call sites - four dialogs opening and twelve button handlers - each of which refreshes or does not by accident.

That is why this is one ticket rather than two: both arms are the same missing thing, and either one alone leaves the dialogs visibly broken.

Measured 2026-12-08, by constructing all four dialogs against the built control library with a two-element collection each and reading their list views. Every one reports `View=Details` and a column count of zero; row counts were 2 for the adorn dialog and 0 for the other three. Calling each `InitColumns` override by hand then produced exactly the headings each override writes, at the widths it writes. This repeats the column-count measurement the fix ticket cited from `ui-dataphoria-dpi-mode`'s review and adds the row counts, which are the new part.

The gap is not a port regression - it is absent in the 2008 source this repository starts from, which is the most likely reason nobody has reported it: these dialogs may simply never be opened.

## What the fix has to do

Give `AbstractCollectionBrowse` the two points it is missing, and route all sixteen sites through them.

**Columns.** End the base `InitializeComponent()` with a call to `InitColumns()`. This is safe where it reads as risky: it is a virtual call out of a base constructor, so it runs before the subclass constructor bodies, but all four overrides touch nothing but `_listView` - which `InitializeComponent` has already created - and integer literals. The widths also come out right: `AutoScaleMode.Dpi` does not reach a `ListView`'s column widths at all (recorded in `docs/architecture/high-resolution.md`, which is why these overrides call `DisplayScale.Dots` by hand), and `DisplayScale` resolves one scale for the whole process from `new Control().DeviceDpi`, which needs no window handle. So there is no double scaling and nothing to defer to a later point in the form's life.

**Rows.** Add `protected virtual void RefreshList()` to `AbstractCollectionBrowse` - a method that rebuilds `_listView`'s items from the collection - and make each of the four subclasses override it and call it from the end of its own constructor and after every Add, Edit and Delete. Population *cannot* move into the base constructor the way `InitColumns` can: the collection each dialog shows is stored in a subclass field that is not assigned until the subclass constructor body runs, which is after the base constructor returns. Calling it from the subclass constructor is also what the one dialog that currently loads its rows already does.

For three of the subclasses this is a rename: `ExpressionsChanged`, `ConstraintsChanged` and `OrdersChanged` become the override, dropping their two parameters, which all three bodies ignore. `KeyDefinitionsBrowse` needs one written; model it on `OrderDefinitionsBrowse`'s, which renders an order as its column names joined with ", " - a key renders the same way without the `desc` suffix, keys having no per-column direction. Each sets the item's `Tag` to the collection element, which is what the Edit and Delete handlers read.

**Keep `RefreshList` virtual, and keep the class concrete.** The instinct here is to make `InitColumns` abstract so the next subclass cannot repeat this, which forces `AbstractCollectionBrowse` itself to be abstract. Do not: it is a public type with a public parameterless constructor, and `ControlConstructionTest` in `tests/UI.Tests` constructs it - it is one of only three forms in that assembly that pass can reach, which that fixture's remarks say in so many words. Making it abstract changes that fixture's recorded set and breaks any direct instantiation outside the repository, for a subclass set that is closed at four, all in this one file. The protection against a fifth subclass forgetting belongs in the test below instead, where it costs no public surface.

**One heading is wrong.** `KeyDefinitionsBrowse.InitColumns` adds a column headed `"Order"` at width 250 - a verbatim copy of `OrderDefinitionsBrowse`'s single column, on a dialog captioned "Key Definitions" that lists keys. Change it to `"Key"`. There is no reference build of 3.1 to check a heading against, so an override's own text is normally the record; this one is a copy of its neighbour's, and a heading reading "Order" over a list of keys is a defect a user would report. Leave the width at 250.

**Do not disturb the scaling baseline.** `ScalingBaselineTest` holds this file's membership and the `AutoScaleMode`-before-`AutoScaleDimensions` order in `InitializeComponent` as source text, because nothing observable at run time separates a working baseline from an inert one. Put the `InitColumns()` call after `ResumeLayout(false)`, not between those two lines.

**Replace the `NOTE:` on `InitColumns`.** Its remarks block currently records that nothing calls the method and names this ticket. Once something does, replace it with the contract: what the two hooks are for, when each is called, and why population cannot move into the base constructor.

## The test

One new fixture in `tests/UI.Tests`, which is both the reproduction and the guard for the class: reflect over every `AbstractCollectionBrowse` subclass in `DAE.Client.Controls`, and for each, construct it over a collection of two elements and assert that the list view is in details view, that its column headings are exactly the ones recorded for that dialog, and that it holds one row per collection element with the expected first-column text. Carry the per-dialog table (constructor collection type, how to fill it, expected headings, expected row text) as a recorded list asserted **both ways** against the subclasses reflection finds, so that a fifth subclass with no entry fails the run rather than being silently skipped - the shape `ControlConstructionTest`'s own recorded lists already use in this project. No server and no UI automation are needed: plain construction shows all of it, which is how the measurement above was taken.

A fixture that creates a control must be `[Apartment(ApartmentState.STA)]`.

The add, edit and delete refresh paths are not covered by this - driving them means opening a modal child editor, which a test run cannot close. State that in the handoff.

## Not covered, and why

Driving the four dialogs on screen is still worth one look, because what an empty details-view list looks like to a user is the part a column count cannot show: start the development environment, open a form designer on a document with an adorn or a table node, select the node, and click the editor button on its `Keys`, `Orders`, `Constraints` or column-expressions property. The automated fixture above covers what a test can see.

## A second, smaller defect met in the same assembly

`MetaDataEditForm.Changed()` in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs` adds its list view's two columns a second time, in the branch that runs when `MetaData` is set to null - the same two columns the form already added when it built the list view. Each set-to-null appends another pair, so the list view grows by two columns each time. It is dormant: `Changed()` is reached only through the public `MetaData` setter and only when the value actually changes, and nothing in the repository sets that property (`MetaDataEditor` assigns a field on a different class). Deleting those two lines is the whole fix; it is in the same assembly and is the same defect class as the arms above, so it belongs here rather than on the board as a two-line ticket of its own. Say in the handoff that the path is dormant and so unobserved.

## Migration note

The change is noticeable to a custom C# extension that derives from `AbstractCollectionBrowse`: a subclass that overrides `InitColumns` now has it called, where before it was a method nothing reached, and the class gains a second `protected virtual` hook that subclasses are expected to override and call. Add a `done` entry to `docs/migration-notes/extensions-user-interface.md` - the page for the controls and the development environment's public surface. The entry on that page about the five Windows Forms classes that now reach `Control.Dispose(bool)` is the same shape of change (a never-reached path now reached) and is the model to follow. The page is well under its 4,000-word cap as of 2026-12-08. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

## TODO

- Call `InitColumns()` at the end of `AbstractCollectionBrowse.InitializeComponent`, after `ResumeLayout(false)`.
- Add `protected virtual void RefreshList()` to `AbstractCollectionBrowse`, leaving the class and both hooks virtual rather than abstract.
- Turn `AdornColumnExpressionBrowse.ExpressionsChanged`, `ConstraintsBrowse.ConstraintsChanged` and `OrderDefinitionsBrowse.OrdersChanged` into `RefreshList` overrides, dropping their two unused parameters.
- Write `KeyDefinitionsBrowse.RefreshList`, modelled on the order dialog's: one row per key, `Tag` set to the `KeyDefinition`, text the key's column names joined with ", ".
- Call `RefreshList()` at the end of each of the four subclass constructors.
- Call `RefreshList()` after every Add, Edit and Delete in all four subclasses - twelve handlers, of which four currently refresh.
- Change `KeyDefinitionsBrowse`'s column heading from "Order" to "Key", leaving the width at 250.
- Replace the `NOTE:` remarks block on `InitColumns` with the contract the two hooks now have.
- Delete the duplicate column add from the null branch of `MetaDataEditForm.Changed()`.
- Add the new `tests/UI.Tests` fixture described above, `[Apartment(ApartmentState.STA)]`, with its per-dialog table asserted both ways.
- Add the `done` entry to `docs/migration-notes/extensions-user-interface.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the new fixture, plus `ControlConstructionTest` and `ScalingBaselineTest`, which record this file's constructible set and its scaling baseline as source text. Name the filter used in the handoff.
