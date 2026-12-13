/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.ComponentModel;
using WinForms = System.Windows.Forms;

using DAE = Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.BOP;
using DisplayScale = Alphora.Dataphor.DAE.Client.Controls.DisplayScale;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
	public abstract class DataElement : Element, IDataElement
	{
		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
			Source = null;
		}

		// Source

		private ISource _source;
		[TypeConverter(typeof(NodeReferenceConverter))]
		[Description("Specifies the source node the control will be attached to.")]
		public ISource Source
		{
			get { return _source; }
			set
			{
				if (_source != value)
					SetSource(value);
			}
		}

		protected virtual void SetSource(ISource source)
		{
			if (_source != null)
				_source.Disposed -= new EventHandler(SourceDisposed);
			_source = source;
			if (_source != null)
				_source.Disposed += new EventHandler(SourceDisposed);
			if (Active)
				InternalUpdateSource();
		}
		
		protected virtual void SourceDisposed(object sender, EventArgs args)
		{
			Source = null;
		}

		protected abstract void InternalUpdateSource();
		
		// ReadOnly

		private bool _readOnly;
		[DefaultValue(false)]
		[Description("When true the control will not modify the data in the data source.")]
		public bool ReadOnly
		{
			get { return _readOnly; }
			set
			{
				if (_readOnly != value)
				{
					_readOnly = value;
					if (Active)
						UpdateReadOnly();
				}
			}
		}

		private void UpdateReadOnly()
		{
			InternalUpdateReadOnly();
			InternalUpdateTabStop();
		}

		protected abstract void InternalUpdateReadOnly();

		public virtual bool GetReadOnly()
		{
			return _readOnly;
		}

		// Element

		public override bool GetTabStop()
		{
			return base.GetTabStop() && !GetReadOnly();
		}

		// Node

		protected override void Activate()
		{
			InternalUpdateReadOnly();
			base.Activate();
			InternalUpdateSource();
		}
	}

	/// <summary> Encapsulates a data aware control. </summary>
	/// <remarks> Encapsulated control must implement Alphora.Dataphor.DAE.Client.IDataSourceReference. </remarks>
	public abstract class ControlElement : DataElement, IWindowsControlElement
	{
		protected abstract WinForms.Control CreateControl();

		protected virtual void InitializeControl()
		{
			Control.Parent = ((IWindowsContainerElement)Parent).Control;
		}

		// Control

		private WinForms.Control _control;
		[Publish(PublishMethod.None)]
		[Browsable(false)]
		public WinForms.Control Control
		{
			get { return _control; }
			set
			{
				if (_control != value)
				{
					if (_control != null)
					{
						((Session)HostNode.Session).UnregisterControlHelp(_control);
						_control.Enter -= new EventHandler(ControlGotFocus);
					}
					_control = value;
					if (_control != null)
					{
						((Session)HostNode.Session).RegisterControlHelp(_control, this);
						_control.Enter += new EventHandler(ControlGotFocus);
					}
				}
			}
		}

		protected void ControlGotFocus(object sender, EventArgs args)
		{
			FindParent(typeof(IFormInterface)).BroadcastEvent(new FocusChangedEvent(this));
		}
		
		// Element

		protected override void InternalUpdateToolTip()
		{
			SetToolTip(Control);
		}

		protected override void InternalUpdateVisible()
		{
			Control.Visible = GetVisible();
		}

		protected override void InternalUpdateTabStop()
		{
			Control.TabStop = GetTabStop();
		}

		// ControlElement

		protected override void InternalUpdateReadOnly()
		{
			DAE.Client.IReadOnly readOnlyControl = Control as DAE.Client.IReadOnly;
			if (readOnlyControl != null)
				readOnlyControl.ReadOnly = GetReadOnly();
		}

		// DataElement

		protected override void InternalUpdateSource()
		{
			((DAE.Client.IDataSourceReference)_control).Source = (Source == null ? null : Source.DataSource);
		}

		// Node

		protected override void Activate()
		{
			Control = CreateControl();
			try
			{
				_control.CausesValidation = false;
				InitializeControl();
				InternalUpdateSource();
				base.Activate();
			}
			catch
			{
				if (_control != null)
				{
					_control.Dispose();
					_control = null;
				}
				throw;
			}
		}

		protected override void Deactivate()
		{
			try
			{
				base.Deactivate();
			}
			finally
			{
				if (_control != null)
				{
					DAE.Client.IDataSourceReference sourceReference = _control as DAE.Client.IDataSourceReference;
					if (sourceReference != null)
						sourceReference.Source = null;
					_control.Dispose();
					_control = null;
				}
			}
		}

		// Element

		protected override void InternalLayout(Rectangle bounds)
		{
			Control.Bounds = bounds;
		}
	}

	/// <remarks> Encapsulated control must implement Alphora.Dataphor.DAE.Client.IColumnNameReference. </remarks>
	public abstract class ColumnElement : ControlElement, IColumnElement
	{
		// ColumnName

		private string _columnName = String.Empty;
		[DefaultValue("")]
		[TypeConverter(typeof(ColumnNameConverter))]
		[Description("The name of the column in the data source this element is associated with.")]
		public string ColumnName
		{
			get { return _columnName; }
			set
			{
				if (_columnName != value)
				{
					_columnName = value;
					if (Active)
						InternalUpdateColumnName();
				}
			}
		}

		protected virtual void InternalUpdateColumnName()
		{
			DAE.Client.IColumnNameReference nameReference = Control as DAE.Client.IColumnNameReference;
			if (nameReference != null)
				nameReference.ColumnName = ColumnName;
		}

		// Title		

		private string _title = String.Empty;
		[DefaultValue("")]
		[Description("Text that describes the control.")]
		public string Title
		{
			get { return _title; }
			set
			{
				if (_title != value)
				{
					_title = value == null ? String.Empty : value;
					if (Active)
						InternalUpdateTitle();
					UpdateLayout();
				}
			}
		}

		private string _allocatedTitle;

		protected void DeallocateAccelerator()
		{
			if (_allocatedTitle != null)
			{
				((IAccelerates)FindParent(typeof(IAccelerates))).Accelerators.Deallocate(_allocatedTitle);
				_allocatedTitle = null;
			}
		}

		protected virtual void InternalUpdateTitle()
		{
			DeallocateAccelerator();
			_allocatedTitle = ((IAccelerates)FindParent(typeof(IAccelerates))).Accelerators.Allocate(_title.Equals(String.Empty) ? ColumnName : _title, false);
			SetControlText(_allocatedTitle);
		}

		protected virtual void SetControlText(string text)
		{
			Control.Text = text;
		}

		// ControlElement

		protected override void InitializeControl()
		{
			InternalUpdateColumnName();
			InternalUpdateTitle();
			base.InitializeControl();
		}

		// Node

		protected override void Activate()
		{
			try
			{
				base.Activate();
			}
			catch
			{
				DeallocateAccelerator();
				throw;
			}
		}

		protected override void Deactivate()
		{
			try
			{
				base.Deactivate();
			}
			finally
			{
				DeallocateAccelerator();
			}
		}
	}

	public abstract class TitledElement : ColumnElement, ITitledElement
	{
		// Design dots: the gap between a title and its control, as drawn for a 96 dots-per-inch display.
		public const int LabelVSpacing = 4;
		public const int LabelHSpacing = 2;

		// VerticalAlignment

		protected VerticalAlignment _verticalAlignment = VerticalAlignment.Top;
		[DefaultValue(VerticalAlignment.Top)]
		[Description("When this control is given more space than it can use, this property specifies where the control will be placed within it's space.")]
		public VerticalAlignment VerticalAlignment
		{
			get { return _verticalAlignment; }
			set
			{
				if (_verticalAlignment != value)
				{
					_verticalAlignment = value;
					UpdateLayout();
				}
			}
		}

		// TitleAlignment		

		private TitleAlignment _titleAlignment = TitleAlignment.Top;
		[DefaultValue(TitleAlignment.Top)]
		[Description("The alignment of the title relative to the control.")]
		public TitleAlignment TitleAlignment
		{
			get { return _titleAlignment; }
			set
			{
				if (_titleAlignment != value)
				{
					_titleAlignment = value;
					UpdateLayout();
				}
			}
		}

		#region Label

		private ExtendedLabel _label;
		[Publish(PublishMethod.None)]
		[Browsable(false)]
		protected ExtendedLabel Label
		{
			get { return _label; }
		}

		private void CreateLabel()
		{
			_label = new ExtendedLabel();
			try
			{
				_label.BackColor = ((Session)HostNode.Session).Theme.TextBackgroundColor;
				_label.AutoSize = true;
				_label.Parent = ((IWindowsContainerElement)Parent).Control;
				_label.OnMnemonic += new EventHandler(LabelMnemonic);
			}
			catch
			{
				DisposeLabel();
				throw;
			}
		}

		private void DisposeLabel()
		{
			if (_label != null)
			{
				_label.Dispose();
				_label = null;
			}
		}

		private void LabelMnemonic(object sender, EventArgs args)
		{
			if ((Control != null) && Control.CanFocus)
				Control.Focus();
		}

		#endregion

		// CharacterWidths

		/// <summary> What a count of characters costs in this control's font, measured once as the control is activated.
		/// An element's declared width is a count of characters, and <c>DotsFor</c> is what turns one into dots;
		/// multiplying <see cref="AverageCharPixelWidth"/> instead leaves the text short of its own width.
		/// </summary>
		private CharacterWidths _characterWidths;
		[Publish(PublishMethod.None)]
		[Browsable(false)]
		protected CharacterWidths CharacterWidths
		{
			get { return _characterWidths; }
		}

		[Publish(PublishMethod.None)]
		[Browsable(false)]
		protected int AverageCharPixelWidth
		{
			get { return _characterWidths.AverageCharPixelWidth; }
		}

		// ColumnElement

		protected override void InternalUpdateColumnName()
		{
			base.InternalUpdateColumnName();
			if ((Title == String.Empty) && Active)
				InternalUpdateTitle();
		}

		protected override void InternalUpdateTitle()
		{
			base.InternalUpdateTitle();
			UpdateLayout();
		}

		private Size _labelPixelSize;

		protected override void SetControlText(string text)
		{
			_label.Text = text;
			using (Graphics graphics = _label.CreateGraphics())
				_labelPixelSize = Size.Ceiling(graphics.MeasureString(_label.Text, _label.Font));
		}
		
		// Node

		protected override void Activate()
		{
			CreateLabel();
			try
			{
				base.Activate();
				_characterWidths = Element.GetCharacterWidths(Control);
			}
			catch
			{
				DisposeLabel();
				throw;
			}
		}
		
		protected override void Deactivate()
		{
			try
			{
				base.Deactivate();
			}
			finally
			{
				DisposeLabel();
			}
		}

		// Element

		protected override void InternalUpdateVisible()
		{
			_label.Visible = (TitleAlignment != TitleAlignment.None) && GetVisible();
			base.InternalUpdateVisible();
		}

		protected virtual void LayoutControl(Rectangle bounds)
		{
			Control.Bounds = bounds;
		}

		protected override void InternalLayout(Rectangle bounds)
		{
			InternalUpdateVisible();

			//Alignment within the allotted space
			if (_verticalAlignment != VerticalAlignment.Top)
			{
				int deltaX = Math.Max(0, bounds.Height - MaxSize.Height);
				if (_verticalAlignment == VerticalAlignment.Middle)
					deltaX /= 2;
				bounds.Y += deltaX;
				bounds.Height -= deltaX;
			}

			// Title alignment
			if (TitleAlignment != TitleAlignment.None)
			{
				_label.Location = bounds.Location;
				if (TitleAlignment == TitleAlignment.Top)
				{
					int offset = _labelPixelSize.Height + DisplayScale.Dots(LabelVSpacing);
					bounds.Y += offset;
					bounds.Height -= offset;
				}
				else
				{
					int offset = _labelPixelSize.Width + DisplayScale.Dots(LabelHSpacing);
					bounds.X += offset;
					bounds.Width -= offset;
				}
			}
			
			// Enforce maximums
			if (EnforceMaxHeight())
			{
				Size size = bounds.Size;
				ConstrainMaxHeight(ref size, GetControlMaxHeight());
				bounds.Size = size;
			}

			LayoutControl(bounds);
		}
		
		private Size AdjustForAlignment(Size size)
		{
			switch (TitleAlignment)
			{
				case TitleAlignment.Top :
					if (size.Width < _labelPixelSize.Width)
						size.Width = _labelPixelSize.Width;
					size.Height += _labelPixelSize.Height + DisplayScale.Dots(LabelVSpacing);
					break;
				case TitleAlignment.Left :
					size.Width += _labelPixelSize.Width + DisplayScale.Dots(LabelHSpacing);
					break;
			}
			return size;
		}

		protected virtual bool EnforceMaxHeight()
		{
			return false;
		}

		// NOTE: zero is a trap for a subclass that draws text. Every subclass today overrides this - AlignedElement
		// from its character count, Image from its picture, File and TextEditor from their own controls - so there is
		// no instance; an element added under TitledElement that overrode only the three height members would ask for
		// no width at all and be drawn as a sliver beside anything else, which is what bug-text-editor-asks-for-no-width
		// was. If a fifth subclass ever arrives, hold the set to overriding this with a reflection case in
		// tests/UI.Tests rather than making the member abstract, which would break a custom C# element deriving from
		// TitledElement.
		protected virtual int GetControlNaturalWidth()
		{
			return 0;
		}
		
		protected virtual int GetControlMaxWidth()
		{
			return WinForms.Screen.FromControl(Control).WorkingArea.Width;
		}
		
		protected virtual int GetControlMinWidth()
		{
			return AverageCharPixelWidth;
		}
		
		protected virtual int GetControlNaturalHeight()
		{
			return Control.Height;
		}
		
		protected virtual int GetControlMaxHeight()
		{
			return GetControlNaturalHeight();
		}
		
		protected virtual int GetControlMinHeight()
		{
			return GetControlNaturalHeight();
		}
		
		protected override Size InternalMinSize
		{
			get
			{
				return AdjustForAlignment(new Size(GetControlMinWidth(), GetControlMinHeight()));
			}
		}
		
		protected override Size InternalMaxSize
		{
			get
			{
				return AdjustForAlignment(new Size(GetControlMaxWidth(), GetControlMaxHeight()));
			}
		}
		
		protected override Size InternalNaturalSize
		{
			get
			{
				return AdjustForAlignment(new Size(GetControlNaturalWidth(), GetControlNaturalHeight()));
			}
		}
	}

	public abstract class AlignedElement : TitledElement, IAlignedElement
	{
		// DefaultWidth is a count of characters, not of dots: Width is put through CharacterWidths.DotsFor, which is what
		// a count of characters costs in the control's own font.
		// MinWidth is declared and never read - GetControlMinWidth answers one average character's width plus the
		// control's own chrome instead.
		public const int DefaultWidth = 10;
		public const int MinWidth = 16;

		// Width

		protected int _width = DefaultWidth;
		[Publish(PublishMethod.Value)]
		[DefaultValue(DefaultWidth)]
		[Description("Specifies the width, in characters, of the control.")]
		public int Width
		{
			get { return _width; }
			set
			{
				if (_width != value)
				{
					_width = value;
					UpdateLayout();
				}
			}
		}

		// MaxWidth

		private int _maxWidth = -1;
		[DefaultValue(-1)]
		[Description("Specifies the maximum width, in characters, the control can grow to be.")]
		public int MaxWidth
		{
			get { return _maxWidth; }
			set
			{
				if (_maxWidth != value)
				{
					_maxWidth = value;
					if (Active)
						UpdateLayout();
				}
			}
		}

		// TextAlignment		

		private HorizontalAlignment _textAlignment = HorizontalAlignment.Left;
		[DefaultValue(HorizontalAlignment.Left)]
		[Description("Specifies the alignment of the text within the element.")]
		public HorizontalAlignment TextAlignment
		{
			get { return _textAlignment; }
			set
			{
				if (_textAlignment != value)
				{
					_textAlignment = value;
					if (Active)
						InternalUpdateTextAlignment();
					UpdateLayout();
				}
			}
		}

		protected abstract void InternalUpdateTextAlignment();

		// TitledElement

		/// <summary> What the declared count of characters costs in the control's own font: the text alone, with
		/// nothing allowed for what the control draws around it. </summary>
		protected int TextWidth
		{
			get { return CharacterWidths.DotsFor(_width); }
		}

		/// <summary> What the control spends on itself between its outer width and the area its text is drawn in - a
		/// text box's frame, a composite control's button, the frame of the text box inside it, and the scroll bar a
		/// multi-line text box is always given. </summary>
		/// <remarks>
		/// <para>
		/// An element's bounds are its control's <em>outer</em> bounds (<see cref="TitledElement.LayoutControl"/> ends
		/// in an assignment to them), while a declared width is a count of characters the control has to be able to
		/// draw, so every width answered here carries this or the frame comes out of the characters.
		/// </para>
		/// <para>
		/// NOTE: a native edit control formats its text a few dots inside its own client area - measured 2026-12-09 at
		/// 96 dots per inch, two dots on a single-line box and eight on a multi-line one - and that inset is not in
		/// this and is not worth putting in it. <see cref="WinForms.Control.DisplayRectangle"/> does not report it, so
		/// the only way to ask is <c>EM_GETRECT</c>, a native message about a window, and what it would buy is already
		/// covered by the gap between the two text engines: the arithmetic is calibrated with GDI+
		/// (<see cref="CharacterWidths.Measure"/> reads <see cref="Graphics.MeasureString(string, Font)"/>) and a
		/// native edit control draws with GDI, which lays the same digits out about 15 % tighter - about a dot per
		/// character, so it covers two dots from one character up and eight from four. The one case the cover does not
		/// reach is a multi-line box declared two or three characters wide, which is a dot or two short of its last
		/// digit and which no form document writes. Revisit if a font or a theme ever brings the two engines together,
		/// which would take that cover away; <c>tests/UI.Tests/AlignedElementWidthTest.cs</c> is what would say so.
		/// </para>
		/// </remarks>
		protected virtual int GetControlChromeWidth()
		{
			return Control.Width - Control.DisplayRectangle.Width;
		}

		protected override int GetControlNaturalWidth()
		{
			return TextWidth + GetControlChromeWidth();
		}
		
		protected override int GetControlMinWidth()
		{
			return base.GetControlMinWidth() + GetControlChromeWidth();
		}

		protected override int GetControlMaxWidth()
		{
			if (_maxWidth > 0)
				return CharacterWidths.DotsFor(_maxWidth) + GetControlChromeWidth();
			else
				// A ceiling rather than a width this element asked for, so the chrome would be noise in it.
				return WinForms.Screen.FromControl(Control).WorkingArea.Width;
		}
		
		// DataColumnElement

		protected override void InitializeControl()
		{
			InternalUpdateTextAlignment();
			base.InitializeControl();
		}
	}
}