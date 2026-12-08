/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Windows.Forms;
using System.ComponentModel;

using Alphora.Dataphor.DAE.Client;

namespace Alphora.Dataphor.DAE.Client.Controls
{
	/// <summary> Date lookup box with embedded DBDateTextBox. </summary>
	[ToolboxItem(true)]
	public class DateLookup : LookupBox
	{
		public DateLookup() : base()
		{
			SuspendLayout();

			_textBox = new DBDateTextBox();
			_textBox.Parent = this;
			_textBox.Location = Point.Empty;
			
			Size = _textBox.Size + (DisplayRectangle.Size - Size);

			Button.Image = SpeedButton.ResourceBitmap(typeof(DateLookup), "Alphora.Dataphor.DAE.Client.Controls.Images.Calendar.png");

			ResumeLayout(false);
		}

		protected override void Dispose(bool disposing)
		{
			if (!IsDisposed)
			{
				if (_popupForm != null)
				{
					_popupForm.Dispose();
					_popupForm = null;
				}
			}
			base.Dispose(disposing);
		}

		private DBDateTextBox _textBox;
		[DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
		public DBDateTextBox TextBox
		{
			get { return _textBox; }
		}

		[Browsable(false)]
		[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
		public DateTime DateTime
		{
			get { return _textBox.Date; }
			set { _textBox.Date = value; }
		}

		#region PopupForm

		private CalendarPopup _popupForm;

		private void PopupFormDisposed(object sender, EventArgs args)
		{
			_popupForm.Disposed -= new EventHandler(PopupFormDisposed);
			_popupForm = null;
		}

		private void ShowPopupForm()
		{
			if (_popupForm == null)
			{
				_popupForm = new CalendarPopup(this);
				_popupForm.Disposed += new EventHandler(PopupFormDisposed);
				_popupForm.Accept += new EventHandler(PopupFormAccepted);
			}
			if ((_textBox.DataField != null) && _textBox.DataField.HasValue())
				_popupForm.DateTime = DateTime;
			else
				_popupForm.DateTime = System.DateTime.Today;
			_popupForm.Show();
		}

		protected override void OnLookup(LookupEventArgs args)
		{
			base.OnLookup(args);
			ShowPopupForm();
		}

		private void PopupFormAccepted(object sender, EventArgs e)
		{
			DateTime = _popupForm.DateTime;
		}

		#endregion
	}

	public class CalendarPopup : Form
	{
		public CalendarPopup(Control parent) : base() 
		{
			_parent = parent;

			SuspendLayout();

			FormBorderStyle = FormBorderStyle.None;
			ShowInTaskbar = false;
			KeyPreview = true;

			_calendar = new MonthCalendar();
			_calendar.CausesValidation = false;
			_calendar.MaxSelectionCount = 1;
			_calendar.TabStop = true;
			_calendar.MouseUp += new MouseEventHandler(CalendarMouseUp);
			_calendar.Parent = this;

			// A MonthCalendar reports a placeholder size - 178x155 at 96 dots per inch, 180x157 at 192, and PreferredSize
			// answers the same - until it has a window of its own; only then does it ask Windows how wide a month really is
			// and resize itself. So both handles are forced here, the form's first so that ClientSize accounts for the
			// one-pixel border CreateParams adds on each side. It has to happen in the constructor rather than on the
			// calendar's SizeChanged or in OnHandleCreated or OnShown: those fit too, but the OnLayout below positions this
			// window on the first layout, which with no size set here runs while the form is still at its default 300x300
			// and drops the popup off the screen. Measured 2026-12-08 at 96 and 192 dots per inch, with visual styles and
			// without. The SuspendLayout above has to go on bracketing the two handles and the size below them for the same
			// reason: the layout that positions this window has to be the first one after the size is set.
			// NOTE: so constructing one of these creates two windows, where it used to create none. Nothing constructs a
			// CalendarPopup without disposing it - DateLookup holds the one it opens in _popupForm and disposes it - but a
			// caller that abandons one leaks two handles for the life of the process rather than being collected, and a
			// class derived from this one has its own constructor body run after the windows already exist.
			IntPtr formHandle = Handle;
			IntPtr calendarHandle = _calendar.Handle;

			// NOTE: this is the one form in src/windows laid out in absolute coordinates that carries no 96-by-96 scaling
			// baseline, and must not carry one - its size is read from a control that has already sized itself for the
			// display, so scaling it again doubles a physical size: measured, an 810x636 popup around a 404x317 calendar at
			// 192 dots per inch. docs/architecture/high-resolution.md states that with the rest of the rule.
			// NOTE: the calendar is the only child and sits at the origin, which is why the client area simply is its size.
			// A popup that ever gains a second child has to size itself from more than _calendar.
			ClientSize = _calendar.Size;

			ResumeLayout(false);
		}

		protected override void Dispose(bool disposing)
		{
			if (_calendar != null)
			{
				_calendar.MouseUp -= new MouseEventHandler(CalendarMouseUp);
				_calendar.Dispose();
				_calendar = null;
			}
			base.Dispose(disposing);
		}

		private Control _parent;

		private bool _initialLayout = true;

		protected override void OnLayout(LayoutEventArgs args)
		{
			base.OnLayout(args);
			if ((_parent != null) && _initialLayout)
			{	
				_initialLayout = false;
				Point parentOnScreen = _parent.PointToScreen(Point.Empty);
				Point location = new Point(parentOnScreen.X, parentOnScreen.Y + _parent.Height);
				Screen screen = Screen.FromControl(_parent);
				if (!screen.WorkingArea.IsEmpty)
				{
					if (location.X < screen.WorkingArea.Left)
						location.X = screen.WorkingArea.Left;
					// No room below the control this popup drops from, so the popup's bottom edge goes on that control's top
					// edge. Deliberately not Top, which is this form's own top edge and has never been set by the time the
					// first layout runs.
					if (location.Y + Height > screen.WorkingArea.Bottom)
						location.Y = parentOnScreen.Y - Height;
					if (location.X + Width > screen.WorkingArea.Right)
						location.X = screen.WorkingArea.Right - Width;
					if (location.Y < screen.WorkingArea.Top)
						location.Y = screen.WorkingArea.Top;
				}
				Location = location;
			}
		}

		protected override CreateParams CreateParams
		{
			get
			{
				CreateParams paramsValue = base.CreateParams;
				paramsValue.Style |= NativeMethods.WS_POPUP | NativeMethods.WS_BORDER;
				return paramsValue;
			}
		}

		private MonthCalendar _calendar;
		protected MonthCalendar Calendar { get { return _calendar; } }

		public DateTime DateTime
		{
			get { return _calendar.SelectionStart; }
			set { _calendar.SetDate(value); }
		}

		protected override bool ProcessDialogKey(Keys keyData)
		{
			switch (keyData)
			{
				case Keys.Escape : Close(); return true;
				case Keys.Enter : OnAccept(); return true;
				default : return base.ProcessDialogKey(keyData);
			}
		}

		protected override void OnDeactivate(EventArgs args)
		{
			base.OnDeactivate(args);
			Close();
		}

		public event EventHandler Accept;

		protected virtual void OnAccept()
		{
			if (Accept != null)
				Accept(this, EventArgs.Empty);
			Close();
		}

		protected virtual void CalendarMouseUp(object sender, MouseEventArgs args)
		{
			if (args.Button == MouseButtons.Left)
			{
				MonthCalendar.HitTestInfo info = Calendar.HitTest(args.X, args.Y);
				switch (info.HitArea)
				{
					case MonthCalendar.HitArea.Date:
					case MonthCalendar.HitArea.TodayLink:
						OnAccept();
						break;
				}
			}
		}
	}
	

}
