/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls.Design;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The metadata editor: its tag list keeps the two columns it was built with when its metadata is cleared, and its
	/// Add button adds a tag when the dialog is accepted and does nothing at all when it is not.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class MetaDataEditFormTest
	{
		/// <summary>
		/// The reproduction of the second defect <c>bug-collection-browse-dialogs-show-no-columns</c> fixed: the branch of
		/// <c>MetaDataEditForm.Changed()</c> that runs when <c>MetaData</c> is set to null re-added the "Name" and "Value"
		/// columns the constructor had already built, so the list grew by two columns per clear. The path is dormant -
		/// nothing in the product sets that property, which is why no user has seen it - so this case is the only thing
		/// that would notice the two lines coming back.
		/// </summary>
		[Test]
		public void ClearingTheMetaDataLeavesTheTagListTwoColumns()
		{
			using (MetaDataEditForm form = new MetaDataEditForm(new MetaData()))
			{
				Assert.That(form._listView.Columns.Count, Is.EqualTo(2), "the Name and Value columns the constructor builds");
				form.MetaData = null;
				Assert.That(form._listView.Columns.Count, Is.EqualTo(2), "still two columns after the list has been cleared");
			}
		}

		/// <summary>
		/// The reproduction of <c>bug-cancelling-the-add-tag-dialog-reports-an-error</c>: <c>DoButtonAddClick</c> raised
		/// <c>DesignException.Codes.AddTagCancelled</c> whenever the add dialog was not accepted, so backing out of it -
		/// by Cancel or, since the dialogs gained an Escape key, by Escape - popped an error box over a user who had
		/// simply changed their mind.
		/// </summary>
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
				_answered = false;
				form.BeginInvoke(new Action(() => AnswerTheAddDialog(form, DialogResult.Cancel, 20)));

				Assert.DoesNotThrow(() => form._buttonAdd.PerformClick(), "cancelling the add dialog raised an error");
				Assert.That(_answered, Is.True, "the add dialog never opened, so nothing was cancelled");
				Assert.That(form.MetaData.Tags.Count, Is.EqualTo(0), "cancelling added a tag");
			}
			finally
			{
				if (!form.IsDisposed)
					form.Dispose();
			}
		}

		/// <summary>
		/// A guard beside the case above: the fix removes two statements from the same handler, and without this nothing
		/// would notice if the accepting half of it went with them.
		/// </summary>
		[Test]
		public void AcceptingTheAddDialogAddsTheTag()
		{
			MetaDataEditForm form = new MetaDataEditForm(new MetaData());
			try
			{
				ControlConstruction.MoveOffscreen(form);
				form.Show();
				Application.DoEvents();

				_answered = false;
				form.BeginInvoke(new Action(() => AnswerTheAddDialog(form, DialogResult.OK, 20)));
				form._buttonAdd.PerformClick();

				Assert.That(_answered, Is.True, "the add dialog never opened, so nothing was accepted");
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

		/// <summary>Whether <see cref="AnswerTheAddDialog" /> found a dialog to answer; false means none ever opened.</summary>
		private bool _answered;

		/// <summary>
		/// Answers the open add dialog the way a user does, from inside the modal loop. Re-posts itself while the dialog is
		/// not up yet rather than pumping messages, which would run this before the dialog exists. The answer is given by
		/// setting <c>DialogResult</c> rather than by a keystroke because <c>DialogKeyTest</c> already pins that Escape on
		/// <c>NameValueEdit</c> answers Cancel. Sets <see cref="_answered" /> so a case can tell a clean answer from a
		/// dialog that never opened.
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
					_answered = true;
					dialog.DialogResult = answer;
					return;
				}
			}
			if (attemptsLeft > 0)
				owner.BeginInvoke(new Action(() => AnswerTheAddDialog(owner, answer, attemptsLeft - 1)));
		}
	}
}
