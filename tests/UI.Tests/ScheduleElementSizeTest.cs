/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Drawing;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A statement that the scheduling calendar can share a form with other elements: a <see cref="Column"/> holding
	/// one <see cref="ScheduleDayGrouped"/> hands it a usable height, whether the column has more room than the element
	/// prefers or less than it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Against the shipped code it was handed nothing at all. The element overrode none of <c>Element</c>'s three size
	/// members, so its natural, minimum and maximum size were all <c>Element</c>'s zero plus its own four margins; a
	/// container weights each child's share of the space by that child's natural size and clamps the share to the
	/// child's maximum, so a schedule inside one was laid out at a height of zero, and only a form - which hands its
	/// root element the whole client rectangle whatever it asked for - showed a schedule at all.
	/// </para>
	/// <para>
	/// Both cases read the three size members on a node that was never activated, which is deliberate and is why
	/// <c>ScheduleDayGrouped.InternalMaxSize</c> may not be the <c>Screen.FromControl(Control)</c> idiom its siblings
	/// use - there is no control to ask on a dormant node, and that form throws there. The one member that does need a
	/// host is <c>InternalLayout</c>, which assigns to the <c>ElementHost</c> that activation creates, so
	/// <see cref="RecordingSchedule"/> records the rectangle instead: the spy is on that one member and the members
	/// under test are the shipped ones.
	/// </para>
	/// <para>
	/// The expected heights are design dots, which are device dots here: this assembly is pinned at 96 dots per inch
	/// (<see cref="WindowsFormsSetUp"/>), so <c>DisplayScale</c> is the identity.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ScheduleElementSizeTest
	{
		/// <summary> The schedule element with its one host-dependent member replaced by a recorder; see the fixture's
		/// remarks. </summary>
		private class RecordingSchedule : ScheduleDayGrouped
		{
			public Rectangle LaidOutTo;

			protected override void InternalLayout(Rectangle bounds)
			{
				LaidOutTo = bounds;
			}
		}

		/// <summary> What the element takes out of the height handed to the column: its own default top and bottom
		/// margins, of two design dots each. The column itself takes nothing - <c>ContainerElement</c> defaults all four
		/// of its margins to zero. </summary>
		private const int ElementMargins = 4;

		/// <summary>
		/// A column with more room than the element prefers gives it the room: the whole of the column's height, less
		/// the element's own margins. The shipped element was given a height of zero here.
		/// </summary>
		[Test]
		public void AColumnTallerThanTheElementGivesItTheWholeHeight()
		{
			Assert.That(LayOutOneScheduleInAColumn(877, 441).Height, Is.EqualTo(441 - ElementMargins));
		}

		/// <summary>
		/// A column with less room than the element prefers shrinks it to what there is, rather than laying it out at
		/// its preferred height and overflowing the column. That is what the minimum size being a floor below the
		/// natural size buys: an element whose minimum is its natural size - which is what leaving
		/// <c>InternalMinSize</c> alone inherits - is laid out at its natural size whatever the container has room for.
		/// </summary>
		[Test]
		public void AColumnShorterThanTheElementShrinksIt()
		{
			Rectangle laidOutTo = LayOutOneScheduleInAColumn(877, 200);
			Assert.That(laidOutTo.Height, Is.EqualTo(200 - ElementMargins));
			Assert.That(laidOutTo.Height, Is.LessThan(ScheduleDayGrouped.NaturalHeight), "the element was laid out at its preferred height inside a column with less room than that, so it hangs out of the column");
		}

		/// <summary> Lays a column of the given size out over one schedule element, and answers the rectangle the
		/// element was handed. </summary>
		private static Rectangle LayOutOneScheduleInAColumn(int width, int height)
		{
			using (Column column = new Column())
			{
				RecordingSchedule schedule = new RecordingSchedule();
				column.Children.Add(schedule);
				column.Layout(new Rectangle(0, 0, width, height));
				return schedule.LaidOutTo;
			}
		}
	}
}
