/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace Alphora.Dataphor.Dataphoria
{
	/// <summary> Base form for all Dataphoria child forms. </summary>
	/// <remarks> This form does not paint it's background (ancestors must completely cover the background). </remarks>
    public partial class BaseForm : DockContent, IStatusBarClient
	{

		/// <remarks>
		///		NOTE: the AutoScaleMode.None line is load-bearing, however much it looks like a contradiction of the
		///		AutoScaleMode.Font that BaseForm.Designer.cs sets two statements later.  AutoScaleMode's setter discards
		///		dimensions already recorded unless the mode it replaces is Inherit, so leaving the mode at None here is
		///		what makes InitializeComponent's own 6-by-13 baseline be discarded the moment that same method sets the
		///		mode to Font - and a scale pass with no recorded baseline does nothing.  Measured 2026-11-30: a bare
		///		BaseForm comes out 284 by 264, the designer's own value, at 96 and at 192 dots per inch alike.  That is
		///		what keeps a derived window from being scaled twice: the derived InitializeComponent re-records 6-by-13
		///		over a mode that is already Font, so nothing is discarded and exactly one scale pass runs, over this
		///		form's chrome and the derived controls together.  Remove the line and the chrome is scaled by about 1.15
		///		and then again by the derived pass.
		/// </remarks>
        public BaseForm() : base()
		{
			AutoScaleMode = AutoScaleMode.None;
		    InitializeComponent();
			InitializeStatusBar();
		}

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (!IsDisposed)
			{
				DisposeStatusBar();
				FStatusHighlightTimer.Dispose();
				FStatusHighlightTimer = null;
				// The container InitializeComponent builds, which nothing disposed: FToolTip owns a native window and
				// outlived every document window the environment closed.  The timer is in the container too, so the line
				// above is now redundant as a disposal - it stays for the null, which StatusHighlightTimerTick reads.
				if (components != null)
					components.Dispose();
				base.Dispose(disposing);
			}
		}

		/// <summary> Sets the window caption and the document tab caption to the same text. </summary>
		/// <remarks>
		///		Neither can be left alone.  BaseForm.Designer.cs assigns the literal "BaseForm" to both, so the
		///		docking library never falls back to Text for the document tab, and nothing derives the window
		///		caption - what accessibility reports as the MDI child's name - from TabText.  A designer document
		///		that sets only one of them leaves "BaseForm" showing in the other.
		/// </remarks>
		protected void SetCaption(string caption)
		{
			TabText = caption;
			Text = caption;
		}

		#region StatusBar

		/// <summary> The height BaseForm.Designer.cs writes for the status bar, against the 13 of its 6-by-13 baseline. </summary>
		/// <remarks> Dataphoria.Designer.cs writes the same 22 for the shell's status bar against the same baseline, and
		/// the shell's constructor converts it through the method below. </remarks>
		internal const int StatusBarHeight = 22;

		internal const float StatusBarBaselineHeight = 13F;

		/// <summary>
		///	Grows a window's status bar, and so the hint line inside it, to the font that window is drawn in.
		/// </summary>
		/// <remarks>
		///		<para>The rest of this window's chrome follows the form's own AutoScaleMode.Font pass, but the status bar
		///		cannot: the only item the designer puts in it springs across the whole width and carries no text at
		///		construction, so it asks the strip for nothing, and a StatusStrip with nothing to size itself around sits
		///		at the framework's own unscaled 22-dot default.  Measured 2026-11-30 on a 192-dot-per-inch display: the
		///		form designer's and the analyzer's strip stayed 22 dots tall with the hint item 12 inside it, for a font
		///		32 dots tall, which is a sliver of each letter.  (The two script editors escape it by accident -
		///		TextEditor.InitializeStatusBar adds items built from the live font, and the strip auto-sizes up to hold
		///		them: 46 and 36 at 192.)</para>
		///		<para>MinimumSize is the only property that reaches it, and that is a measurement rather than a
		///		preference.  The strip is a child of a ToolStripPanel, and the panel's row owns its bounds: measured the
		///		same day, assigning the strip's Height is discarded in the same statement - it reads back 22 - with
		///		AutoSize on or off, and so is assigning the hint item's Height, because the strip's height is what limits
		///		an item inside it.  A minimum height is honoured by the auto-size pass instead, and keeps it: the strip
		///		comes out at the larger of this height and what its items ask for, so the script editors' run-time items
		///		are not clipped.  Measured: 25 with the hint at 20 at 96 dots per inch, 54 with the hint at 44 at 192,
		///		for all five document windows and the shell.</para>
		///		<para>The factor is the form's own - CurrentAutoScaleDimensions.Height over the 13 the designer recorded -
		///		and deliberately not DisplayScale.Factor: this assembly scales by font, so a resolution-based conversion
		///		would leave the status bar out of proportion with the window it sits in.  The 96-dot-per-inch numbers are
		///		therefore a three-dot change rather than the identity, and that is a fix: 17 dots for a 15-dot font with
		///		padding is already marginal, which is why nobody has noticed the hint line is tight today.</para>
		/// </remarks>
		internal static void ScaleStatusBarToDisplay(ContainerControl window, StatusStrip statusBar)
		{
			int height = (int)Math.Round(StatusBarHeight * (window.CurrentAutoScaleDimensions.Height / StatusBarBaselineHeight), MidpointRounding.AwayFromZero);
			statusBar.MinimumSize = new System.Drawing.Size(statusBar.MinimumSize.Width, height);
		}

		/// <remarks>
		///		Not in the constructor, which is where the shell makes the same call: a derived document window's own
		///		InitializeComponent runs after this constructor has returned and its ResumeLayout is what runs the one
		///		scale pass over this chrome, and that pass scales a child's MinimumSize along with its bounds.  Converting
		///		before it would be converted twice.  The handle is created after construction in every case, the value is
		///		computed from the designer's constant rather than from the current one, so a handle recreation recomputes
		///		the same number.
		/// </remarks>
		protected override void OnHandleCreated(EventArgs args)
		{
			base.OnHandleCreated(args);
			ScaleStatusBarToDisplay(this, FStatusStrip);
		}

		protected virtual void InitializeStatusBar()
		{
		}

		protected virtual void DisposeStatusBar()
		{
		}

		public void SetTooltip(string tipText)
		{			    
            FToolTip.SetToolTip(FStatusStrip, tipText);
		}

		public void SetStatus(string status)
		{
			if (FStatusLabel.Text != status)
			{
				FStatusLabel.Text = status;
				if (status != String.Empty)
				{
					FStatusLabel.BackColor = System.Drawing.SystemColors.Highlight;
					FStatusLabel.ForeColor = System.Drawing.SystemColors.HighlightText;
					FStatusHighlightTimer.Start();
				}
			}
		}

		private void StatusHighlightTimerTick(object sender, EventArgs args)
		{
			if (FStatusLabel != null)
			{
				FStatusLabel.BackColor = System.Drawing.Color.Transparent;
				FStatusLabel.ForeColor = this.ForeColor;
			}
			FStatusHighlightTimer.Stop();
		}

		public virtual void MergeStatusBarWith(StatusStrip statusBar) 
		{
            ToolStripManager.Merge(FStatusStrip, statusBar);
            FStatusStrip.Visible = false;
		}
		
		#endregion

		#region Docking

		/// <summary> The docking library's own default size for a pane dragged out of a panel, in design dots. </summary>
		/// <remarks> Never assigned by this program before now, so the number is the library's rather than ours;
		/// measured 2026-11-30, it reads 300 by 300 at 192 dots per inch as well as at 96. </remarks>
		private static readonly System.Drawing.Size DefaultFloatWindowSize = new System.Drawing.Size(300, 300);

		/// <summary>
		///	Converts a docked panel's pane portions and float-window size to the display's resolution.
		/// </summary>
		/// <remarks>
		///		<para>The docking library reads a pane portion above 1 as a count of pixels and a portion of 1 or below as
		///		a proportion of the panel, which is what <see cref="ScalePortion"/> turns on: a pixel count is a design dot
		///		count and is converted, a proportion is left exactly as it is, because converting one would make it a pixel
		///		count and collapse the pane to nothing.  The three panels this program owns carry seven pixel portions
		///		between them - the shell's four 240s and the form designer's 210, 220 and 220 - and one proportion, the
		///		form designer's 0.4; the script editor's panel sets none and keeps the library's 0.25.</para>
		///		<para>Measured 2026-11-30: nothing in the library follows the display, so at 192 dots per inch the explorer
		///		pane still opened 236 dots wide and the palette pane 206, with a tree whose rows, icons and text had all
		///		doubled inside them, and a floated pane opened at 300 by 300 rather than 600 by 600.  The library
		///		re-measures none of this when a window's resolution changes either, which is one of the two reasons this
		///		program declares the system's resolution mode rather than a per-monitor one.</para>
		///		<para>Call once per panel.  A pane takes its portion when it is created, so before the first pane is shown
		///		is the natural place; assigning a portion afterwards re-lays out the panes it already has, which is what
		///		the shell relies on - it sets its four portions after showing its first two panes and has always done.</para>
		/// </remarks>
		internal static void ScaleDockPanelToDisplay(DockPanel panel)
		{
			panel.DockLeftPortion = ScalePortion(panel.DockLeftPortion);
			panel.DockRightPortion = ScalePortion(panel.DockRightPortion);
			panel.DockTopPortion = ScalePortion(panel.DockTopPortion);
			panel.DockBottomPortion = ScalePortion(panel.DockBottomPortion);
			panel.DefaultFloatWindowSize = DAE.Client.Controls.DisplayScale.Dots(DefaultFloatWindowSize);
		}

		private static double ScalePortion(double portion)
		{
			return portion > 1 ? DAE.Client.Controls.DisplayScale.Dots((int)portion) : portion;
		}

		#endregion

		protected override void OnClosed(EventArgs args)
		{
			if (MdiParent != null)
				MdiParent.Focus();
			base.OnClosed(args);
		}

		protected override void OnPaint(PaintEventArgs args)
		{
			// do nothing
		}

		protected override void OnPaintBackground(PaintEventArgs args)
		{
			if (DesignMode)
				base.OnPaintBackground(args);
			// else do nothing
		}

		#region Key Handling

		protected override bool ProcessDialogKey(Keys keyData)
		{
			if (((keyData & Keys.KeyCode) == Keys.F4) && ((keyData & Keys.Modifiers) == Keys.Control))
			{
				Close();
				return true;
			}
			else
				return base.ProcessDialogKey(keyData);
		}

		protected override bool ProcessCmdKey(ref Message message, Keys keyData)
		{
			// HACK: This works around the issue where keys are not treated as handled when an exception is thrown
			bool result;
			try
			{
				result = base.ProcessCmdKey(ref message, keyData);
			}
			catch (Exception exception)
			{
				Program.HandleException(exception);
				return true;
			}
			return result;
		}

		protected override bool ProcessMnemonic(char key)
		{
			try
			{
				if (CanSelect && ContainsFocus)
					return base.ProcessMnemonic(key);
				else
					return false;
			}
			catch (Exception exception)
			{
                Program.HandleException(exception);
				return true;
			}
		}

		#endregion
	}
}
