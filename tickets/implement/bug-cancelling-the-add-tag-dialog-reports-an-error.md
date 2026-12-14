description: In the development environment's metadata editor, backing out of the small "add a tag" dialog pops up an error message, as though cancelling were a failure. Nothing is wrong - the user simply decided not to add a tag - so the error should not appear.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs, tests/UI.Tests/MetaDataEditFormTest.cs, docs/migration-notes/extensions-user-interface/design-time-dialogs.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
----
# Cancelling the add-a-tag dialog is reported as an error

## What happens, measured

The metadata editor (`MetaDataEditForm`, in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs`) shows a list of metadata tags with **Add...**, **Edit...** and **Delete** beside it. **Add...** opens `NameValueEdit`, a two-field dialog - a tag name and a tag value - with OK and Cancel.

Cancelling that small dialog raises an error. `MetaDataEditForm.DoButtonAddClick` treats "the user did not press OK" as a failure:

```csharp
nameValueEdit.ShowDialog();
if (nameValueEdit.DialogResult == DialogResult.OK)
{
	Tag tag = new  Tag(nameValueEdit._textBoxName.Text,nameValueEdit._textBoxValue.Text);
	_metaData.Tags.Add(tag);
	Changed();
}
else
	throw new  DesignException(DesignException.Codes.AddTagCancelled);
```

Measured 2026-12-14, in-process, against the shipped code: the Add button is clicked on a shown `MetaDataEditForm`, the `NameValueEdit` it opens is given `DialogResult.Cancel`, and `DoButtonAddClick` throws `DesignException: Add Tag Cancelled.` out of `AdornExpressionDesigner.cs:373`, with the form's tag count still 0. So the tag is correctly not added; the error is the whole of the defect.

This site is live rather than dormant. `MetaDataEditor` - the property-grid editor that opens `MetaDataEditForm` - is named by four `[Editor(...)]` attributes in `src/engine/DAE/Language.D4/Language.cs` (lines 1200, 4163, 4497, 5084), so every `MetaData`-bearing property a derived form's designer shows reaches this dialog.

It has always been so for the Cancel button. It matters more now because the Escape key reaches the same path: `bug-tag-and-metadata-dialogs-ignore-enter-and-escape` (landed) assigned `CancelButton = _buttonCancel`, and `_buttonCancel.DialogResult` is `DialogResult.Cancel`, so Escape - the reflexive way to back out of a small dialog - answers exactly as a click on Cancel does.

## What to change

Drop the `else throw` from `DoButtonAddClick`, leaving the `if` and nothing after it. Cancelling then adds no tag and says nothing, which is what the user asked for.

Verified: with those two lines removed, the reproduction below passes and the OK path still adds the tag with its name and value intact.

`DesignException.Codes.AddTagCancelled` (128100) and its message in `src/windows/DAE.Client.Controls/Design/DesignException.resx` **stay defined**. Error codes are a compatibility surface here, and the second site below keeps using the code.

### Source hygiene at the site

`AdornExpressionDesigner.cs` has no byte-order mark, CRLF endings throughout and tab indentation. The two lines to remove are `else` at four tabs and the `throw` at five tabs, and the `throw` line carries a **trailing tab** after the semicolon. Remove both lines whole; change nothing else in the file beyond the `NOTE:` below.

## The other site: leave the throw, and say why at the site

`TagCollectionEditor.CreateInstance`, at the top of the same file, throws the same exception when its `NameValueEdit` is not accepted. Two things were measured about it, and together they say leave it alone:

- **It is unreachable from the product.** `TagCollectionEditor` is named nowhere in `src/` or `libraries/` except its own declaration and an unassigned `MetaDataEditForm._tagCollectionEditor` field. No `[Editor(...)]` attribute selects it. Only a custom C# extension that registers it itself can reach the throw.
- **Returning nothing is not available, and throwing is not a quiet abort either.** The framework's caller is `CollectionEditor.CollectionEditorCollectionForm.CreateAndAddInstance`; read by reflection on .NET 10 it has exactly one exception-handling clause, a `catch (System.Exception)`, and the sibling `CollectionForm.DisplayError` is what that kind of catch exists for. So an exception out of `CreateInstance` produces an error dialog of the framework's own - the same symptom in a different box - while returning `null` would hand `GetItems` a null and add an empty row to the collection. There is no third answer that aborts the add silently.

So the throw stays, and the decision gets recorded where the next reviewer will meet it, as an accepted tradeoff at the site:

```csharp
// NOTE: accepted tradeoff - cancelling here keeps raising AddTagCancelled, unlike MetaDataEditForm.DoButtonAddClick
// below, which stopped. The framework's CollectionEditorCollectionForm.CreateAndAddInstance catches whatever
// CreateInstance throws and shows it, and returning null would add an empty row instead, so no return value aborts
// the add quietly; nothing in the product registers TagCollectionEditor, so no user reaches this. Revisit if an
// [Editor(typeof(TagCollectionEditor))] is ever added.
```

Place it immediately above the `else` of `CreateInstance`, matching the file's tabs and CRLF. Word it as you like; it has to say what was declined, why, and the revisit condition.

## The reproduction

The reproduction belongs in `tests/UI.Tests/MetaDataEditFormTest.cs`, which is already the `MetaDataEditForm` fixture and already `[Apartment(ApartmentState.STA)]`. That file has a byte-order mark; keep it.

The mechanic worth not rediscovering: `DoButtonAddClick` opens a *modal* dialog, so the dismissal has to come from inside the modal loop. Queue it with `form.BeginInvoke` **before** clicking Add and do not pump messages in between - the posted delegate then sits in the queue until `ShowDialog` starts pumping, and runs with the dialog open. `_buttonAdd` is a public field, so the case drives the real button and the real handler rather than a subclass; the Add button is clickable because the constructor's `Changed()` call enables the group box it sits in whenever it is built over a non-null `MetaData`.

This code was run against the shipped source and against the fix, and is handed over verified - the cancel case fails today with `DesignException: Add Tag Cancelled.` and passes with the two lines gone, and the accept case passes either way. Adapt the naming and the comments to the file; the behaviour and the harness are the part that was measured.

```csharp
[Test]
public void CancellingTheAddDialogAddsNoTagAndRaisesNoError()
{
	MetaDataEditForm form = new MetaDataEditForm(new MetaData());
	try
	{
		ControlConstruction.MoveOffscreen(form);
		form.Show();
		Application.DoEvents();

		// Queued now, pumped by the modal loop the Add button's handler starts below: this is the Cancel the user presses.
		_dismissed = null;
		form.BeginInvoke(new Action(() => AnswerTheAddDialog(form, DialogResult.Cancel, 20)));

		Assert.DoesNotThrow(() => form._buttonAdd.PerformClick(), "cancelling the add dialog raised an error");
		Assert.That(_dismissed, Is.EqualTo("answered"), "the add dialog was never reached");
		Assert.That(form.MetaData.Tags.Count, Is.EqualTo(0), "cancelling added a tag");
	}
	finally
	{
		if (!form.IsDisposed)
			form.Dispose();
	}
}

[Test]
public void AcceptingTheAddDialogAddsTheTag()
{
	MetaDataEditForm form = new MetaDataEditForm(new MetaData());
	try
	{
		ControlConstruction.MoveOffscreen(form);
		form.Show();
		Application.DoEvents();

		_dismissed = null;
		form.BeginInvoke(new Action(() => AnswerTheAddDialog(form, DialogResult.OK, 20)));
		form._buttonAdd.PerformClick();

		Assert.That(_dismissed, Is.EqualTo("answered"), "the add dialog was never reached");
		Assert.That(form.MetaData.Tags.Count, Is.EqualTo(1), "accepting added no tag");
		Assert.That(form.MetaData.Tags[0].Name, Is.EqualTo("Alpha"));
		Assert.That(form.MetaData.Tags[0].Value, Is.EqualTo("Beta"));
	}
	finally
	{
		if (!form.IsDisposed)
			form.Dispose();
	}
}

private string _dismissed;

/// <summary>
/// Answers the open add dialog the way a user does, from inside the modal loop. Re-posts itself while the dialog is
/// not up yet rather than pumping messages, which would run this before the dialog exists.
/// </summary>
private void AnswerTheAddDialog(Form owner, DialogResult answer, int attemptsLeft)
{
	List<Form> open = new List<Form>();
	foreach (Form each in Application.OpenForms)
		open.Add(each);
	foreach (Form each in open)
	{
		NameValueEdit dialog = each as NameValueEdit;
		if (dialog != null)
		{
			if (answer == DialogResult.OK)
			{
				dialog._textBoxName.Text = "Alpha";
				dialog._textBoxValue.Text = "Beta";
			}
			_dismissed = "answered";
			dialog.DialogResult = answer;
			return;
		}
	}
	if (attemptsLeft > 0)
		owner.BeginInvoke(new Action(() => AnswerTheAddDialog(owner, answer, attemptsLeft - 1)));
	else
		_dismissed = "the add dialog never appeared";
}
```

Two honest notes on these cases. The cancel case is the reproduction; the accept case is a guard that passes before and after, and it earns its place only because without it the fix could be mistaken for deleting the whole handler body. The dialog is answered by setting `DialogResult` rather than by pressing Escape, because `DialogKeyTest` already pins "Escape on `NameValueEdit` answers `Cancel`" - repeating the keystroke here would test that twice and this once.

`ControlConstruction` is `internal static` in the same test assembly, so it needs no new reference; the file will want `System.Collections.Generic` and `System.Windows.Forms` added to its usings.

## Migration note

An extension that derives from `MetaDataEditForm`, overrides `DoButtonAddClick`, or watches for error code 128100 could notice. Add one entry to `docs/migration-notes/extensions-user-interface/design-time-dialogs.md` - the page that already carries the other `MetaDataEditForm` and `NameValueEdit` entries - in the same commit as the code change. It measured 916 words of its 4,000 on 2026-12-14, so there is room.

The entry should say: cancelling the metadata editor's **Add...** dialog no longer raises `DesignException` 128100; the tag was never added either way, and the code and its message stay defined because `TagCollectionEditor.CreateInstance` still raises it when the collection editor the property grid opens over a tag collection directly is cancelled. A `Look for` cell of `` `MetaDataEditForm`, `DoButtonAddClick`, `AddTagCancelled`, `128100` `` fits the page's rules - these are the strings an extension's own source would hold.

Then add the `tools/docs-migration-notes/pages.tsv` line: run `python tools/docs-migration-notes/check_notes.py`, copy the key out of the "no line assigns it a page" finding, add the row, and run the checker again. Run `python tools/docs-size-check/check_size.py` as well.

## Tests to run

Targeted only, per the project rules for an implement stage:

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests/UI.Tests.csproj --filter "FullyQualifiedName~MetaDataEditFormTest|FullyQualifiedName~DialogKeyTest|FullyQualifiedName~ControlConstructionTest"
```

`MetaDataEditFormTest` is the new work, `DialogKeyTest` and `ControlConstructionTest` are the existing cases over the same two dialogs. Name the filter you used in the handoff. No part command and no whole test project: this change touches two statements in one design-time dialog.

## TODO

- Remove the `else throw new DesignException(DesignException.Codes.AddTagCancelled);` from `MetaDataEditForm.DoButtonAddClick` in `src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs`, preserving the file's tabs, CRLF endings and absent byte-order mark.
- Add the accepted-tradeoff `NOTE:` above the `else` in `TagCollectionEditor.CreateInstance` in the same file, saying what was declined, why, and the revisit condition.
- Add the two cases above to `tests/UI.Tests/MetaDataEditFormTest.cs`, with the usings they need, keeping that file's byte-order mark.
- Add the migration-note entry to `docs/migration-notes/extensions-user-interface/design-time-dialogs.md`.
- Add the matching `tools/docs-migration-notes/pages.tsv` line and run `python tools/docs-migration-notes/check_notes.py` until it is clean; run `python tools/docs-size-check/check_size.py`.
- Build, then run the targeted filter above; report what was run and anything left open.
