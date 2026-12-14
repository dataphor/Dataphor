/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>One hand-written exception list a corpus pass keeps: the name its failure messages use, and the names in it.</summary>
	public sealed class CorpusExceptionList
	{
		public CorpusExceptionList(string name, ICollection<string> entries)
		{
			Name = name;
			Entries = entries;
		}

		/// <summary>The name the pass's failure messages call this list, which is the field name the reader has to find.</summary>
		public string Name { get; }

		/// <summary>
		/// The library names in the list - normally a live view of a dictionary's Keys, so an edit to the dictionary is seen
		/// here.
		/// </summary>
		/// <remarks>
		/// Membership is tested through ICollection.Contains, which a Dictionary.KeyCollection answers with the dictionary's
		/// own comparer. So build the dictionary with StringComparer.OrdinalIgnoreCase, as every list in the tree does: a
		/// collection that compares ordinally stops matching a folder cased differently from its entry, and the checks below
		/// then quietly lie about it.
		/// </remarks>
		public ICollection<string> Entries { get; }
	}

	/// <summary>
	/// The bookkeeping a corpus pass wraps around <see cref="CorpusLibrary"/>: the checks that hold the pass's hand-written
	/// exception lists against the tree it walked, and the judgement that holds a recorded failure to its record. A pass
	/// declares its lists and the noun its messages use, and inherits the checks.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Unlike CorpusLibrary, which is the discovery rule and the requisite-closure walk and knows nothing beyond them, this
	/// knows about NUnit and - in <see cref="LayoutHasTheLibrary"/> and the check that uses it - about this repository's
	/// runtime layout. A pass over a corpus outside the repository (the WS13 work item compat-corpus-harness) simply does
	/// not call that one check; <see cref="CheckEveryEntryNamesOneOfThem"/> and <see cref="CheckNoneIsInTwoLists"/> work
	/// anywhere, and so does the recorded-failure judgement.
	/// </para>
	/// <para>
	/// A helper object rather than an abstract base fixture, because the two passes' own extra arms differ - the samples
	/// pass checks that a sample needing a database server really requires a SQL device library, the library pass holds
	/// library names unique across its roots - and each keeps its own case name. The shared arms are statements inside each
	/// fixture's existing Assert.Multiple, so a pass's own arms sit beside them in the order the reader meets them.
	/// </para>
	/// <para>
	/// A check reports what it finds by assertion alone - no return and no throw of its own - so that called from inside
	/// Assert.Multiple a failing arm accumulates and one run shows every stale entry rather than the first. The one throw
	/// here is for a typo in the fixture, not a finding about the corpus: see ListNamed.
	/// </para>
	/// </remarks>
	public sealed class CorpusExceptionLists
	{
		/// <param name="subject">The singular noun this pass's messages use for one entry: "sample", "library".</param>
		/// <param name="subjects">The plural of it: "samples", "libraries".</param>
		/// <param name="rootsDescription">Where the pass looked, as its messages should print it - a quoted absolute path for one root, the root names joined with " or " for several.</param>
		/// <param name="discovered">What the walk found, which every list is held against.</param>
		/// <param name="lists">The pass's lists, in the order the fixture declares them, which is the order their per-list failures are reported in. The order a case reads them in is the case's own and need not be this one, since no library may be in two lists.</param>
		// NOTE: discovered is a CorpusLibrary list although only its Name is read, because both passes and the WS13 one
		// walk a corpus with CorpusLibrary. Two other fixtures hold a hand-written list against the tree the same way
		// over things that are not library corpora (ParserRoundTripCorpusTest over files, FormCustomizationTest over
		// customizations); if one of them ever wants these two corpus-independent checks, take the names rather than
		// the libraries.
		public CorpusExceptionLists(string subject, string subjects, string rootsDescription, IReadOnlyList<CorpusLibrary> discovered, params CorpusExceptionList[] lists)
		{
			_subject = subject;
			_subjects = subjects;
			_rootsDescription = rootsDescription;
			_lists = lists;
			// The names as the walk found them, repeats and all: a pass over more than one root can find a name twice, and
			// reporting such a name twice is the behaviour the library pass has today - the condition itself is owned by its
			// own case (LibraryRegistrationCorpusTest.NoLibraryNameAppearsInTwoRoots).
			_names = discovered.Select(library => library.Name).ToList();
			_discovered = new HashSet<string>(_names, StringComparer.OrdinalIgnoreCase);
		}

		private readonly string _subject;
		private readonly string _subjects;
		private readonly string _rootsDescription;
		private readonly CorpusExceptionList[] _lists;
		private readonly IReadOnlyList<string> _names;
		private readonly HashSet<string> _discovered;

		/// <summary>Every entry of every list names a library the walk found, so that no list holds dead text.</summary>
		public void CheckEveryEntryNamesOneOfThem()
		{
			foreach (CorpusExceptionList list in _lists)
				Assert.That
				(
					list.Entries.Where(name => !_discovered.Contains(name)),
					Is.Empty,
					String.Format("These {0} entries name no library folder under {1}. Delete the entry, or find out what became of the {2}.", list.Name, _rootsDescription, _subject)
				);
		}

		/// <summary>No discovered library is in two lists: each has one reason, and a case reads the lists in order.</summary>
		public void CheckNoneIsInTwoLists()
		{
			Assert.That
			(
				_names.Where(name => _lists.Count(list => list.Entries.Contains(name)) > 1),
				Is.Empty,
				String.Format("These {0} are in more than one list; each {1} has one reason, and the case reads the lists in order.", _subjects, _subject)
			);
		}

		/// <summary>
		/// Both directions of the list naming what the runtime layout has no folder for: nothing in the list has a folder,
		/// and nothing without a folder is missing from the list.
		/// </summary>
		/// <remarks>
		/// The one check here that is about this repository: it reads the layout the build assembles and its remedy names
		/// the project that assembles it, so a pass over a corpus outside the repository does not call it.
		/// </remarks>
		/// <param name="listName">The <see cref="CorpusExceptionList.Name"/> of one of this object's lists.</param>
		public void CheckTheLayoutListAgreesWithTheLayout(string listName)
		{
			CorpusExceptionList list = ListNamed(listName);

			Assert.That
			(
				list.Entries.Where(LayoutHasTheLibrary),
				Is.Empty,
				String.Format("The runtime layout now has a library folder for these {0}, so they are ordinary cases: delete their {1} entries.", _subjects, list.Name)
			);

			Assert.That
			(
				_names.Where(name => !LayoutHasTheLibrary(name) && !list.Entries.Contains(name)),
				Is.Empty,
				String.Format("The runtime layout has no library folder for these {0} and nothing says why. Add the library to tools/layout/Layout.csproj, or an entry to {1} saying why the build leaves it out.", _subjects, list.Name)
			);
		}

		/// <summary>
		/// The list of this pass that <paramref name="listName"/> names. A name that is none of them is a typo in the
		/// fixture, and has to throw rather than check nothing: a check that silently did nothing is exactly the dead text
		/// these checks exist to catch.
		/// </summary>
		private CorpusExceptionList ListNamed(string listName)
		{
			CorpusExceptionList result = _lists.FirstOrDefault(list => String.Equals(list.Name, listName, StringComparison.Ordinal));
			if (result == null)
				throw new ArgumentException
				(
					String.Format("No list of this pass is named \"{0}\". Its lists are: {1}.", listName, String.Join(", ", _lists.Select(list => list.Name))),
					nameof(listName)
				);
			return result;
		}

		/// <summary>Whether the runtime layout holds a library folder a test server could carry for this library.</summary>
		public static bool LayoutHasTheLibrary(string libraryName)
		{
			return CorpusLibrary.FindLibrary(TestEnvironment.LibrariesDirectory, libraryName) != null;
		}

		/// <summary>
		/// What is wrong with an attempt the pass records as unable to succeed, or null when it failed the way its entry
		/// records. Returned rather than asserted - the shape SamplesCorpusTest.DerivationProblem uses - so that the three
		/// outcomes can be tested without catching NUnit's own assertions; <see cref="HoldTheFailureToItsRecord"/> is what
		/// a pass calls.
		/// </summary>
		/// <param name="name">The library the attempt was made for.</param>
		/// <param name="listName">The list the entry is in, named so that the message says where to delete it from.</param>
		/// <param name="nowSucceeds">What the entry claims cannot happen, as a clause: "registers on a server carrying only what it requires".</param>
		/// <param name="recorded">The entry: why it cannot succeed, and an ordinal substring of the error it must still fail with.</param>
		/// <param name="error">The flattened error the attempt gave, or null where it succeeded.</param>
		public static string WhatIsWrongWithTheRecordedFailure(string name, string listName, string nowSucceeds, (string Reason, string FailsWith) recorded, string error)
		{
			if (error == null)
				return String.Format("{0} now {1}, so its {2} entry has to go and it becomes an ordinary case.", name, nowSucceeds, listName);
			if (!error.Contains(recorded.FailsWith, StringComparison.Ordinal))
				return String.Format("{0}: expected its registration to fail with an error containing \"{1}\", but it failed with: {2}", name, recorded.FailsWith, error);
			return null;
		}

		/// <summary>
		/// Holds the attempt to its record: fails with what <see cref="WhatIsWrongWithTheRecordedFailure"/> found, or
		/// reports the recorded failure as a warning the way a known-failure coverage script is.
		/// </summary>
		/// <remarks>
		/// Assert.Warn does not throw, so a caller with anything after this call would run it. Both callers return straight
		/// after, which is what makes the case a warning - VSTest shows it as Skipped - rather than a passing one.
		/// </remarks>
		public static void HoldTheFailureToItsRecord(string name, string listName, string nowSucceeds, (string Reason, string FailsWith) recorded, string error)
		{
			string problem = WhatIsWrongWithTheRecordedFailure(name, listName, nowSucceeds, recorded, error);
			if (problem != null)
			{
				// Returning rather than falling through: Assert.Fail throws outside Assert.Multiple and inside one it only
				// records, so without this a caller inside a multiple-assert block would report the same case as both a
				// failure and a warning.
				Assert.Fail(problem);
				return;
			}
			Assert.Warn(String.Format("{0} {1} It was attempted and failed as recorded: {2}", name, recorded.Reason, error));
		}
	}
}
