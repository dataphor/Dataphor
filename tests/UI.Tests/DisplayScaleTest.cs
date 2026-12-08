/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The three parts of the design-dot conversion that a resolution-unaware process cannot show: the arithmetic rule,
	/// that resizing an icon list keeps the icons and the names it holds, and that the client size answered for an outer
	/// size recovers that outer size exactly.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This assembly is deliberately pinned at 96 dots per inch (<see cref="WindowsFormsSetUp"/>), where
	/// <see cref="DisplayScale.Dots(int)"/> is the identity and resizing an icon list to its own size does nothing. So
	/// the geometry pass in <c>WindowsFormConstructionTest</c> - which is what proves the whole client still lays out
	/// exactly as it did before anything was converted - says nothing about either of these, and neither would a case
	/// that called the one-argument conversion here. Both are therefore exercised at an explicit scale.
	/// </para>
	/// <para>
	/// What makes them worth a pass: each is wrong only in a way nothing else here would notice. The sentinel rule
	/// carries the meaning of <c>imagewidth="-1"</c> - "use the image's own size" - which a plain multiply would turn
	/// into -2 and then into a size, visible only on a customer's high-resolution display. And an <c>ImageList</c>
	/// whose <c>ImageSize</c> is simply assigned a larger value comes back <em>empty</em> once its native handle
	/// exists, which would blank the icons in the error list and the connection dialog.
	/// </para>
	/// <para>
	/// The handle is what the second case has to arrange, and it is the part that was nearly got wrong: a detached
	/// <c>ImageList</c> with no handle keeps its images across the assignment, so a case that forgot to create one
	/// would pass against an implementation that just assigns the size. The handle exists in every place this is called
	/// from - assigning an <c>ImageStream</c> creates it - so the case creates one too, and names its icons after it in
	/// the order those files do. None of this depends on the display's resolution; only the arithmetic above does.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class DisplayScaleTest
	{
		[Test]
		public void TheConversionIsTheIdentityAtOneAndRoundsHalvesAwayFromZero()
		{
			// A scale of 1.0 - what a resolution-unaware process has - must not move anything, rounding included.
			foreach (int designDots in new int[] { 1, 2, 3, 4, 6, 10, 12, 16, 19, 26, 90, 100, 220, 310, 415 })
				Assert.That(DisplayScale.Dots(designDots, 1.0), Is.EqualTo(designDots), "design dots " + designDots + " at 1.0");

			// Zero and below are sentinels, not measures: -1 on an image element means "use the image's own size".
			foreach (double factor in new double[] { 1.0, 1.25, 1.5, 2.0 })
			{
				Assert.That(DisplayScale.Dots(0, factor), Is.EqualTo(0), "zero at " + factor);
				Assert.That(DisplayScale.Dots(-1, factor), Is.EqualTo(-1), "the -1 sentinel at " + factor);
			}

			// Whole multiples, and halves away from zero rather than to even - 1.5 and 7.5 go up, not to 2 and 8 by
			// different rules.
			Assert.That(DisplayScale.Dots(2, 2.0), Is.EqualTo(4));
			Assert.That(DisplayScale.Dots(90, 2.0), Is.EqualTo(180));
			Assert.That(DisplayScale.Dots(1, 1.5), Is.EqualTo(2));
			Assert.That(DisplayScale.Dots(3, 1.5), Is.EqualTo(5));
			Assert.That(DisplayScale.Dots(5, 1.5), Is.EqualTo(8));
			Assert.That(DisplayScale.Dots(2, 1.25), Is.EqualTo(3));

			// The size overload converts each component on its own, so a sentinel in one of them survives.
			Assert.That(DisplayScale.Dots(new Size(2, 3)), Is.EqualTo(new Size(DisplayScale.Dots(2), DisplayScale.Dots(3))));
			Assert.That(DisplayScale.Dots(new Size(-1, -1)), Is.EqualTo(new Size(-1, -1)));
		}

		/// <summary>
		/// The client size <see cref="DisplayScale.ClientSizeForWindow"/> answers for an outer size, once assigned to a
		/// window of that style, leaves the window exactly the outer size that was asked for.
		/// </summary>
		/// <remarks>
		/// That identity is the whole of what the fix for <c>bug-design-dialog-sized-by-its-outer-size</c> rests on: the
		/// two design-time dialogs keep publishing the outer size they were drawn for and assign the client size that
		/// follows from it, so a reader has to be able to rely on the one being recoverable from the other. It is asserted
		/// as a round trip rather than against the 16-by-39 of chrome this was measured against, because a Windows theme
		/// with thicker borders changes that number and must not fail this - and because the round trip is what says the
		/// conversion agrees with the one Windows Forms itself does when it turns a client size into a window size.
		/// No handle is created: a form computes its size from its client size before it has one, which is exactly where
		/// the two dialogs assign theirs - inside the constructor, before the scale pass runs.
		/// </remarks>
		[Test]
		public void TheClientSizeForAWindowLeavesItTheOuterSizeAskedFor()
		{
			using (StyleBearingForm form = new StyleBearingForm())
			{
				// The two design-time dialogs' own published sizes first, then three more for shape.
				foreach (Size outer in new Size[] { new Size(300, 200), new Size(323, 300), new Size(200, 150), new Size(640, 480), new Size(1024, 768) })
				{
					CreateParams parameters = form.WindowCreateParams;
					form.ClientSize = DisplayScale.ClientSizeForWindow(parameters.Style, parameters.ExStyle, false, outer.Width, outer.Height);
					Assert.That(form.Size, Is.EqualTo(outer), "the window size left by the client size answered for " + outer);
				}
			}
		}

		[Test]
		public void ResizingAnIconListKeepsItsIconsAndTheirNames()
		{
			using (ImageList list = new ImageList())
			{
				list.ImageSize = new Size(16, 16);
				using (Bitmap source = new Bitmap(16, 16))
				{
					source.SetPixel(3, 3, Color.Red);
					list.Images.Add(new Bitmap(source));
					list.Images.Add(new Bitmap(source));
				}

				// Create the native list: without it the assignment inside keeps the images on its own and the case proves
				// nothing. Verified both ways - with the images not taken out and put back, this case fails here.
				IntPtr handle = list.Handle;
				Assert.That(handle, Is.Not.EqualTo(IntPtr.Zero));

				// The names after the handle, which is the order a designer file writes them in - an ImageStream assignment
				// creates the handle and the SetKeyName calls follow it. One named icon and one unnamed, as those files mix.
				list.Images.SetKeyName(0, "Tables.png");
				list.Images.SetKeyName(1, "");

				DisplayScale.ResizeImageList(list, new Size(32, 32));

				Assert.That(list.ImageSize, Is.EqualTo(new Size(32, 32)));
				Assert.That(list.Images.Count, Is.EqualTo(2), "a straight assignment to ImageSize empties the collection");
				// The names are part of what the list holds, and one entry per icon: putting the icons back without clearing
				// the collection first left this list two icons and four names, the second icon answering to the first's.
				Assert.That(list.Images.Keys.Count, Is.EqualTo(2), "one name per icon");
				Assert.That(list.Images.Keys[0], Is.EqualTo("Tables.png"));
				Assert.That(list.Images.Keys[1], Is.EqualTo(String.Empty));
				Assert.That(list.Images.IndexOfKey("Tables.png"), Is.EqualTo(0));
				using (Image stretched = list.Images[0])
				using (Bitmap first = new Bitmap(stretched))
				{
					Assert.That(first.Size, Is.EqualTo(new Size(32, 32)));
					// The marked pixel moved with the stretch rather than the image coming back blank.
					Assert.That(first.GetPixel(6, 6).R, Is.GreaterThan(200), "the marked pixel at twice its coordinates");
				}
			}
		}

		/// <summary>
		/// A window that tells a case its own style. <c>Control.CreateParams</c> is protected, which is why
		/// <see cref="DisplayScale.ClientSizeForWindow"/> takes the style pair rather than a form: only a form can read
		/// its own, and the two dialogs that call it do exactly this from inside their constructors.
		/// </summary>
		private class StyleBearingForm : Form
		{
			public CreateParams WindowCreateParams
			{
				get { return CreateParams; }
			}
		}
	}
}
