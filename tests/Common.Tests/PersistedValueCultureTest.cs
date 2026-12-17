/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Globalization;
using System.Threading;

using NUnit.Framework;

namespace Alphora.Dataphor.Common.Tests
{
	/// <summary>
	/// The text a persisted value is written as, and what is read back, do not depend on the machine's regional settings.
	/// </summary>
	/// <remarks>
	/// Everything BOP persists - form documents, form customizations, the development environment's settings, the client's
	/// connection aliases, the server's instance configuration - is converted by <see cref="ReflectionUtility"/>, and these
	/// cases are the only ones that see it in more than one regional setting: the corpus passes in <c>tests/UI.Tests</c> run
	/// in whatever setting the machine is in. German is the comma decimal separator and the day-first dot-separated date;
	/// Thai is a non-Gregorian calendar, whose years run 543 ahead of the Gregorian ones for the same text.
	/// </remarks>
	[TestFixture]
	public class PersistedValueCultureTest
	{
		private const string CommaDecimalDayFirst = "de-DE";
		private const string NonGregorianCalendar = "th-TH";

		/// <summary> Runs the body with the machine's regional setting replaced, and puts the real one back. </summary>
		private static void InRegionalSetting(string cultureName, Action body)
		{
			CultureInfo saved = Thread.CurrentThread.CurrentCulture;
			Thread.CurrentThread.CurrentCulture = new CultureInfo(cultureName);
			try
			{
				body();
			}
			finally
			{
				Thread.CurrentThread.CurrentCulture = saved;
			}
		}

		/// <summary>
		/// One value is one text, whatever the machine is set to, and that text reads back as the value it was written from.
		/// A date-and-time keeps its seconds and its fraction of a second, which the short pattern this used to write
		/// through discarded on every machine.
		/// </summary>
		[Test]
		public void ValueTextIsTheSameInEveryRegionalSetting()
		{
			DateTime date = new DateTime(2026, 12, 1);
			DateTime dateTime = new DateTime(2026, 12, 1, 13, 45, 30);
			DateTime dateTimeWithFraction = dateTime.AddTicks(1234567);

			foreach (string cultureName in new[] { CommaDecimalDayFirst, NonGregorianCalendar, "en-US", "sv-SE", "fa-IR" })
				InRegionalSetting
				(
					cultureName,
					() =>
					{
						Assert.That(ReflectionUtility.ValueToString(date, typeof(DateTime)), Is.EqualTo("2026-12-01"), cultureName);
						Assert.That(ReflectionUtility.ValueToString(dateTime, typeof(DateTime)), Is.EqualTo("2026-12-01T13:45:30"), cultureName);
						Assert.That(ReflectionUtility.ValueToString(dateTimeWithFraction, typeof(DateTime)), Is.EqualTo("2026-12-01T13:45:30.1234567"), cultureName);
						Assert.That(ReflectionUtility.ValueToString(1.5m, typeof(decimal)), Is.EqualTo("1.5"), cultureName);
						Assert.That(ReflectionUtility.ValueToString(45.5f, typeof(float)), Is.EqualTo("45.5"), cultureName);
						Assert.That(ReflectionUtility.ValueToString(1.5d, typeof(double)), Is.EqualTo("1.5"), cultureName);

						Assert.That(ReflectionUtility.StringToValue("2026-12-01", typeof(DateTime)), Is.EqualTo(date), cultureName);
						Assert.That(ReflectionUtility.StringToValue("2026-12-01T13:45:30", typeof(DateTime)), Is.EqualTo(dateTime), cultureName);
						Assert.That(ReflectionUtility.StringToValue("2026-12-01T13:45:30.1234567", typeof(DateTime)), Is.EqualTo(dateTimeWithFraction), cultureName);
						Assert.That(ReflectionUtility.StringToValue("1.5", typeof(decimal)), Is.EqualTo(1.5m), cultureName);
						Assert.That(ReflectionUtility.StringToValue("45.5", typeof(float)), Is.EqualTo(45.5f), cultureName);
						Assert.That(ReflectionUtility.StringToValue("1.5", typeof(double)), Is.EqualTo(1.5d), cultureName);
					}
				);
		}

		/// <summary>
		/// Text that is not in that one form is reported, naming the value and the regional setting, rather than read as
		/// whatever this machine would make of it. These three assertions are what fails if the reader is ever "simplified"
		/// to the invariant culture's own converter: it accepts 01.12.2026 as the 12th of January, silently.
		/// </summary>
		[Test]
		public void TextInTheMachinesOwnFormIsReported()
		{
			InRegionalSetting
			(
				CommaDecimalDayFirst,
				() =>
				{
					BaseException dateError = Assert.Throws<BaseException>(() => ReflectionUtility.StringToValue("01.12.2026", typeof(DateTime)));
					Assert.That(dateError.Code, Is.EqualTo((int)BaseException.Codes.ValueNotInPersistedForm));
					Assert.That(dateError.Message, Does.Contain("01.12.2026").And.Contains(CommaDecimalDayFirst));

					BaseException numberError = Assert.Throws<BaseException>(() => ReflectionUtility.StringToValue("1,5", typeof(decimal)));
					Assert.That(numberError.Code, Is.EqualTo((int)BaseException.Codes.ValueNotInPersistedForm));
					Assert.That(numberError.Message, Does.Contain("1,5").And.Contains(CommaDecimalDayFirst));
				}
			);
		}

		/// <summary>
		/// A date-and-time of <see cref="DateTime.MinValue"/> is still written as the empty string, and the empty string is
		/// still read back as it: that is how an absent date looks in every file already written, and the fixed form it
		/// would otherwise be given - 0001-01-01 - would change all of them.
		/// </summary>
		[Test]
		public void AnAbsentDateIsStillTheEmptyString()
		{
			InRegionalSetting
			(
				CommaDecimalDayFirst,
				() =>
				{
					Assert.That(ReflectionUtility.ValueToString(DateTime.MinValue, typeof(DateTime)), Is.Empty);
					Assert.That(ReflectionUtility.StringToValue(String.Empty, typeof(DateTime)), Is.EqualTo(DateTime.MinValue));
				}
			);
		}
	}
}
