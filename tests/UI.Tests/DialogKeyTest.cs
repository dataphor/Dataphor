/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls.Design;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The eight design-time dialogs with an OK and a Cancel button answer the keyboard: Enter accepts the dialog and
	/// Escape cancels it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the reproduction of <c>bug-tag-and-metadata-dialogs-ignore-enter-and-escape</c>. Windows Forms reads
	/// exactly two properties to decide what those two keys mean - <c>Form.AcceptButton</c> and
	/// <c>Form.CancelButton</c> - and none of these eight assigned either, so both keys did nothing at all in all
	/// eight: a user who had typed a tag name and value had to leave the keyboard to accept it. Measured against the
	/// shipped code, every case below reported the key as not handled and left <c>DialogResult</c> at <c>None</c>.
	/// </para>
	/// <para>
	/// What is asserted is the behaviour rather than the two properties: the dialog is shown, the key is handed to the
	/// focused control the way a message loop hands it over - <see cref="Control.PreProcessMessage"/> with a
	/// <c>WM_KEYDOWN</c> - and the dialog's own result is read back. Going through the focused control is what also
	/// shows the thing a reader is most likely to doubt, that a single-line text box does not swallow either key.
	/// </para>
	/// <para>
	/// Four mechanics, each learned from measuring this: the dialog has to be <em>shown</em>, because
	/// <c>Button.PerformClick</c> does nothing while the button cannot be selected and a form that has only had its
	/// handle created therefore reports the key as handled and leaves the result at <c>None</c>; it is not shown with
	/// <c>ShowDialog</c>, which would block this thread for as long as the run lasts; each dialog's OK and Cancel
	/// handler calls <c>Close()</c>, which on a form shown this way <em>disposes</em> it, so the result is read
	/// straight afterwards and the clean-up is guarded rather than left to a <c>using</c>; and each dialog is
	/// constructed over a value its own <c>OnClosing</c> validation accepts, because Enter reaches that validation
	/// exactly as a click on OK does.
	/// </para>
	/// <para>
	/// Each of the eight opens with the focus on a text box, a list or a radio button, never on a button, which the
	/// failure message names so that a surprise here can be read off a run. That is load-bearing rather than
	/// incidental: Windows Forms makes a <em>focused</em> button the default one, so Enter clicks the button that has
	/// the focus rather than the accept button - measured 2026-12-13 on <c>NameValueEdit</c> with the focus put on
	/// Cancel, where Enter answered <c>Cancel</c>. A dialog added here whose first tab stop is a button would
	/// therefore fail the Enter case while behaving exactly as Windows should; press the key on a control that is not
	/// a button in that case.
	/// </para>
	/// <para>
	/// NOTE: the case list below is hand-maintained - a ninth dialog with an OK/Cancel pair added to
	/// <c>src/windows/DAE.Client.Controls/Design/</c> will not appear here by itself. Eight cases that say what they
	/// cover are easier to read than machinery that infers them; if the list does go stale, the generalising move is a
	/// construction-driven sweep in the style of <see cref="ControlConstruction"/> rather than a longer list.
	/// </para>
	/// <para>
	/// The folder's remaining dialogs are deliberately absent: <c>AbstractCollectionBrowse</c> with its four browse
	/// subclasses, and <c>DefaultDefinitionEditForm</c>, have no button carrying a <c>DialogResult</c> at all, because
	/// they edit what they were handed in place and are closed by the title bar rather than accepted or discarded.
	/// Giving them a cancel button would mean deciding what cancelling an edit already applied means, which is a design
	/// change rather than two statements.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class DialogKeyTest
	{
		private const int WindowMessageKeyDown = 0x0100;

		/// <summary>One dialog, built over a value its own closing validation accepts. Public only because it is a test
		/// method's parameter type, which C# will not let be less accessible than the method.</summary>
		public sealed class DialogCase
		{
			public DialogCase(string name, Func<Form> construct)
			{
				Name = name;
				Construct = construct;
			}

			public readonly string Name;
			public readonly Func<Form> Construct;

			/// <summary>Names the case in a run: NUnit renders an argument of a type of its own with this.</summary>
			public override string ToString()
			{
				return Name;
			}
		}

		private static readonly DialogCase[] _cases =
		{
			new DialogCase("NameValueEdit", () => new NameValueEdit()),
			new DialogCase("MetaDataEditForm", () => new MetaDataEditForm(new MetaData())),
			// Internal, so reached by name rather than compiled against: this assembly sees none of the library's internals.
			new DialogCase("AdornColumnExpressionEdit", NewAdornColumnExpressionEdit),
			new DialogCase("ConstraintEdit", () => new ConstraintEdit(NamedConstraint())),
			new DialogCase("OrderColumnDefinitionEdit", () => new OrderColumnDefinitionEdit(new OrderColumnDefinition("Alpha", true))),
			new DialogCase("OrderDefinitionEdit", () => new OrderDefinitionEdit(new OrderDefinition())),
			new DialogCase("KeyColumnDefinitionEdit", () => new KeyColumnDefinitionEdit(new KeyColumnDefinition("Alpha"))),
			new DialogCase("KeyDefinitionEdit", () => new KeyDefinitionEdit(new KeyDefinition()))
		};

		[TestCaseSource(nameof(_cases))]
		public void EnterAcceptsTheDialog(DialogCase dialog)
		{
			AssertTheKeyAnswers(dialog, Keys.Return, DialogResult.OK);
		}

		[TestCaseSource(nameof(_cases))]
		public void EscapeCancelsTheDialog(DialogCase dialog)
		{
			AssertTheKeyAnswers(dialog, Keys.Escape, DialogResult.Cancel);
		}

		/// <summary>
		/// Shows the dialog off every screen, hands the focused control one key down, and asserts that the dialog both
		/// took the key and answered with the result the button that key means carries.
		/// </summary>
		private static void AssertTheKeyAnswers(DialogCase dialog, Keys key, DialogResult expected)
		{
			Form form = dialog.Construct();
			try
			{
				// Offscreen so that a run does not put sixteen dialogs over whatever the tester is looking at; what the
				// keystroke needs is that the form is shown, not where it landed.
				ControlConstruction.MoveOffscreen(form);
				form.Show();
				Application.DoEvents();

				Control focused = form.ActiveControl ?? (Control)form;
				string pressed = dialog.Name + ": " + key + " pressed with the focus on " + focused.GetType().Name;

				Message message = Message.Create(focused.Handle, WindowMessageKeyDown, (IntPtr)(int)key, IntPtr.Zero);
				bool handled = focused.PreProcessMessage(ref message);

				// Read before anything else: the handler behind either button closes the dialog, which disposes it here.
				DialogResult answered = form.DialogResult;
				bool closed = form.IsDisposed;

				Assert.Multiple
				(
					() =>
					{
						Assert.That(handled, Is.True, pressed + " was not handled at all");
						Assert.That(answered, Is.EqualTo(expected), pressed + " left the dialog's result at " + answered);
						// The other half of what accepting or cancelling means to the user: a result the dialog carries
						// away while it stays on screen is not an answer. Disposal is what closing one shown this way
						// leaves behind, so it is the observable here.
						Assert.That(closed, Is.True, pressed + " left the dialog open");
					}
				);
			}
			finally
			{
				if (!form.IsDisposed)
					form.Dispose();
			}
		}

		/// <summary>The adorn column expression editor, which is internal to the control library.</summary>
		private static Form NewAdornColumnExpressionEdit()
		{
			Type type = typeof(NameValueEdit).Assembly.GetType("Alphora.Dataphor.DAE.Client.Controls.Design.AdornColumnExpressionEdit", true);
			AdornColumnExpression expression = new AdornColumnExpression();
			expression.ColumnName = "Alpha";
			return (Form)Activator.CreateInstance(type, new object[] { expression });
		}

		/// <summary>A constraint carrying the name and the expression its editor refuses to close without.</summary>
		private static ConstraintDefinition NamedConstraint()
		{
			ConstraintDefinition constraint = new ConstraintDefinition();
			constraint.ConstraintName = "AlphaConstraint";
			constraint.ExpressionString = "true";
			return constraint;
		}
	}
}
