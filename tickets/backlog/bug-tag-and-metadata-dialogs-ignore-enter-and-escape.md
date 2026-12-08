description: Two small dialogs the form designer opens do not react to the Enter or Escape key, so a user has to reach for the mouse to accept or cancel them even though both carry an OK and a Cancel button.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs
repro: static
severity: cosmetic
likelihood: normal-use
tradeoffs: It changes the keyboard behaviour of two forms that have been published for years and that a custom extension could derive from, and the cost of living with it is one mouse click - a maintainer could reasonably call a deliberate behaviour change to a shipped form a worse trade than the inconvenience.
----
# The tag editor and the metadata editor answer neither Enter nor Escape

## What is wrong

`NameValueEdit` (the tag editor) and `MetaDataEditForm` (the metadata editor) are the two dialogs in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs`. Both are opened with `ShowDialog`, and both give their OK and Cancel buttons a `DialogResult`, so clicking either button closes the dialog with the right answer.

Neither form sets `AcceptButton` or `CancelButton`. Those two properties are what Windows Forms consults when a modal dialog is given the Enter or the Escape key, so in these dialogs **both keys do nothing at all**: a user who has just typed a tag name and value has to leave the keyboard to accept the dialog, and a user who opened it by mistake cannot dismiss it without finding the Cancel button.

Both are two statements away from working, and both of their immediate neighbours in the same folder already have them: `MultiLineEditForm` and `PasswordEdit` each assign the pair in their designer regions, as does `DBFileForm` elsewhere in the same assembly. So this is an inconsistency within one folder rather than a convention the folder holds.

Whoever closes it should check the eight dialogs in `Design/Editor.cs` the same way; those set their `DialogResult` from handlers rather than on the buttons, so whether they answer the two keys has not been established here.

## Why it was left

`bug-design-dialog-sized-by-its-outer-size` fixed the geometry of these two dialogs and found this while measuring them. It stayed out of that ticket because it changes what the keyboard does in a published form rather than where the form's contents are drawn, and because the geometry fix had already made both buttons reachable with the mouse - before it, the metadata editor's buttons sat below the bottom of the dialog, so the keyboard gap was the smaller of two problems.

## What a fix has to satisfy

- Enter accepts each dialog and Escape cancels it, with the same results clicking the buttons already produces.
- Nothing else about either dialog moves - this is two property assignments per form, not a re-layout.
- A behaviour change to a published form, so `docs/migration-notes/` gains an entry under the page that owns user-interface behaviour, naming the two form types a custom extension would contain if it derives from them.
