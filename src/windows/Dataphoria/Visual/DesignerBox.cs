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
	public abstract class ShadowBox : Control
	{
		/// <summary> Milliseconds between two steps of the shadow's fade, not a size: not a design dot count. </summary>
		public const int FadeInterval = 50;

		/// <summary>
		/// The number of one-dot lines the shadow under a box is drawn with, and so its thickness in device dots.
		/// </summary>
		/// <remarks>
		/// NOTE: accepted tradeoff - a depth is left at device dots on every display, so a shadow two dots deep at
		/// 100 % is two dots deep at 200 % as well, and reads as a hairline there.  That is the tradeoff the control
		/// library's one- and two-dot borders carry (docs/architecture/high-resolution.md), and there are two reasons
		/// here: the depth is also the number of <see cref="FadeInterval"/> steps the fade animation takes, so
		/// converting it would make the animation twice as long on a 200 % display; and <see cref="MaxDepth"/> is what
		/// <see cref="DisplayRectangle"/> holds back for the shadow, which is text room rather than shadow room.
		/// </remarks>
		public const int DefaultNormalDepth = 2;

		public static Color CShadowColor = Color.Black;

		public ShadowBox()
		{
			SuspendLayout();

			SetStyle(ControlStyles.AllPaintingInWmPaint, true);
			SetStyle(ControlStyles.Opaque, false);
			SetStyle(ControlStyles.ResizeRedraw, true);
			SetStyle(ControlStyles.SupportsTransparentBackColor, true);
			SetStyle(ControlStyles.UserPaint, true);
			SetStyle(ControlStyles.ContainerControl, true);
			BackColor = Color.Transparent;
			_surfaceColor = Color.White;
			_normalDepth = DefaultNormalDepth;
			_depth = _normalDepth;
			_targetDepth = _depth;

			ResumeLayout(false);
		}

		private Color _surfaceColor;
		public Color SurfaceColor
		{
			get { return _surfaceColor; }
			set
			{
				if (value != _surfaceColor)
				{
					_surfaceColor = value;
					Invalidate();
					SurfaceColorChanged();
				}
			}
		}

		protected virtual void SurfaceColorChanged() {}

		private System.Windows.Forms.Timer _fadeTimer;
		
		private int _depth;
		public int Depth { get { return _depth; } }

		private int _targetDepth;

		private int _maxDepth = 5;
		public int MaxDepth
		{
			get { return _maxDepth; }
			set
			{
				if (_maxDepth != value)
				{
					_maxDepth = value;
					PerformLayout();
					Invalidate();
				}
			}
		}

		private int _normalDepth;
		public int NormalDepth
		{
			get { return _normalDepth; }
			set
			{
				if (value > _maxDepth)
					value = _maxDepth;
				if (_depth == _normalDepth)
					MakeDepth(value);
				_normalDepth = value;
			}
		}

		public void MakeDepth(int depth)		//I've always wanted to say that!
		{
			if (depth != _targetDepth)
			{
				_targetDepth = depth;
				if (!IsHandleCreated)
					_depth = _targetDepth;
				else
				{
					StartFadeTimer();
					FadeStep();
				}
			}
		}

		private void StartFadeTimer()
		{
			if (_fadeTimer == null)
			{
				_fadeTimer = new System.Windows.Forms.Timer();
				_fadeTimer.Interval = FadeInterval;
				_fadeTimer.Enabled = true;
				_fadeTimer.Tick += new EventHandler(FadeTimerTick);
			}
		}

		private void FadeStep()
		{
			if (_targetDepth > _depth)
				_depth++;
			else
				_depth--;

			if (_depth == _targetDepth)
			{
				_fadeTimer.Dispose();
				_fadeTimer = null;
			}

			Invalidate(false);
			Update();
		}

		private void FadeTimerTick(object sender, EventArgs args)
		{
			FadeStep();
		}

		protected void DrawShadowBox(Graphics graphics, Rectangle LBounds)
		{
			if (_depth > 0)
			{
				using (Pen pen = new Pen(CShadowColor))
				{
					Point corner = new Point(LBounds.Right, LBounds.Bottom);
					// Draw shadow
					for (int fade = 1; fade <= _depth; fade++)
					{
						pen.Color = Color.FromArgb(170 - (150 / fade), CShadowColor);
						graphics.DrawLines(pen, new Point[] {new Point(corner.X, LBounds.Top), corner, new Point(LBounds.Left, corner.Y)});
						corner.X--;
						corner.Y--;
					}
				}
			}
		}

		public override Rectangle DisplayRectangle
		{
			get
			{
				Rectangle bounds = base.DisplayRectangle;
				bounds.Width -= _maxDepth;
				bounds.Height -= _maxDepth;
				return bounds;
			}
		}
	}
	
	public class FloatingBox : ShadowBox, IZoomable
	{
		/// <summary> The size a box is given before anything has laid it out, in design dots. </summary>
		/// <remarks> Every surface in this assembly assigns a box's bounds from its own arithmetic as soon as it lays
		/// out, so this is what a box drawn by nothing comes out at rather than what the plan diagram shows. </remarks>
		public static readonly Size DefaultBoxSize = new Size(120, 25);

		public FloatingBox()
		{
			SuspendLayout();
			Size = DAE.Client.Controls.DisplayScale.Dots(DefaultBoxSize);
			SetStyle(ControlStyles.FixedHeight, true);
			SetStyle(ControlStyles.FixedWidth, true);
			SetStyle(ControlStyles.Selectable, true);
			SetStyle(ControlStyles.DoubleBuffer, true);
			ForeColor = Color.Navy;
			_highlightColor = Color.Blue;
			ResumeLayout(false);
		}

		private Color _highlightColor;
		public Color HighlightColor
		{
			get { return _highlightColor; }
			set
			{
				_highlightColor = value;
				if (_highlight)
					Invalidate();
			}
		}

		private float _roundRadius = 0f;
		public float RoundRadius
		{
			get { return _roundRadius; }
			set
			{
				if (_roundRadius != value)
				{
					_roundRadius = value;
					Invalidate();
				}
			}
		}

		public override Rectangle DisplayRectangle
		{
			get
			{
				Rectangle bounds = base.DisplayRectangle;
				bounds.Inflate(-1, -1);	// Account for border
				return bounds;
			}
		}

		private bool _highlight;
		public bool Highlight
		{
			get { return _highlight; }
			set
			{
				if (_highlight != value)
				{
					_highlight = value;
					Invalidate(false);
				}
			}
		}

		protected override void OnPaint(PaintEventArgs args)
		{
			Rectangle rect = base.DisplayRectangle;

			Rectangle shadowRect = rect;
			shadowRect.X += Depth;
			shadowRect.Y += Depth;

			using (Pen pen = new Pen(CShadowColor))
			{
				using (SolidBrush brush = new SolidBrush(SurfaceColor))
				{
					if (_roundRadius > 0)
					{
						// Draw shadow
						brush.Color = Color.FromArgb(((MaxDepth - Depth) * (100 / MaxDepth)) + 127, CShadowColor);
						using (GraphicsPath path = GraphicsUtility.GetRoundedRectPath(shadowRect, _roundRadius))
							args.Graphics.FillPath(brush, path);

						brush.Color = SurfaceColor;

						using (GraphicsPath path = GraphicsUtility.GetRoundedRectPath(rect, _roundRadius))
						{
							// Fill the inside
							args.Graphics.FillPath(brush, path);

							// Draw outline
							if (_highlight)
								pen.Color = _highlightColor;
							else
								pen.Color = ForeColor;
							args.Graphics.DrawPath(pen, path);
						}
					}
					else
					{
						DrawShadowBox(args.Graphics, shadowRect);

						// Fill the inside
						args.Graphics.FillRectangle(brush, rect);

						// Draw outline
						if (_highlight)
							pen.Color = _highlightColor;
						else
							pen.Color = ForeColor;
						args.Graphics.DrawRectangle(pen, rect);
					}
				}
			}
			// Adjust the clipping rect for descendant rendering

			rect.Inflate(-1, -1);
			args.Graphics.SetClip(rect, System.Drawing.Drawing2D.CombineMode.Intersect);
		}


		#region ZoomIn & ZoomOut

		public virtual bool CanZoomIn()
		{
			return false;
		}

		public virtual void ZoomIn()
		{
		}

		public virtual bool CanZoomOut()
		{
			return false;
		}

		public virtual void ZoomOut()
		{
		}

		protected override void OnDoubleClick(EventArgs args)
		{
			base.OnDoubleClick(args);
			if (CanZoomIn())
				ZoomIn();
		}

		#endregion
	}

	public class DesignerBox : FloatingBox
	{
		protected override void OnEnter(EventArgs args)
		{
			base.OnEnter(args);
			MakeDepth(MaxDepth);
		}

		protected override void OnLeave(EventArgs args)
		{
			base.OnLeave(args);
			MakeDepth(NormalDepth);
		}

		protected override void OnClick(EventArgs args)
		{
			base.OnClick(args);
			Focus();
		}

		protected override void OnMouseEnter(EventArgs args)
		{
			base.OnMouseEnter(args);
			Highlight = true;
		}

		protected override void OnMouseLeave(EventArgs args)
		{
			base.OnMouseLeave(args);
			Highlight = false;
		}
	}

	public class TextDesignerBox : DesignerBox
	{
		/// <summary> The design dot counts <see cref="TextHPadding"/> and <see cref="TextVPadding"/> start at. </summary>
		/// <remarks> The text itself is measured from the live font, which carries the display's resolution, so these
		/// two have to be converted or the gap around a 32-dot line of text stays the one chosen for a 16-dot one. </remarks>
		public const int DefaultTextHPadding = 4;
		public const int DefaultTextVPadding = 2;

		public TextDesignerBox()
		{
			SetStyle(ControlStyles.CacheText, true);
		}

		private VerticalAlignment _textVAlign = VerticalAlignment.Middle;
		public VerticalAlignment TextVAlign
		{
			get { return _textVAlign; }
			set
			{
				if (_textVAlign != value)
				{
					_textVAlign = value;
					Invalidate();
				}
			}
		}

		/// <remarks> Device dots, defaulted from the design dot count above; a value assigned here is already in
		/// device dots. </remarks>
		private int _textVPadding = DAE.Client.Controls.DisplayScale.Dots(DefaultTextVPadding);
		public int TextVPadding
		{
			get { return _textVPadding; }
			set
			{
				if (_textVPadding != value)
				{
					_textVPadding = value;
					Invalidate();
				}
			}
		}

		private HorizontalAlignment _textHAlign = HorizontalAlignment.Center;
		public HorizontalAlignment TextHAlign
		{
			get { return _textHAlign; }
			set
			{
				if (_textHAlign != value)
				{
					_textHAlign = value;
					Invalidate();
				}
			}
		}

		/// <remarks> Device dots, as <see cref="TextVPadding"/> is.  NOTE: nothing reads this one - the text is drawn
		/// across the whole of <see cref="GetTextBounds"/>, which insets nothing horizontally - and it is converted
		/// anyway, so that the pair cannot end up on two different scales the first time something does. </remarks>
		private int _textHPadding = DAE.Client.Controls.DisplayScale.Dots(DefaultTextHPadding);
		public int TextHPadding
		{
			get { return _textHPadding; }
			set
			{
				if (_textHPadding != value)
				{
					_textHPadding = value;
					Invalidate();
				}
			}
		}

		/// <summary> Returns the total, padded area for the text. </summary>
		protected virtual Rectangle GetTextBounds()
		{
			Rectangle bounds = DisplayRectangle;
			switch (_textVAlign)
			{
				case VerticalAlignment.Top : return new Rectangle(bounds.X, bounds.Y + _textVPadding, bounds.Width, Font.Height);
				case VerticalAlignment.Middle : return new Rectangle(bounds.X, bounds.Y + (bounds.Height / 2) - (Font.Height / 2), bounds.Width, Font.Height);
				default : return new Rectangle(bounds.X, bounds.Bottom - _textVPadding - Font.Height, bounds.Width, Font.Height);
			}
		}

		protected override void OnPaint(PaintEventArgs args)
		{
			base.OnPaint(args);

			using (SolidBrush brush = new SolidBrush(Highlight ? HighlightColor : ForeColor))
			{
				args.Graphics.DrawString
				(
					Text, 
					Font, 
					brush,
					GetTextBounds(),
					GetStringFormat()
				);
			}
		}

		private StringFormat _stringFormat;
		protected virtual StringFormat GetStringFormat()
		{
			if (_stringFormat == null)
			{
				_stringFormat = new StringFormat();
				_stringFormat.Trimming = StringTrimming.EllipsisCharacter;
			}
			switch (_textHAlign)
			{
				case HorizontalAlignment.Left : _stringFormat.Alignment = StringAlignment.Near; break;
				case HorizontalAlignment.Center : _stringFormat.Alignment = StringAlignment.Center; break;
				case HorizontalAlignment.Right : _stringFormat.Alignment = StringAlignment.Far; break;
			}
			return _stringFormat;
		}
	}

	public enum VerticalAlignment
	{
		Top,
		Middle,
		Bottom
	}

	public sealed class GraphicsUtility
	{
		public static GraphicsPath GetRoundedRectPath(Rectangle bounds, float radius)
		{
			GraphicsPath result;
			if (radius >= (Math.Min(bounds.Width, bounds.Height) / 2))
				result = GetCapsulePath(bounds);
			else
			{
				result = new GraphicsPath();
				if (radius <= 0f)
					result.AddRectangle(bounds);
				else
				{
					float diameter = radius * 2f;
					RectangleF arcRect = new RectangleF((PointF)bounds.Location, new SizeF(diameter, diameter));
				
					result.AddArc(arcRect, 180, 90);
					arcRect.X = bounds.Right - diameter;
					result.AddArc(arcRect, 270, 90);
					arcRect.Y = bounds.Bottom - diameter;
					result.AddArc(arcRect, 0, 90);
					arcRect.X = bounds.X;
					result.AddArc(arcRect, 90, 90);

				}
				result.CloseFigure();
			}
			return result;
		}

		private static GraphicsPath GetCapsulePath(Rectangle bounds)
		{
			GraphicsPath result = new GraphicsPath();
			if (bounds.Width > bounds.Height)
			{
				float diameter = bounds.Height;
				RectangleF arcRect = new RectangleF((PointF)bounds.Location, new SizeF(diameter, diameter));
				result.AddArc(arcRect, 90, 180);
				arcRect.X = bounds.Right - diameter;
				result.AddArc(arcRect, 270, 180);
			}
			else if (bounds.Height < bounds.Width)
			{
				float diameter = bounds.Width;
				RectangleF arcRect = new RectangleF((PointF)bounds.Location, new SizeF(diameter, diameter));
				result.AddArc(arcRect, 180, 180);
				arcRect.Y = bounds.Bottom - diameter;
				result.AddArc(arcRect, 0, 180);
			}
			else
			{
				result.AddEllipse(bounds);
			}
			result.CloseFigure();
			return result;
		}
	}
}
