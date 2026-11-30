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
	/// The two parts of the design-dot conversion that a resolution-unaware process cannot show: the arithmetic rule,
	/// and that resizing an icon list keeps the icons and the names it holds.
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
	}
}
