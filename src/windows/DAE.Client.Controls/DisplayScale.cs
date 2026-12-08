/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Alphora.Dataphor.DAE.Client.Controls
{
	/// <summary> Converts a design dot count to the dots of the display this process draws on. </summary>
	/// <remarks>
	/// <para>A size written as a fixed number of dots - in this source, or in a form document's MarginLeft, ImageWidth or
	/// PixelWidth - means "a dot on a 96 dots-per-inch display", because that is the display every such number in this
	/// code base was chosen for. While the client was resolution-unaware Windows drew it into a 96 dots-per-inch buffer
	/// and stretched the result, so those numbers came out at the display's own scale for free. The client is now
	/// resolution-aware, so each one has to be converted here instead, which is what keeps a form looking the way its
	/// author drew it.</para>
	/// <para>Only a design dot count goes through this. A size measured from a font or read from a system metric
	/// (SystemInformation.SmallIconSize, Control.Font.Height, a scroll bar width) already carries the display's
	/// resolution, and scaling one of those again would double-count it.</para>
	/// </remarks>
	public static class DisplayScale
	{
		/// <summary> The resolution a design dot count is written for. </summary>
		public const int DesignDotsPerInch = 96;

		// NOTE: one scale for the process, resolved once. That is correct for the SystemAware mode the client declares,
		// where every window gets the system resolution by definition, and wrong for a per-monitor-aware process, where
		// two windows can be at different resolutions at the same time. The replacement is a scale taken from the form an
		// element belongs to rather than from the process; feat-windows-client-per-monitor-dpi owns that change. There is
		// deliberately no second code path for it here - nothing would keep it alive.
		private static readonly double _factor = ResolveFactor();

		private static double ResolveFactor()
		{
			// DeviceDpi answers without creating a window handle, and in a resolution-unaware process it answers 96, which
			// is what makes this the identity there. Both shipped programs are resolution-aware now, so the identity case
			// is a host that is not - a custom C# host, or this library's own test assembly, which is pinned at 96.
			using (Control control = new Control())
				return control.DeviceDpi / (double)DesignDotsPerInch;
		}

		/// <summary> The display's dots per inch over 96; exactly 1.0 in a resolution-unaware process. </summary>
		public static double Factor
		{
			get { return _factor; }
		}

		/// <summary> Converts a design dot count to device dots. </summary>
		public static int Dots(int designDots)
		{
			return Dots(designDots, _factor);
		}

		/// <summary> Converts a design dot count to device dots at a given scale. </summary>
		/// <remarks> A value of zero or less is returned unchanged: in this code base a non-positive size is a sentinel
		/// ("not set", or "-1 means use the image's own size") rather than a measure, and scaling one would change what it
		/// means. Rounding is half away from zero, and a scale of 1.0 is exactly the identity. The scale is a parameter
		/// here so that the rule can be exercised away from this process's own resolution, and because the per-monitor
		/// work named above needs the same rule applied to a scale taken from a form rather than from the process. </remarks>
		public static int Dots(int designDots, double factor)
		{
			if (designDots <= 0)
				return designDots;
			return (int)Math.Round(designDots * factor, MidpointRounding.AwayFromZero);
		}

		/// <summary> Converts a design dot size to device dots, component by component. </summary>
		public static Size Dots(Size designDots)
		{
			return new Size(Dots(designDots.Width), Dots(designDots.Height));
		}

		/// <summary> The client size to assign a window that is to be <paramref name="width"/> by
		/// <paramref name="height"/> dots across at 96 dots per inch. </summary>
		/// <remarks>
		/// <para>A window laid out in absolute coordinates states how big it is, and that number is a design dot count
		/// like every other fixed size here. Stating it as <see cref="Control.Size"/> gets it wrong, because an outer size
		/// has the non-client chrome inside it - the window border and the caption bar - and Windows has already sized
		/// that chrome for the display by the time the number is assigned: the same 300 by 200 therefore leaves a smaller
		/// drawable area at a higher resolution, and that smaller area is what the one AutoScaleMode.Dpi pass then
		/// multiplies. Converting the outer size instead is not open either, the chrome not being linear in the
		/// resolution: measured 2026-12-08, a dialog of this kind has 16 by 39 dots of chrome at 96 dots per inch and 26
		/// by 71 at 192. So a window states what its drawable area is to be, and this is the conversion from the one
		/// number to the other.</para>
		/// <para>AdjustWindowRectExForDpi grows an empty rectangle by the chrome a window of a given style would have at
		/// a given resolution, and the resolution asked for here is always <see cref="DesignDotsPerInch"/> - the
		/// resolution a design dot count is written for - rather than the display's, which is the whole point: what comes
		/// back is a client size in design dots, for the scale pass to multiply like any other coordinate in the form.
		/// The window's own <see cref="CreateParams"/> is a parameter rather than taken from a <see cref="Form"/> because
		/// <c>Control.CreateParams</c> is protected: only the form itself can read its own, so it passes the object in -
		/// the whole object rather than the two style words it holds, which leaves no argument order for a caller to get
		/// wrong. A false answer cannot arise from valid arguments, and a guessed chrome would quietly restore the defect
		/// this exists to prevent, so one throws rather than falling back.</para>
		/// <para>The chrome is always asked for without a menu bar, and that is not an omission. A native menu bar is
		/// unreachable in this framework - <c>Form.Menu</c> and <c>MainMenu</c> are among the .NET 10 members that
		/// compile and then throw - and a <c>MenuStrip</c> is an ordinary child control sitting inside the client area.
		/// <c>Form.SizeFromClientSize</c>, the framework's own conversion in the other direction, likewise asks for a
		/// menu-less chrome whatever the form carries, so a menu-less chrome is what makes this its exact inverse:
		/// measured 2026-12-08, asking for one with a menu bar leaves a form 20 dots shorter than the size asked for,
		/// and does so for a form carrying a <c>MenuStrip</c> just the same.</para>
		/// </remarks>
		public static Size ClientSizeForWindow(CreateParams parameters, int width, int height)
		{
			NativeMethods.RECT chrome = NativeMethods.RECT.EmptyRECT();
			if (!UnsafeNativeMethods.AdjustWindowRectExForDpi(ref chrome, parameters.Style, false, parameters.ExStyle, DesignDotsPerInch))
				throw new Win32Exception();
			return new Size(width - (chrome.right - chrome.left), height - (chrome.bottom - chrome.top));
		}

		/// <summary> Grows an icon list to the display's resolution, keeping the icons it holds. </summary>
		/// <remarks>
		/// <para>An ImageList does not scale itself - its ImageSize reads 16 by 16 whatever the display's resolution is -
		/// so a list of 16-dot icons is drawn at a quarter of its area on a 200 % display. There are no larger assets to
		/// load, so the icons are stretched, which is exactly as sharp as the client has always drawn them.</para>
		/// <para>Measured on .NET 10: once the list's native handle exists, assigning a different ImageSize <em>empties</em>
		/// the collection - two 16-dot images resized to 32 come back with a count of zero. The handle exists as soon as an
		/// ImageStream is assigned or the list is attached to a control whose own handle has been created, which is both of
		/// the lists this is called for, so the images have to be taken out first and put back afterwards. (A detached list
		/// with no handle keeps them, and the condition has nothing to do with the display's resolution.) Each image comes
		/// back out of the collection as a fresh bitmap, so this disposes of them once the list has copied them in.</para>
		/// <para>Taking the images out is also what makes the put-back safe for a list with no handle yet: reading an image
		/// creates the handle, so by the time the size is assigned the collection is emptied either way and the images cannot
		/// come back twice. Measured 2026-11-29 on a list populated image by image and never shown: two images in, two out.</para>
		/// </remarks>
		public static void ScaleImageList(ImageList list)
		{
			ResizeImageList(list, Dots(list.ImageSize));
		}

		/// <summary> Resizes an icon list to a given size, keeping the icons it holds; see <see cref="ScaleImageList"/>
		/// for why the images have to be taken out and put back. </summary>
		public static void ResizeImageList(ImageList list, Size size)
		{
			if (size == list.ImageSize)
				return;

			// The names a designer file records with SetKeyName come out and go back with the images, and the collection is
			// cleared between the two: assigning the size empties the images but leaves one name entry per image behind, so
			// putting the images back appends to those rather than replacing them, and a list of two comes out with two icons
			// and four names - the second icon answering to the first's name and two entries belonging to no icon at all
			// (DisplayScaleTest in tests/UI.Tests measures it). The only named icons in either program are the development
			// environment's object tree, and nothing looks one up by name, which is why nothing noticed; a list handed to this
			// has to come back the list it was.
			Image[] images = new Image[list.Images.Count];
			string[] keyNames = new string[images.Length];
			try
			{
				StringCollection keys = list.Images.Keys;
				for (int index = 0; index < images.Length; index++)
				{
					images[index] = list.Images[index];
					keyNames[index] = index < keys.Count ? keys[index] : String.Empty;
				}
				list.Images.Clear();
				list.ImageSize = size;
				for (int index = 0; index < images.Length; index++)
				{
					list.Images.Add(images[index]);
					list.Images.SetKeyName(index, keyNames[index]);
				}
			}
			finally
			{
				foreach (Image image in images)
					if (image != null)
						image.Dispose();
			}
		}
	}
}
