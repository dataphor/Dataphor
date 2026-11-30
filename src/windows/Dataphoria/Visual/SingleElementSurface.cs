/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Windows.Forms;

namespace Alphora.Dataphor.Dataphoria.Visual
{
	public class SingleElementSurface : Surface
	{
		/// <summary> The design dot count <see cref="BorderSize"/> starts at, which was the whole of it before the
		/// display's resolution came into this. </summary>
		public const int DefaultBorderSize = 10;

		public SingleElementSurface(object element, IElementDesigner designer)
		{
			SuspendLayout();

			_element = element;
			_designer = designer;
			Controls.Add((Control)designer);

			ResumeLayout(false);
		}

		private object _element;
		public object Element { get { return _element; } }

		private IElementDesigner _designer;
		public IElementDesigner Designer { get { return _designer; } }

		/// <summary> The margin the surface leaves around its one element, in device dots. </summary>
		/// <remarks> The default is ten design dots converted for the display, so a zoomed-in plan node sits as far
		/// inside the surface as it did when Windows stretched the whole program.  A value assigned here is already in
		/// device dots. </remarks>
		private int _borderSize = DAE.Client.Controls.DisplayScale.Dots(DefaultBorderSize);
		public int BorderSize
		{
			get { return _borderSize; }
			set 
			{
				if (value < 0)
					value = 0;
				// Was "==", so every assignment of a different size was discarded and only an assignment of the size it
				// already held did anything.  Nothing in the program assigns this, which is why nobody met it.
				if (_borderSize != value)
				{
					_borderSize = value;
					PerformLayout();
				}
			}
		}

		protected override void OnLayout(System.Windows.Forms.LayoutEventArgs args)
		{
			Rectangle bounds = DisplayRectangle;
			bounds.Inflate(-_borderSize, -_borderSize);
			_designer.Bounds = bounds;

			base.OnLayout(args);
		}
	}
}
