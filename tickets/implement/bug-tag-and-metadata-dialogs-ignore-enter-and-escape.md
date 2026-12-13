description: Eight small dialogs the form designer opens do not react to the Enter or Escape key, so a user has to reach for the mouse to accept or cancel them even though each carries an OK and a Cancel button. Give each of them the two lines Windows needs, and a test that presses the keys.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, src/windows/DAE.Client.Controls/Design/Editor.cs, src/windows/DAE.Client.Controls/Design/MultiLineEditForm.cs, tests/UI.Tests/DialogKeyTest.cs, docs/migration-notes/extensions-user-interface.md
repro: verified
----
# The design-time dialogs with an OK and a Cancel button answer neither Enter nor Escape

Eight dialogs in `src/windows/DAE.Client.Controls/Design/` carry an OK button and a Cancel button, each with its `DialogResult` set, and none of them tells Windows Forms which button the Enter key and the Escape key mean. Windows Forms reads exactly two properties for that - `Form.AcceptButton` and `Form.CancelButton` - so in all eight dialogs both keys do nothing whatsoever: a user who has typed a tag name and value has to leave the keyboard to accept, and a user who opened a dialog by mistake has to find Cancel with the mouse.

Each dialog needs the same two statements, which four of their neighbours in the same assembly already have (`MultiLineEditForm`, `PasswordEdit`, `DBFileForm` and the configuration utility's `ConfigForm`).

## What was measured

Measured 2026-12-13 against a Debug build of `Alphora.Dataphor.DAE.Client.Controls`, with a throwaway console program that constructed each dialog, created its window handle, and pressed a key down the same path a dialog's message loop takes (`Control.ProcessDialogKey`, which is the method Windows Forms itself calls for Enter and Escape; it is protected, so the program reached it by reflection). The program is gone with the session that wrote it - the test described below is the lasting version of it.

As the dialogs stand, the key is **not handled at all** - `ProcessDialogKey` answers false and `DialogResult` stays `None`. The two neighbours that assign the pair answer true for both keys. With `AcceptButton` and `CancelButton` assigned from outside the library (both are public properties, and the two forms' buttons are public fields), on a form actually on screen:

| Dialog | Enter | Escape |
|---|---|---|
| `NameValueEdit` as it stands | nothing - not handled, `DialogResult` stays `None` | nothing - not handled |
| `NameValueEdit` with the pair assigned | handled, `DialogResult` = `OK`, dialog closes | handled, `DialogResult` = `Cancel`, dialog closes |
| `MetaDataEditForm` as it stands | nothing | nothing |
| `MetaDataEditForm` with the pair assigned | handled, `DialogResult` = `OK` | handled, `DialogResult` = `Cancel` |
| `MultiLineEditForm` (assigns the pair already) | handled, `DialogResult` = `OK` | handled, `DialogResult` = `Cancel` |

The same thing measured the way a user meets it - a name typed into the tag editor's first text box, the text box holding the focus, then the key handed to the focused control through `Control.PreProcessMessage` with a `WM_KEYDOWN`:

| | pre-processed | result |
|---|---|---|
| `NameValueEdit` as it stands, Enter | false | nothing happens |
| `NameValueEdit` as it stands, Escape | false | nothing happens |
| with the pair assigned, Enter | true | `DialogResult` = `OK`, dialog closed |
| with the pair assigned, Escape | true | `DialogResult` = `Cancel`, dialog closed |

So a single-line text box does not swallow either key - it is the form having designated no button that makes the keystroke inert - and the two assignments are the whole fix.

## Which dialogs, and which are deliberately not in this

The fix ticket asked whoever closed it to check the dialogs in `Design/Editor.cs` as well. Checked, by constructing every form in the folder and reading its buttons:

| Form | File | OK/Cancel pair | Designates them today |
|---|---|---|---|
| `NameValueEdit` (the tag editor) | `AdornExpressionDesigner.cs` | yes | no |
| `MetaDataEditForm` (the metadata editor) | `AdornExpressionDesigner.cs` | yes | no |
| `AdornColumnExpressionEdit` (`internal`) | `Editor.cs` | yes | no |
| `ConstraintEdit` | `Editor.cs` | yes | no |
| `OrderColumnDefinitionEdit` | `Editor.cs` | yes | no |
| `OrderDefinitionEdit` | `Editor.cs` | yes | no |
| `KeyColumnDefinitionEdit` | `Editor.cs` | yes | no |
| `KeyDefinitionEdit` | `Editor.cs` | yes | no |
| `AbstractCollectionBrowse` and its four browse subclasses | `Editor.cs` | **no button carries a `DialogResult`** | n/a |
| `DefaultDefinitionEditForm` | `Editor.cs` | **no button carries a `DialogResult`** | n/a |
| `MultiLineEditForm`, `PasswordEdit` | their own files | yes | **yes** |

Two corrections to the fix ticket, which read the code rather than running it. The `Editor.cs` dialogs *do* set `DialogResult` on their buttons, exactly as the two subject forms do - what they also do is call `Close()` from a `Click` handler, which is harmless and unrelated. And "the eight dialogs in `Editor.cs`" is eight forms, of which six have an OK/Cancel pair; the other two have none.

The browse dialogs and `DefaultDefinitionEditForm` are **out of scope on purpose**, not overlooked. They have no OK and no Cancel because they are not accept-or-discard dialogs: each edits the collection or the definition it was handed in place and is closed by its title-bar close box, and the caller reads the object back rather than a `DialogResult`. Giving them a `CancelButton` would mean inventing a button (or an invisible one, as `DBFileForm` does for its accept button) and deciding what cancelling means for an edit already applied - a design change, not two statements. Escape not closing them is the small remaining gap, and it belongs to whoever revisits that design.

## Why all eight rather than the two the fix ticket named

One site, one mechanism, one two-line change, verified identically in every one of them; a test that covers the eight costs the same as a test that covers two. Fixing two and leaving six would also leave the folder inconsistent in a way the next reader has to re-measure to understand.

The widening is the one judgement in this ticket, so it is said plainly for whoever reviews it: it changes the keyboard behaviour of six more published forms than the fix ticket asked for. If a maintainer wants it narrowed back to the tag editor and the metadata editor, that is dropping six two-line edits and six cases from the test - no other part of the work changes.

Pressing Enter becomes exactly equivalent to clicking OK, including the validation: the `Editor.cs` dialogs override `OnClosing` and throw a `DesignException` for a missing column name, expression or constraint name whenever `DialogResult` is `OK`, and that path is reached by Enter the same way it is reached by a click. Nothing new can go wrong there; what changes is that a user can now get there with a keystroke, which is what an accept button is for.

## What the change is, per file

- `Design/AdornExpressionDesigner.cs` - both forms build their buttons near the *end* of the constructor, so the two assignments go after the `Click` hook-ups and before `ResumeLayout(false)`, where the buttons exist. `NameValueEdit` uses `_buttonOK`/`_buttonCancel`; `MetaDataEditForm` uses the same names.
- `Design/Editor.cs` - the six forms build their buttons at the top of `InitializeComponent`, so the pair goes in each form's own section near the end, beside the `AutoScaleMode`/`AutoScaleDimensions`/`ClientSize` lines, which is where `MultiLineEditForm` and `PasswordEdit` put theirs. Each uses `btnOK`/`btnCancel`.
- Source hygiene: both files are CRLF, tab-indented and carry **no** byte-order mark; the `Editor.cs` designer regions are tab-indented like the rest of that file. Keep each file as it is - no reformatting, no re-encoding.
- Nothing else about any dialog moves. No geometry, no tab order, no new controls. Assigning `AcceptButton` does give the OK button the default-button border, which is the standard look for a dialog that has one.

## The test

A new fixture, `tests/UI.Tests/DialogKeyTest.cs` - byte-order mark, CRLF and tabs, like its neighbours there - with one case per dialog, asserting the behaviour rather than the property: show the form, hand the form the key the way the message loop does, and assert `DialogResult`.

```csharp
[TestFixture]
[Apartment(ApartmentState.STA)]
public class DialogKeyTest
{
	private static IEnumerable<TestCaseData> Dialogs()
	{
		yield return new TestCaseData((Func<Form>)(() => new NameValueEdit())).SetName("NameValueEdit");
		yield return new TestCaseData((Func<Form>)(() => new MetaDataEditForm(new MetaData()))).SetName("MetaDataEditForm");
		yield return new TestCaseData((Func<Form>)(() => new ConstraintEdit(new ConstraintDefinition()))).SetName("ConstraintEdit");
		// ... OrderColumnDefinitionEdit, OrderDefinitionEdit, KeyColumnDefinitionEdit, KeyDefinitionEdit,
		// and AdornColumnExpressionEdit, which is internal and so is reached by name:
		//   Type type = typeof(NameValueEdit).Assembly.GetType("Alphora.Dataphor.DAE.Client.Controls.Design.AdornColumnExpressionEdit");
		//   (Form)Activator.CreateInstance(type, new object[] { new AdornColumnExpression() })
	}

	[TestCaseSource(nameof(Dialogs))]
	public void EnterAcceptsTheDialog(Func<Form> construct) { ... Assert DialogResult.OK ... }

	[TestCaseSource(nameof(Dialogs))]
	public void EscapeCancelsTheDialog(Func<Form> construct) { ... Assert DialogResult.Cancel ... }
}
```

Four things the implementation has to get right, each learned from the measurement:

- **The form has to be on screen.** `Button.PerformClick` does nothing unless the button can be selected, which needs the form visible, so a form that has only had its handle created reports the key as handled and leaves `DialogResult` at `None`. `form.Show()` then `Application.DoEvents()` is enough; `AttachedDataViewTest` and `CalendarPopupGeometryTest` in the same assembly already show forms, so this is not new ground for the fixture set.
- **Not `ShowDialog`.** A modal dialog blocks the test thread. Showing the form and pressing the key reaches the same `ProcessDialogKey` the modal loop would.
- **The form disposes itself.** Each OK and Cancel handler calls `Close()`, which on a non-modal form disposes it - so read `DialogResult` from the variable (which still answers correctly afterwards) and guard the clean-up with `if (!form.IsDisposed)` rather than a bare `using`. In the product nothing changes here: these dialogs are opened modally, where `Close()` does not dispose, and the callers that read `_textBoxName.Text` after `ShowDialog` returns keep working.
- **Reaching `ProcessDialogKey`** needs reflection (`typeof(Control).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)`), or the fuller path through `form.PreProcessMessage` with a `WM_KEYDOWN` message built by `Message.Create`. Either is faithful; the second also shows that the focused text box does not swallow the key, which is the thing a reader is most likely to doubt. Say in the fixture's remarks which one was chosen and why.

Put a `NOTE:` in the fixture's remarks saying that the case list is hand-maintained - a ninth dialog with an OK/Cancel pair added to this folder will not appear here by itself - and that if that list ever goes stale, the generalising move is a construction-driven sweep in the style of `ControlConstruction` rather than a longer list. No sweep now: eight cases that say what they cover are easier to read than machinery that infers them.

## The migration note

A behaviour change in published public forms, so it owes an entry on `docs/migration-notes/extensions-user-interface.md` - the page that owns the controls and the development environment's public surface. The reader it serves is a custom C# extension deriving from one of these forms; no application, form document or deployment can notice.

The `Look for` cell should name the form types an extension would contain: `` `NameValueEdit` ``, `` `MetaDataEditForm` ``, `` `ConstraintEdit` ``, `` `KeyDefinitionEdit` `` (three or four terms is the norm there - do not list all eight).

**The page is nearly full.** Measured 2026-12-13 it is 3,889 words against the 4,000-word cap that `python tools/docs-size-check/check_size.py` enforces, so an entry of normal length will not fit and the page needs the documented split instead of a shortened entry (`tools/docs-migration-notes/README.md` has the method and the three pages it was used on in December 2026). The seam that fits: move the three entries about the design-time dialogs a property grid opens - *The order and key definition editors open again*, *The four collection browse dialogs show what they are listing*, and the `MetaDataEditForm` tag-list-columns entry, 504 words between them - to a child page `docs/migration-notes/extensions-user-interface/design-time-dialogs.md`, and put the new entry there with them. A split carries obligations: rewrite any link inside a moved entry for the child's folder, link the child from `docs/migration-notes.md` and from `docs/README.md` (both already list the folder's other two children), and move those entries' lines in `tools/docs-migration-notes/pages.tsv`, re-keying any whose text the link rewrite changed. Re-measure before planning against the figures above.

Then `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` both have to come back clean.

## TODO

- Assign `AcceptButton` and `CancelButton` in `NameValueEdit` and `MetaDataEditForm` (`Design/AdornExpressionDesigner.cs`), after the `Click` hook-ups and before `ResumeLayout(false)`.
- Assign the same pair in the six `Design/Editor.cs` dialogs that have an OK/Cancel pair: `AdornColumnExpressionEdit`, `ConstraintEdit`, `OrderColumnDefinitionEdit`, `OrderDefinitionEdit`, `KeyColumnDefinitionEdit`, `KeyDefinitionEdit` - in each form's own section of `InitializeComponent`, beside its scaling and `ClientSize` lines.
- Leave `AbstractCollectionBrowse`, its four browse subclasses and `DefaultDefinitionEditForm` alone, for the reason given above.
- Add `tests/UI.Tests/DialogKeyTest.cs`: the eight dialogs, Enter and Escape, asserted on a shown form, with the four mechanics above and the `NOTE:` about the hand-maintained case list.
- Add the migration-note entry on `docs/migration-notes/extensions-user-interface.md`, splitting the page as described if the entry puts it over 4,000 words; run `check_notes.py` and `check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set with a filter naming only what this touches: the new `DialogKeyTest` plus `MetaDataEditFormTest`, `ControlConstructionTest`, `CollectionBrowseListTest` and `ScalingBaselineTest`, which are the existing fixtures that construct or read these two files. Name the filter used in the handoff.
