/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
	/// <summary>
	/// Asks for the password to put on a new instance's built-in <c>Admin</c> account - masked, confirmed, and with an
	/// explicit way to say "no password".
	/// </summary>
	/// <remarks>
	/// <para>
	/// Shown by a program that is itself creating an instance, before it starts the server that will create that
	/// instance's catalog: the start that creates the catalog is what creates the <c>Admin</c> account, so that start is
	/// the only moment at which a password can be chosen, and a program with a person in front of it is the only kind
	/// that can ask. The answer goes to <c>DataphorServiceHost.SupplyAdministratorPassword</c>, never into an instance
	/// setting and never to a file - the whole reason this is asked rather than stored is that the machine's instance
	/// list is a world-readable file.
	/// </para>
	/// <para>
	/// In this assembly rather than in the program that shows it because both Windows programs that create instances
	/// already reference it, and the next one to need a password dialog should not copy this one.
	/// </para>
	/// </remarks>
	public class SetAdministratorPasswordForm : DialogForm
	{
		private Label FExplanationLabel;
		private Label FPasswordLabel;
		private System.Windows.Forms.TextBox FPasswordTextBox;
		private Label FConfirmLabel;
		private System.Windows.Forms.TextBox FConfirmTextBox;
		private Label FMismatchLabel;
		private Label FConnectNoticeLabel;
		private Label FEmptyNoticeLabel;

		public SetAdministratorPasswordForm()
		{
			InitializeComponent();
			SuspendLayout();
			try
			{
				SetAcceptReject(true, false);
				FStatusBar.Visible = false;
			}
			finally
			{
				ResumeLayout(false);
			}
		}

		#region Windows Form Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.FExplanationLabel = new System.Windows.Forms.Label();
			this.FPasswordLabel = new System.Windows.Forms.Label();
			this.FPasswordTextBox = new System.Windows.Forms.TextBox();
			this.FConfirmLabel = new System.Windows.Forms.Label();
			this.FConfirmTextBox = new System.Windows.Forms.TextBox();
			this.FMismatchLabel = new System.Windows.Forms.Label();
			this.FConnectNoticeLabel = new System.Windows.Forms.Label();
			this.FEmptyNoticeLabel = new System.Windows.Forms.Label();
			this.FContentPanel.SuspendLayout();
			this.SuspendLayout();
			//
			// FContentPanel
			//
			this.FContentPanel.AutoScroll = true;
			this.FContentPanel.Controls.Add(this.FExplanationLabel);
			this.FContentPanel.Controls.Add(this.FPasswordLabel);
			this.FContentPanel.Controls.Add(this.FPasswordTextBox);
			this.FContentPanel.Controls.Add(this.FConfirmLabel);
			this.FContentPanel.Controls.Add(this.FConfirmTextBox);
			this.FContentPanel.Controls.Add(this.FMismatchLabel);
			this.FContentPanel.Controls.Add(this.FConnectNoticeLabel);
			this.FContentPanel.Controls.Add(this.FEmptyNoticeLabel);
			this.FContentPanel.Size = new System.Drawing.Size(420, 322);
			//
			// FExplanationLabel
			//
			// The paragraphs on this form size themselves to their text instead of carrying a fixed Size, for the reason
			// recorded at EditAliasForm's label12: a box grown to exactly the height its text needs at 96 dots per inch is
			// short by two dots a line at 192, and the dialogs in this assembly are drawn in a font they were not laid out
			// for.  Pinning the width with both MinimumSize and MaximumSize - both of which the resolution pass scales - and
			// letting AutoSize decide the height is the one shape that holds at either resolution.  Measured 2026-12-17 at 96
			// dots per inch: each of the two wraps to four lines and comes out 69 dots tall, and each has a wrapped line of
			// slack beneath it - 15 dots to the Password caption here and 21 to the bottom of the content panel there - so a
			// font metric that differs by a few per cent costs white space rather than overlapping the field below.  The
			// mismatch caption below is the one that is deliberately not pinned, for the reason recorded at it.
			this.FExplanationLabel.AutoSize = true;
			this.FExplanationLabel.BackColor = System.Drawing.Color.Transparent;
			this.FExplanationLabel.Location = new System.Drawing.Point(12, 12);
			this.FExplanationLabel.MaximumSize = new System.Drawing.Size(396, 0);
			this.FExplanationLabel.MinimumSize = new System.Drawing.Size(396, 0);
			this.FExplanationLabel.Name = "FExplanationLabel";
			this.FExplanationLabel.TabIndex = 4;
			this.FExplanationLabel.Text = "This computer has no Dataphor instance yet, so one is being created. A password g" +
				"iven here is put on the instance's built-in Admin account as its catalog is creat" +
				"ed, which is the only moment at which one can be chosen: no right can ever be rev" +
				"oked from that account.";
			//
			// FPasswordLabel
			//
			this.FPasswordLabel.AutoSize = true;
			this.FPasswordLabel.BackColor = System.Drawing.Color.Transparent;
			this.FPasswordLabel.Location = new System.Drawing.Point(12, 96);
			this.FPasswordLabel.Name = "FPasswordLabel";
			this.FPasswordLabel.TabIndex = 5;
			this.FPasswordLabel.Text = "&Password";
			//
			// FPasswordTextBox
			//
			this.FPasswordTextBox.Location = new System.Drawing.Point(12, 119);
			this.FPasswordTextBox.Name = "FPasswordTextBox";
			this.FPasswordTextBox.PasswordChar = '*';
			this.FPasswordTextBox.Size = new System.Drawing.Size(240, 20);
			this.FPasswordTextBox.TabIndex = 0;
			this.FPasswordTextBox.TextChanged += new System.EventHandler(this.PasswordTextChanged);
			//
			// FConfirmLabel
			//
			this.FConfirmLabel.AutoSize = true;
			this.FConfirmLabel.BackColor = System.Drawing.Color.Transparent;
			this.FConfirmLabel.Location = new System.Drawing.Point(12, 149);
			this.FConfirmLabel.Name = "FConfirmLabel";
			this.FConfirmLabel.TabIndex = 6;
			this.FConfirmLabel.Text = "&Confirm password";
			//
			// FConfirmTextBox
			//
			this.FConfirmTextBox.Location = new System.Drawing.Point(12, 172);
			this.FConfirmTextBox.Name = "FConfirmTextBox";
			this.FConfirmTextBox.PasswordChar = '*';
			this.FConfirmTextBox.Size = new System.Drawing.Size(240, 20);
			this.FConfirmTextBox.TabIndex = 1;
			this.FConfirmTextBox.TextChanged += new System.EventHandler(this.PasswordTextChanged);
			//
			// FMismatchLabel
			//
			// Beside the Confirm caption rather than under the boxes, so that showing it moves nothing: it appears on an
			// attempt to accept two entries that differ and goes away as soon as either box is typed in again.  Its width is
			// deliberately left to AutoSize rather than pinned like the paragraphs above and below: one short fixed sentence
			// cannot be clipped by a width it chose itself, and a pinned box is as tall as a wrapped one - measured 21 dots
			// against 168 by 21 unpinned at 96 dots per inch - which would reach into the Confirm box underneath it.
			this.FMismatchLabel.AutoSize = true;
			this.FMismatchLabel.BackColor = System.Drawing.Color.Transparent;
			this.FMismatchLabel.Location = new System.Drawing.Point(124, 149);
			this.FMismatchLabel.Name = "FMismatchLabel";
			this.FMismatchLabel.TabIndex = 7;
			this.FMismatchLabel.Text = "The two entries do not match.";
			this.FMismatchLabel.Visible = false;
			//
			// FConnectNoticeLabel
			//
			// Width left to AutoSize for the reason the mismatch caption above is: one short fixed sentence, measured
			// 2026-12-17 at 331 by 21 dots at 96 dots per inch in the 396 it has.
			// NOTE: accepted tradeoff - telling the user to type the password again is deliberately all that is done about
			// the connect form behind this question; prefilling that form's password box was weighed and declined, because
			// the value would then sit on a second form and in the SessionInfo it builds, which is the opposite of why this
			// dialog holds the plaintext for as short a time as it can. Revisit if the connect form is ever given a reason
			// to know what the start it is about to make was told.
			this.FConnectNoticeLabel.AutoSize = true;
			this.FConnectNoticeLabel.BackColor = System.Drawing.Color.Transparent;
			this.FConnectNoticeLabel.Location = new System.Drawing.Point(12, 200);
			this.FConnectNoticeLabel.Name = "FConnectNoticeLabel";
			this.FConnectNoticeLabel.TabIndex = 9;
			this.FConnectNoticeLabel.Text = "Type the same password into the connect form that follows.";
			//
			// FEmptyNoticeLabel
			//
			this.FEmptyNoticeLabel.AutoSize = true;
			this.FEmptyNoticeLabel.BackColor = System.Drawing.Color.Transparent;
			this.FEmptyNoticeLabel.Location = new System.Drawing.Point(12, 232);
			this.FEmptyNoticeLabel.MaximumSize = new System.Drawing.Size(396, 0);
			this.FEmptyNoticeLabel.MinimumSize = new System.Drawing.Size(396, 0);
			this.FEmptyNoticeLabel.Name = "FEmptyNoticeLabel";
			this.FEmptyNoticeLabel.TabIndex = 10;
			this.FEmptyNoticeLabel.Text = "Leave both boxes empty to create the instance with no administrator password, whi" +
				"ch is what every earlier release did. The instance then says so in its own log at" +
				" every start, and the command dataphor server set-admin-password sets one afterwa" +
				"rds.";
			//
			// SetAdministratorPasswordForm
			//
			// Mode before dimensions - the mode setter discards dimensions already recorded. Why 96: docs/architecture/high-resolution.md.
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.ClientSize = new System.Drawing.Size(420, 371);
			this.ControlBox = false;
			this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
			this.Location = new System.Drawing.Point(0, 0);
			this.Name = "SetAdministratorPasswordForm";
			this.ShowInTaskbar = false;
			this.Text = "Set Administrator Password";
			this.FContentPanel.ResumeLayout(false);
			this.FContentPanel.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

		}
		#endregion

		/// <summary>
		/// Asks for the password to put on the <c>Admin</c> account of an instance being created, and returns it - or null
		/// where none is to be supplied.
		/// </summary>
		/// <remarks>
		/// Both boxes left empty, and a cancelled dialog, answer null: the instance is created either way, and an instance
		/// created with no password is the state every earlier release shipped and the one its own start-up warning is
		/// about. So this does not raise <see cref="AbortException"/> the way the alias and instance dialogs do - there is
		/// no edit here to abandon, and a caller that treated a cancel as an abort would refuse to open a development
		/// environment because a user declined a password.
		/// </remarks>
		public static string Execute()
		{
			using (SetAdministratorPasswordForm form = new SetAdministratorPasswordForm())
			{
				if (form.ShowDialog() != DialogResult.OK)
					return null;
				return (form.FPasswordTextBox.Text.Length == 0 ? null : form.FPasswordTextBox.Text);
			}
		}

		private void PasswordTextChanged(object sender, EventArgs args)
		{
			FMismatchLabel.Visible = false;
		}

		/// <remarks>
		/// Refused here rather than by disabling the accept button, because this is the one place every route to OK passes
		/// through: DialogForm accepts on Enter by assigning DialogResult outright, and BaseForm's accept button, its Form
		/// menu item and its F9 shortcut all close without consulting AcceptEnabled. A cancelled close resets DialogResult
		/// to None, so the dialog stays open with the two entries as they were.
		/// </remarks>
		protected override void OnClosing(CancelEventArgs args)
		{
			base.OnClosing(args);
			if ((DialogResult == DialogResult.OK) && (FPasswordTextBox.Text != FConfirmTextBox.Text))
			{
				FMismatchLabel.Visible = true;
				System.Media.SystemSounds.Beep.Play();
				FConfirmTextBox.Focus();
				FConfirmTextBox.SelectAll();
				args.Cancel = true;
			}
		}

		protected override void OnShown(EventArgs args)
		{
			base.OnShown(args);
			// The same HACK ServerConnectForm carries: the first control does not have focus when one of these forms is
			// shown, so the field a user types in first is focused by hand.
			FPasswordTextBox.Focus();
		}
	}
}
