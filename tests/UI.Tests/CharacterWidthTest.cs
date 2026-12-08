/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Globalization;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

// The two Frontend types this fixture is about, by alias: that namespace holds a Grid, a Tree and a Search whose names
// collide with the control library's own, and the control library is what the fixture measures against.
using CharacterWidths = Alphora.Dataphor.Frontend.Client.Windows.CharacterWidths;
using Element = Alphora.Dataphor.Frontend.Client.Windows.Element;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A form document declares an element's width as a count of <em>characters</em> - <c>width="10"</c>, or a
	/// <c>Frontend.Width</c> tag on a column - and the Windows client turns that count into dots through
	/// <see cref="CharacterWidths"/>. This is the one invariant that turning has to keep: the dots answered for N
	/// characters are enough to draw N characters in.
	/// </summary>
	/// <remarks>
	/// <para>
	/// It was not kept. Every element sizing itself from a character count used to divide one 62-character sample's
	/// measured width by 62 and multiply, which loses the fixed layout padding
	/// <see cref="Graphics.MeasureString(string, Font)"/> adds to every string it is given - a short string recovers only
	/// its own fraction of it - and loses up to a further dot per character to the truncating division. Measured
	/// 2026-12-08, that failed this invariant for every count from 1 to 60: the grid's Year column showed <c>199</c> for
	/// <c>1999</c> and a date column <c>11/29/202</c> for <c>11/29/2026</c>.
	/// </para>
	/// <para>
	/// No case here asserts a dot count, for the reason <see cref="CalendarPopupGeometryTest"/> gives: the width of a
	/// character depends on the font the machine answers for a control and on the display's scaling, so a pixel figure
	/// would be a statement about this machine. What is asserted is the relation between what the client computes and
	/// what <see cref="Graphics.MeasureString(string, Font)"/> - which is what the grid and the labels actually draw with -
	/// needs, both read from the same control at the same moment.
	/// </para>
	/// <para>
	/// Digits are the text the invariant can be asserted over. A count of characters is a count of <em>average</em>
	/// characters, so a value of wider-than-average letters still clips and always has - five W's need more than five
	/// average characters' worth - while digits in the fonts a Windows control is given are no wider than the average, so
	/// a column of them is exactly the promise a form author is making when they write a width. Both reported instances
	/// are digit strings.
	/// </para>
	/// <para>
	/// The control is a real <see cref="DBGrid"/> and no server is reached: nothing here binds data, and the font is all
	/// that is read from it.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class CharacterWidthTest
	{
		/// <summary>
		/// The whole class of defect in one case: for every count a form document plausibly declares, the dots answered
		/// hold that many digits.
		/// </summary>
		[Test]
		public void TheDotsForACountOfCharactersHoldThatManyDigits()
		{
			using (DBGrid grid = new DBGrid())
			{
				CharacterWidths widths = Element.GetCharacterWidths(grid);
				using (Graphics graphics = grid.CreateGraphics())
					Assert.Multiple
					(
						() =>
						{
							for (int characters = 1; characters <= 60; characters++)
							{
								string digits = new String('0', characters);
								Assert.That
								(
									widths.DotsFor(characters),
									Is.GreaterThanOrEqualTo(graphics.MeasureString(digits, grid.Font).Width),
									characters + " characters"
								);
							}
						}
					);
			}
		}

		/// <summary>
		/// The two instances the defect was reported as: a four-character column holding a year, and a ten-character
		/// column holding a date. Asserted against what the column is given at least - a grid column takes the larger of
		/// this and its own title's width, so a title can only widen it.
		/// </summary>
		/// <remarks>
		/// The date is formatted invariantly rather than by the machine's own short-date pattern, which is a count of
		/// characters in its own right: a machine whose pattern is <c>d.M.yyyy</c> would have this case asserting about
		/// eight characters instead of the ten the <c>Date</c> type's own <c>Frontend.Width</c> tag declares.
		/// </remarks>
		[Test]
		public void AYearFitsInFourCharactersAndADateInTen()
		{
			using (DBGrid grid = new DBGrid())
			{
				CharacterWidths widths = Element.GetCharacterWidths(grid);
				string date = new DateTime(2026, 11, 29).ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
				Assert.That(date, Has.Length.EqualTo(10));

				using (Graphics graphics = grid.CreateGraphics())
					Assert.Multiple
					(
						() =>
						{
							Assert.That(widths.DotsFor(4), Is.GreaterThanOrEqualTo(graphics.MeasureString("1999", grid.Font).Width), "1999 in a four-character column");
							Assert.That(widths.DotsFor(10), Is.GreaterThanOrEqualTo(graphics.MeasureString(date, grid.Font).Width), date + " in a ten-character column");
						}
					);
			}
		}
	}
}
