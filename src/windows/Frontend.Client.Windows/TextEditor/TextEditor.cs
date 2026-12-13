/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.ComponentModel;
using System.Text;
using SD = ICSharpCode.TextEditor;
using WinForms = System.Windows.Forms;

using Alphora.Dataphor.BOP;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
	[DesignerImage("Image('Frontend', 'Nodes.TextEditor')")]
	[DesignerCategory("Data Controls")]
	class TextEditor : TitledElement, ITextEditor
	{
		protected DBTextEdit TextEditControl
		{
			get { return (DBTextEdit)Control; }
		}

		// NilIfBlank
		
		public const bool DefaultNilIfBlank = true;
		private bool _nilIfBlank = DefaultNilIfBlank;
		[DefaultValue(DefaultNilIfBlank)]
		public bool NilIfBlank 
		{ 
			get { return _nilIfBlank; }
			set 
			{ 
				if (_nilIfBlank != value)
				{
					_nilIfBlank = value;
					if (Active)
						InternalUpdateTextEditControl();
				}
			}
		}

		// DocumentType
		
		public const string DefaultDocumentType = "Default";
		private string _documentType = DefaultDocumentType;
		[DefaultValue(DefaultDocumentType)]
		public string DocumentType
		{
			get { return _documentType; }
			set
			{
				if (_documentType != value)
				{
					_documentType = value != null ? value : "";
					if (Active)
						InternalUpdateTextEditControl();
				}
			}
		}

		private void InternalUpdateTextEditControl()
		{
			DBTextEdit control = TextEditControl;
			if (control != null)
			{
				control.NilIfBlank = _nilIfBlank;
				control.DocumentType = _documentType;
			}
		}

		// Width

		// A count of characters, not of dots: Width is put through CharacterWidths.DotsFor, which is what a count of
		// characters costs in the control's own font. 40 is StaticText.DefaultWidth - a block of static text being the
		// nearest thing in this client to a block of editable text - rather than AlignedElement's 10, which is a
		// single-line data-entry box and far too narrow for a six-row editor.
		public const int DefaultWidth = 40;
		private int _width = DefaultWidth;
		[Publish(PublishMethod.Value)]
		[DefaultValue(DefaultWidth)]
		[Description("Specifies the width, in characters, of the control.")]
		public int Width
		{
			get { return _width; }
			set
			{
				if (value != _width)
				{
					_width = value;
					UpdateLayout();
				}
			}
		}

		// Height

		public const int DefaultHeight = 6;
		private int _height = DefaultHeight;
		[DefaultValue(DefaultHeight)]
		public int Height
		{
			get { return _height; }
			set
			{
				if (value != _height)
				{
					_height = value;
					UpdateLayout();
				}
			}
		}
		
		// DataColumnElement

		protected override WinForms.Control CreateControl()
		{
			return new DBTextEdit();
		}

		private int _rowHeight;

		protected override void InitializeControl()
		{
			_rowHeight = TextEditControl.ActiveTextAreaControl.TextArea.TextView.FontHeight + 1;
			InternalUpdateTextEditControl();
			base.InitializeControl();
		}

		// TitledElement

		/// <summary> What the editor spends on itself between its outer width and the rectangle it draws text in: the
		/// visible left-hand margins plus the vertical scroll bar, which this control always shows. </summary>
		/// <remarks>
		/// <para>
		/// NOTE: this is <em>not</em> an override of <c>AlignedElement.GetControlChromeWidth</c> - that class is the
		/// other branch of <see cref="TitledElement"/> and this element does not derive from it - and the two formulas
		/// are deliberately different. That one reads <c>Control.Width - Control.DisplayRectangle.Width</c>, which sees
		/// only what a control draws <em>outside</em> its client area; this control puts both the scroll bar and its
		/// icon-bar margin <em>inside</em> that area, so the same formula answers zero for it (measured 2026-12-13, and
		/// its <c>BorderStyle</c> is <c>None</c>, so there is no border term either). The chrome therefore has to be
		/// read off the control itself.
		/// </para>
		/// <para>
		/// The margins are summed rather than assumed because only one of the three is showing - the bookmark icon bar,
		/// 18 dots - while the line-number gutter and the fold margin are turned off in <see cref="TextEdit"/>'s
		/// constructor; summing the visible ones keeps answering the right number if either is ever turned on. The
		/// icon bar is a constant inside the control and so is the one term here that does <em>not</em> grow with the
		/// display's resolution: measured 18 dots at 96 and at 192 dots per inch, where the scroll bar is 17 and 34.
		/// The vertical ruler is drawn inside the text view and costs no width.
		/// </para>
		/// </remarks>
		private int GetControlChromeWidth()
		{
			int margins = 0;
			foreach (SD.AbstractMargin margin in TextEditControl.ActiveTextAreaControl.TextArea.LeftMargins)
				if (margin.IsVisible)
					margins += margin.Size.Width;
			return margins + WinForms.SystemInformation.VerticalScrollBarWidth;
		}

		protected override int GetControlNaturalWidth()
		{
			return CharacterWidths.DotsFor(_width) + GetControlChromeWidth();
		}

		protected override int GetControlMinWidth()
		{
			// The shape AlignedElement uses: one average character, plus what the control spends on itself.
			return base.GetControlMinWidth() + GetControlChromeWidth();
		}

		// GetControlMaxWidth is deliberately left inherited - the screen's working area, which is what
		// GetControlMaxHeight answers too. It is a ceiling rather than a width this element asked for, and leaving it
		// is what keeps an editor stretching into a container that has room.

		protected override bool EnforceMaxHeight()
		{
			return false;
		}

		// NOTE: the Border3DSize term in the two height answers below allows for a border this control does not draw -
		// its BorderStyle is None and Width - DisplayRectangle.Width is 0, measured 2026-12-13. It is harmless slack
		// and taking it out would move the height of every form carrying the element, so both are left as shipped; the
		// width answers above deliberately do not mirror it.
		protected override int GetControlNaturalHeight()
		{
			return (WinForms.SystemInformation.Border3DSize.Height * 2) 
				+ (_rowHeight * _height)
				+ WinForms.SystemInformation.HorizontalScrollBarHeight;
		}

		protected override int GetControlMinHeight()
		{
			return (WinForms.SystemInformation.Border3DSize.Height * 2) 
				+ _rowHeight
				+ WinForms.SystemInformation.HorizontalScrollBarHeight;
		}

		protected override int GetControlMaxHeight()
		{
			return WinForms.Screen.FromControl(Control).WorkingArea.Height;
		}
	}
}
