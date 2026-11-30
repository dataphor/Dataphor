description: Four small dialogs in the form designer, the ones for picking the columns of a key or an order and for listing constraints, show an empty list instead of what they are meant to be listing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/Editor.cs
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Four rarely-opened design-time dialogs, broken this way since the 2008 source import, and adding the missing call changes what four public dialogs look like without anyone being able to check the result against a working version - a maintainer may reasonably want it driven by hand first, or leave it alone until someone complains.
----
# The collection browse dialogs list nothing

## What a user sees

The form designer's property grid opens a small browse dialog for each collection on a node or a D4 language object: the column expressions of an adorn, the constraints, the orders and the keys. Each dialog is a list with **Add**, **Edit** and **Delete** beside it. The list is in details view - the mode that draws rows under column headings - and it has no column headings, so it draws nothing at all. The rows are there (the dialog loads them), but there is nowhere for them to appear, so the user sees an empty white box whatever the object holds, and **Edit** and **Delete** act on a selection they cannot see.

## Why

`AbstractCollectionBrowse` in `src/windows/DAE.Client.Controls/Design/Editor.cs` declares `protected virtual void InitColumns()` with an empty body, and its four subclasses - `AdornColumnExpressionBrowse`, `ConstraintsBrowse`, `OrderDefinitionsBrowse` and `KeyDefinitionsBrowse` - each override it to add the headings that dialog needs. **Nothing calls it.** Not the base class, not any subclass, not the editors that open these dialogs, and nothing anywhere else in the repository: searched the whole tree for the name on 2026-11-30 and the only occurrences are the one declaration and the four overrides.

So the single site that has to change is the missing call. The natural place is the end of `AbstractCollectionBrowse.InitializeComponent`, after the list view exists, or the end of its constructor; the four overrides touch nothing but `_listView`, so either order is safe.

This is not a port regression. The call is absent in the 2008 source this repository starts from, so these dialogs have presumably looked like this for their whole life, which is the most likely reason nobody has reported it - they may simply never be opened.

**`repro: verified`.** Found by reading the code while `ui-dataphoria-dpi-mode` was converting these dialogs' scaling, and recorded as a `NOTE:` on `InitColumns` naming this ticket. That ticket's review then constructed all four dialogs against the built control library and read their list views: **every one reports a column count of zero**, measured 2026-11-30, at an ordinary display scaling and at 200 %. It is still worth one look on screen, because what an empty details-view list looks like to a user is the part a column count cannot show: start the development environment, open a form designer on a document with an adorn or a table node, select the node, and click the editor button on its `Keys`, `Orders`, `Constraints` or column-expressions property.

## What "fixed" means

Each of the four dialogs shows its own columns and the rows under them. Worth settling at the same time, because the answer may be that less code is better:

- The column widths each override writes (100, 110, 180, 120, 250) are design dot counts and already go through `DisplayScale.Dots`, so they scale with the display once the call exists.
- `AbstractCollectionBrowse` has no abstract member and its base `InitColumns` does nothing, so a subclass that forgets to override it still shows nothing. If the call is added, consider making the method abstract, or making the base class abstract, so that the next subclass cannot repeat this.
- Driving the four dialogs by hand is the only way to see the result; there is no reference build of 3.1 to compare against, so what each dialog *should* show is what its own override says.
