/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Alphora.Dataphor.Dataphoria.Visual
{
	/// <summary> A box with a tab-shaped header drawn across its top. </summary>
	/// <remarks> NOTE: nothing in this program constructs one - the query analyzer is the drawing engine's only user
	/// and it draws plan nodes with <see cref="FloatingBox"/> and <see cref="TextDesignerBox"/> - so the sizes below
	/// are converted for the display by the same rule as the rest of the engine rather than left on a second scale for
	/// whoever next draws with it. </remarks>
	public class TabbedBox : ShadowBox
	{
		/// <summary> Design dots above and below the header's text, and from the left edge to where the tab starts. </summary>
		public const int TitleVerticalPad = 2;
		public const int HeaderOffset = 6;

		/// <summary> The size a box is given before anything has laid it out, in design dots. </summary>
		public static readonly Size DefaultTabbedBoxSize = new Size(400, 60);

		/// <remarks> Converted once: the header's height is read by the painting, by
		/// <see cref="DisplayRectangle"/> and so by the layout that places the one child, and those three must agree. </remarks>
		private static readonly int ScaledTitleVerticalPad = DAE.Client.Controls.DisplayScale.Dots(TitleVerticalPad);
		private static readonly int ScaledHeaderOffset = DAE.Client.Controls.DisplayScale.Dots(HeaderOffset);

		public TabbedBox()
		{
			SuspendLayout();
			SetStyle(ControlStyles.Opaque, false);
			SetStyle(ControlStyles.FixedHeight, false);
			SetStyle(ControlStyles.FixedWidth, false);
			SetStyle(ControlStyles.ResizeRedraw, false);
			SetStyle(ControlStyles.Selectable, false);
			SetStyle(ControlStyles.StandardClick, true);
			SetStyle(ControlStyles.SupportsTransparentBackColor, true);
			SetStyle(ControlStyles.ContainerControl, true);
			SetStyle(ControlStyles.CacheText, true);
			SetStyle(ControlStyles.Selectable, false);
			TabStop = false;
			Size = DAE.Client.Controls.DisplayScale.Dots(DefaultTabbedBoxSize);
			
			ResumeLayout(false);
		}

		private StringFormat _titleStringFormat;
		protected virtual StringFormat GetTitleStringFormat()
		{
			if (_titleStringFormat == null)
			{
				_titleStringFormat = new StringFormat();
				_titleStringFormat.Trimming = StringTrimming.EllipsisCharacter;
			}
			return _titleStringFormat;
		}

		protected override void OnPaint(PaintEventArgs args)
		{
			Rectangle bounds = base.DisplayRectangle;

			int headerHeight = (ScaledTitleVerticalPad * 2) + Font.Height;
			int headerTextWidth = Math.Min(bounds.Width - (ScaledHeaderOffset + (headerHeight * 2)), Size.Ceiling(args.Graphics.MeasureString(Text, Font)).Width);
			Point[] points = 
				new Point[] 
				{ 
					new Point(bounds.X, bounds.Y + headerHeight), 
					new Point(bounds.X + ScaledHeaderOffset, bounds.Y + headerHeight), 
					new Point(bounds.X + ScaledHeaderOffset + headerHeight, bounds.Y),
					new Point(bounds.X + ScaledHeaderOffset + headerHeight + headerTextWidth, bounds.Y),
					new Point(bounds.X + ScaledHeaderOffset + headerHeight + headerTextWidth + headerHeight, bounds.Y + headerHeight),
					new Point(bounds.Right, bounds.Y + headerHeight),
					new Point(bounds.Right, bounds.Bottom),
					new Point(bounds.X, bounds.Bottom),
					new Point(bounds.X, bounds.Y + headerHeight)
				};
			using (Brush backBrush = new SolidBrush(SurfaceColor))
			{
				args.Graphics.FillPolygon(backBrush, points);
			}

			using (Pen pen = new Pen(ForeColor))
			{
				args.Graphics.DrawPolygon(pen, points);
			}

			using (Brush textBrush = new SolidBrush(ForeColor))
			{
				args.Graphics.DrawString(Text, Font, textBrush, bounds.X + ScaledHeaderOffset + headerHeight, bounds.Y + ScaledTitleVerticalPad, GetTitleStringFormat());
			}

			bounds.X += Depth;
			bounds.Y += Depth + headerHeight;
			bounds.Height -= headerHeight;
			DrawShadowBox(args.Graphics, bounds);
		}									

		public override Rectangle DisplayRectangle
		{
			get
			{
				Rectangle bounds = base.DisplayRectangle;
				int headerHeight = (ScaledTitleVerticalPad * 2) + Font.Height;
				bounds.Y += headerHeight;
				bounds.Height -= headerHeight;
				bounds.Inflate(-1, -1);
				return bounds;
			}
		}

		protected override void OnLayout(LayoutEventArgs args)
		{
			base.OnLayout(args);
			if (Controls.Count == 1)
				Controls[0].Bounds = DisplayRectangle;
		}
	}
}
