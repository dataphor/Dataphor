description: In the development environment's metadata editor, backing out of the small "add a tag" dialog pops up an error message, as though cancelling were a failure. Nothing is wrong - the user simply decided not to add a tag - so the error should not appear.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs
repro: static
severity: cosmetic
likelihood: normal-use
tradeoffs: It is design-time only, in a dialog that only the development environment's property grid opens, and the error box is harmless - the tag is correctly not added either way. The fix also changes behaviour a custom C# extension could be catching, so it owes a migration-note entry, which is more ceremony than a maintainer may think the annoyance is worth.
----
# Cancelling the add-a-tag dialog is reported as an error

## What happens

The metadata editor (`MetaDataEditForm`) shows a list of metadata tags with **Add...**, **Edit...** and **Delete** beside it. **Add...** opens a small two-field dialog - a tag name and a tag value - with OK and Cancel.

Choosing **Cancel** on that small dialog, rather than OK, raises an error: `DoButtonAddClick` treats "the user did not press OK" as a failure and throws `DesignException` 128100, *Add tag cancelled*. The user, who did nothing wrong, is shown an error message about the thing they just deliberately chose. The tag is correctly not added - the only effect is the error.

This has always been so for the Cancel button. It matters more now because the Escape key reaches the same path: `bug-tag-and-metadata-dialogs-ignore-enter-and-escape` gave that dialog a cancel button that Escape means, and Escape is the reflexive way to back out of a small dialog, so the error is now a keystroke away rather than a deliberate mouse click away.

## What should happen

Cancelling the add dialog should add no tag and say nothing. That is one `else throw` to drop, at `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs` in `MetaDataEditForm.DoButtonAddClick`.

## The other site, which is not the same question

The same error is thrown from `TagCollectionEditor.CreateInstance` in the same file, which is the editor the Visual Studio-style property grid uses for a tag collection directly. There the throw may be load-bearing: the framework's collection editor adds whatever `CreateInstance` returns, so returning nothing is not available and throwing is how the framework is told to abort the add. Whoever takes this should decide that site separately and say which way they went; it is not obviously fixable the same way, and leaving it alone is a defensible answer.

## Scope note

`DesignException.Codes.AddTagCancelled` stays defined either way - error codes are a compatibility surface here, and the second site above may keep using it. What changes is that one dialog no longer raises it. A custom C# extension that derives from `MetaDataEditForm` or watches for that error code could notice, so the change owes an entry on `docs/migration-notes/extensions-user-interface/design-time-dialogs.md`.

## How to confirm

Not run by hand. Open `artifacts/layout/debug/bin/Dataphoria.exe`, open a derived form in the form designer, select a node and open the metadata editor from the property grid, press **Add...**, then press Escape (or click Cancel). The expected present-day result is an error dialog reading *Add tag cancelled*.
