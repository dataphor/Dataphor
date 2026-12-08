/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The two things about the calendar a date lookup drops down - <see cref="CalendarPopup"/> - that only a popup
	/// which has actually been shown can answer: that the calendar it holds fits inside it, and that a lookup at the
	/// bottom of the screen gets its calendar beside it rather than at the top of the screen.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Both cases show the popup, because a <see cref="MonthCalendar"/> reports a placeholder size until it has a
	/// window of its own and only then asks Windows how wide a month really is. The construction pass's handle dance
	/// (<see cref="ControlConstruction"/>) does not give it one - see the <c>NOTE:</c> there - so neither of these is
	/// something that pass could have caught, and that is the second reason both defects were invisible. A
	/// <c>Show()</c> is enough on its own; measured 2026-12-08, draining the message queue afterwards adds nothing.
	/// </para>
	/// <para>
	/// Neither case asserts a pixel size, and no case here may. The size a calendar settles at depends on the display's
	/// scaling <em>and</em> on whether the process has visual styles: measured 2026-12-08, the four combinations of 96
	/// and 192 dots per inch with styles and without give four different sizes, of which this assembly is one - it is
	/// pinned at 96 and has no styles (<see cref="WindowsFormsSetUp"/>), and the shipped code was 20 pixels short at
	/// the bottom here against 31 by 7 short in the real client. So what is asserted is containment and adjacency,
	/// which hold in all four.
	/// </para>
	/// <para>
	/// The popup closes itself when it is deactivated, so each case reads the geometry it is about straight after the
	/// <c>Show()</c> and asserts against what it read.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class CalendarPopupGeometryTest
	{
		/// <summary>
		/// The whole calendar is inside the window that holds it. Against the shipped code the popup was sized from the
		/// calendar's placeholder size and never looked again, so a column of days and the Today line were outside it.
		/// </summary>
		[Test]
		public void TheCalendarFitsInsideThePopupThatHoldsIt()
		{
			using (Form host = NewOffscreenHost())
			{
				Rectangle calendarBounds;
				Size clientSize;

				using (CalendarPopup popup = new CalendarPopup(host))
				{
					popup.Show();
					calendarBounds = TheCalendarOf(popup).Bounds;
					clientSize = popup.ClientSize;
				}

				Assert.That
				(
					new Rectangle(Point.Empty, clientSize).Contains(calendarBounds),
					Is.True,
					"the calendar is " + calendarBounds + " inside a client area of " + clientSize
				);
			}
		}

		/// <summary>
		/// A lookup with no room below it gets its calendar directly above it. Against the shipped code the flipped
		/// position was computed from the popup's own top edge, which is still zero when the one layout that positions
		/// the window runs, so the calendar appeared at the top of the screen instead.
		/// </summary>
		[Test]
		public void APopupOverALookupAtTheBottomOfTheScreenOpensAgainstIt()
		{
			using (Form host = new Form())
			{
				DateLookup lookup = NewLookupFlushWithTheBottomOf(host);
				host.Show();

				Rectangle working = Screen.FromControl(lookup).WorkingArea;
				Rectangle onScreen = new Rectangle(lookup.PointToScreen(Point.Empty), lookup.Size);

				Rectangle bounds;
				using (CalendarPopup popup = new CalendarPopup(lookup))
				{
					popup.Show();
					bounds = popup.Bounds;
				}

				// Neither premise is a statement about the code: a machine whose window did not land where it was put,
				// or whose screen has no room above the lookup either, has nothing to say about where the popup goes.
				if (onScreen.Bottom + bounds.Height <= working.Bottom)
					Assert.Ignore("the lookup landed at " + onScreen + ", which leaves room below it on a working area of " + working);
				if (onScreen.Top - bounds.Height < working.Top)
					Assert.Ignore("a popup of " + bounds.Size + " does not fit above a lookup at " + onScreen + " on a working area of " + working);

				Assert.Multiple
				(
					() =>
					{
						Assert.That(working.Contains(bounds), Is.True, "the popup is at " + bounds + " on a working area of " + working);
						Assert.That
						(
							(bounds.Bottom == onScreen.Top) || (bounds.Top == onScreen.Bottom),
							Is.True,
							"the popup is at " + bounds + " and the lookup at " + onScreen + ", so they do not touch"
						);
					}
				);
			}
		}

		/// <summary>
		/// The popup's own calendar, read as any caller outside the assembly can read it: the property that holds it is
		/// protected, and it is the only child.
		/// </summary>
		private static MonthCalendar TheCalendarOf(CalendarPopup popup)
		{
			return popup.Controls.OfType<MonthCalendar>().Single();
		}

		/// <summary>
		/// A host for the popup to drop from, with a window handle - which is all the popup needs of it, the layout
		/// that positions the popup asking the host where it is on screen - and far enough off any screen that showing
		/// the popup over it still leaves the popup to be clamped into a working area rather than placed in one.
		/// </summary>
		private static Form NewOffscreenHost()
		{
			Form host = new Form();
			try
			{
				host.ShowInTaskbar = false;
				host.StartPosition = FormStartPosition.Manual;
				host.Location = new Point(-32000, -32000);
				IntPtr unused = host.Handle;
				return host;
			}
			catch
			{
				host.Dispose();
				throw;
			}
		}

		/// <summary>
		/// A date lookup filling a borderless form placed flush with the bottom of the working area, which is the one
		/// arrangement in which the popup has to open upwards. Borderless so that the form's own position is the
		/// lookup's: a caption would put the lookup a caption's height above the screen's edge.
		/// </summary>
		private static DateLookup NewLookupFlushWithTheBottomOf(Form host)
		{
			DateLookup lookup = new DateLookup();
			lookup.Parent = host;
			lookup.Location = Point.Empty;

			host.FormBorderStyle = FormBorderStyle.None;
			host.ShowInTaskbar = false;
			host.StartPosition = FormStartPosition.Manual;
			host.ClientSize = lookup.Size;

			Rectangle working = Screen.PrimaryScreen.WorkingArea;
			host.Location = new Point(working.Left + 40, working.Bottom - host.Height);
			return lookup;
		}
	}
}
