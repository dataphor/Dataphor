/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The judgement a corpus pass makes about an attempt its exception list records as unable to succeed
	/// (<see cref="CorpusExceptionLists.WhatIsWrongWithTheRecordedFailure"/>): the attempt failed as recorded, or it
	/// succeeded and the entry has to go, or it failed with text the entry does not record.
	/// </summary>
	/// <remarks>
	/// The passes themselves only ever exercise the first of the three - all four entries in the tree today fail as
	/// recorded - so the two arms that catch a stale entry or a changed error have never run against anything. This is the
	/// one piece of the shared bookkeeping that is a function of its arguments rather than of the tree, so it is the one
	/// piece a test can state; the others are covered by the two real passes, whose corpus is the tree.
	/// </remarks>
	[TestFixture]
	public class CorpusExceptionListsTest
	{
		private const string ListName = "CannotRegisterOnABareServer";

		private const string NowSucceeds = "registers on a server carrying only what it requires";

		private static readonly (string Reason, string FailsWith) Recorded =
			("alters a device its own documents record is created by whoever registers the library.", "Unknown identifier \"TestingDevice\"");

		/// <summary>The attempt failed with the text the entry records, which is the entry doing its job.</summary>
		[Test]
		public void TestNothingIsWrongWhenItFailedAsRecorded()
		{
			Assert.That
			(
				CorpusExceptionLists.WhatIsWrongWithTheRecordedFailure
				(
					"TestFramework.Coverage.Devices",
					ListName,
					NowSucceeds,
					Recorded,
					"Compiler exception: Unknown identifier \"TestingDevice\" encountered."
				),
				Is.Null
			);
		}

		/// <summary>
		/// The attempt succeeded, so the entry is stale: the message has to say the entry goes and name the list it is in,
		/// because that name is what the reader greps for.
		/// </summary>
		[Test]
		public void TestASucceedingAttemptSaysTheEntryHasToGo()
		{
			string problem = CorpusExceptionLists.WhatIsWrongWithTheRecordedFailure("TestFramework.Coverage", ListName, NowSucceeds, Recorded, null);

			Assert.That(problem, Is.Not.Null);
			Assert.That(problem, Does.Contain("TestFramework.Coverage"));
			Assert.That(problem, Does.Contain(NowSucceeds));
			Assert.That(problem, Does.Contain(ListName));
			Assert.That(problem, Does.Contain("has to go"));
		}

		/// <summary>
		/// The attempt failed with something else, which is a regression the entry must not absorb: the message carries both
		/// the substring the entry records and the error that actually came back, since the reader needs both to tell which
		/// of the two is wrong.
		/// </summary>
		[Test]
		public void TestAnUnrecordedErrorIsReportedWithBothTexts()
		{
			string problem = CorpusExceptionLists.WhatIsWrongWithTheRecordedFailure
			(
				"TestFramework.Coverage.Devices",
				ListName,
				NowSucceeds,
				Recorded,
				"The library \"TestFramework.Coverage.Devices\" does not exist."
			);

			Assert.That(problem, Is.Not.Null);
			Assert.That(problem, Does.Contain(Recorded.FailsWith));
			Assert.That(problem, Does.Contain("The library \"TestFramework.Coverage.Devices\" does not exist."));
		}
	}
}
