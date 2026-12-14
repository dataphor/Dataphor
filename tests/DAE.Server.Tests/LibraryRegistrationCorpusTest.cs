/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Layer L7 of the WS3 test layer, for the rule that a library installs on a server holding only the libraries it says
	/// it needs: every library folder under libraries/ and tests/libraries/ gets a server of its own carrying its own
	/// requisite closure and nothing else, and registering it there must succeed.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A library folder carries a descriptor (&lt;Name&gt;.d4l) naming the other libraries it requires, and a registration
	/// script (Documents\Register.d4) the server runs when the library is registered. Nothing held the second to the first.
	/// Where they disagree, whether the library registers depends on what else the server happened to register before it -
	/// so the same deployment works or fails by the order it installs things in. That is not hypothetical: it is
	/// bug-system-internet-registration-needs-frontend, found when SamplesCorpusTest needed a workaround to get past it,
	/// and the two libraries this pass found when it was written (TestFramework and TestFramework.StressTest, both fixed in
	/// the same change) had the same defect.
	/// </para>
	/// <para>
	/// Registration only. There is no derivation here: that is L5's and SamplesCorpusTest's job, and most of these
	/// libraries define no surface at all.
	/// </para>
	/// <para>
	/// samples/ is deliberately not one of the roots. SamplesCorpusTest already gives every sample library a server of its
	/// own carrying its requisite closure, registers it there and derives from it besides, so the sample set is covered
	/// where it belongs rather than being a forgotten third root. Between the two passes the three roots are the whole of
	/// the repository's libraries.
	/// </para>
	/// <para>
	/// What a case does <em>not</em> establish: a library's assembly is loaded once per process, from the first copy that
	/// loaded it (see the note on TestServerInstance), so a case running after another that registered the same library
	/// proves the catalog and operator dependency rather than that this copy's files are complete. LibraryLoadingTest owns
	/// that claim, and its two LibraryLoadingProbe arms prove it properly.
	/// </para>
	/// <para>
	/// The discovery rule and the requisite-closure walk are in CorpusLibrary, which knows nothing about this repository or
	/// NUnit; this pass is the second fixture built on them, after SamplesCorpusTest, and needed no change to any of them.
	/// The WS13 work item compat-corpus-harness points the same two at a corpus outside this repository.
	/// </para>
	/// <para>
	/// Cost: measured 2026-12-13 in Debug, the fixture takes about 1 m 27 s - 23 server-starting cases at 2 to 4 s each,
	/// and nearly all of each is the fixed cost of a fresh engine on a fresh catalog rather than the registration being
	/// measured: copying the closure, starting the server, creating the catalog. CI runs the suite in Debug and Release on
	/// every push, so this is about three minutes per push, which is the honest price of the guard.
	/// </para>
	/// </remarks>
	// NOTE: accepted tradeoff - this pass catches a requisite a registration script needs and the descriptor does not
	// declare, and deliberately not the opposite error, a requisite the descriptor declares that registration does not
	// need. Catching that one means registering the closure minus one library at a time, which multiplies the server
	// starts this pass already spends most of its wall clock on, and an over-declared requisite costs a deployment a
	// library it did not need rather than a registration that fails by install order. Revisit if an over-declared
	// requisite ever costs something concrete.
	// NOTE: accepted tradeoff - one case per library, rather than only the libraries nothing else requires. A library in
	// another covered library's closure is already registered under the same isolation conditions, so the minimal covering
	// set is 8 of the 13 under libraries/ and would save about 20 s. Weighed against that: a failure would be reported
	// against a library that merely requires the broken one, and a library added to a root would get no case of its own
	// until something stopped requiring it. Revisit if the pass's wall clock becomes the problem.
	// Not [Parallelizable]: each case starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class LibraryRegistrationCorpusTest
	{
		/// <summary>
		/// The repository folders this pass walks, each holding one folder per library, named with forward slashes
		/// relative to the repository root.
		/// </summary>
		public static readonly string[] CorpusFolderNames = ["libraries", "tests/libraries"];

		// NOTE: a library root added outside these two and samples/ would be covered by nothing. A root that moves away
		// from under this list fails EveryCorpusRootHoldsLibraries, but a library folder arriving in some new top-level
		// folder fails nothing: that the three roots are the whole tree was read off the tree when this pass was written
		// (35 of the repository's 56 .d4l descriptors are in them, and the other 21 are in the parked trees under
		// legacy/), not asserted. Asserting it means a repository-wide walk for a <Name>/<Name>.d4l pair plus a second
		// list to exclude legacy/. If a fourth root arrives, add it here rather than leaving it to someone noticing the
		// case count.

		/// <summary>
		/// The libraries that cannot register on a server carrying only what they require, and are not defects: for each,
		/// why it cannot, and an ordinal substring of the error its attempt must still fail with.
		/// </summary>
		/// <remarks>
		/// <para>One entry carries both halves, so a library cannot be listed here without the text that justifies the
		/// listing - the shape SamplesCorpusTest.NeedsADatabaseServer uses, and for the same reason.</para>
		/// <para>Unlike that list, these two are <em>attempted</em> rather than skipped. They fail fast against nothing - no
		/// driver and no connect timeout, one server start each - so skipping them would buy nothing, and an attempt that
		/// failed differently is a regression worth a red run.</para>
		/// </remarks>
		private static readonly Dictionary<string, (string Reason, string FailsWith)> CannotRegisterOnABareServer =
			new Dictionary<string, (string Reason, string FailsWith)>(StringComparer.OrdinalIgnoreCase)
		{
			{ "TestFramework.Coverage.Devices", ("alters a device named TestingDevice in its registration script, which the library's own DeviceMSSQL.d4 document records is created by whoever registers the library rather than by the library itself.", "Unknown identifier \"TestingDevice\"") },
			{ "TestFramework.Coverage", ("requires TestFramework.Coverage.Devices, so registering it fails on that library's device before it reaches anything of its own.", "Unknown identifier \"TestingDevice\"") },
		};

		/// <summary>
		/// The libraries the build does not assemble into the runtime layout, with the reason. Their cases report
		/// Inconclusive and start no server: there is no library folder for a server to carry.
		/// </summary>
		/// <remarks>
		/// Empty: every library under both roots is in the layout today. The list stays because it is asserted against the
		/// tree in both directions, so the next library arriving with an unconverted C# project belongs here rather than
		/// failing its case with a copy that finds nothing.
		/// </remarks>
		private static readonly Dictionary<string, string> NotInTheRuntimeLayout = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
		};

		/// <summary>The two lists above, for the assertions that hold each of them against the tree.</summary>
		private static IEnumerable<(string Name, ICollection<string> Libraries)> Lists()
		{
			yield return (nameof(CannotRegisterOnABareServer), CannotRegisterOnABareServer.Keys);
			yield return (nameof(NotInTheRuntimeLayout), NotInTheRuntimeLayout.Keys);
		}

		/// <summary>One of <see cref="CorpusFolderNames"/> as a path on this machine.</summary>
		private static string RootDirectory(string folderName)
		{
			return Path.Combine(TestEnvironment.RepositoryDirectory, Path.Combine(folderName.Split('/')));
		}

		/// <summary>
		/// The libraries this pass covers, walked rather than listed, so a library added to either root becomes a case with
		/// no code change here.
		/// </summary>
		/// <remarks>
		/// The repository's folders rather than the runtime layout's Libraries/, because the layout mixes the shipped,
		/// sample and test libraries in one folder and leaves out the ones the build cannot assemble - so it can neither
		/// name either root's set nor notice that a library is missing from it. What a server carries still comes from the
		/// layout: that is what the build assembles and what the product ships.
		/// </remarks>
		public static IReadOnlyList<CorpusLibrary> DiscoveredLibraries()
		{
			List<CorpusLibrary> result = new List<CorpusLibrary>();
			foreach (string folderName in CorpusFolderNames)
				result.AddRange(CorpusLibrary.DiscoverLibraries(RootDirectory(folderName)));
			return result;
		}

		/// <summary>
		/// One case per discovered library. Discovery reads directories and needs no server, so it runs at NUnit's
		/// discovery time; one case per library is what makes a single library's failure legible.
		/// </summary>
		public static IEnumerable<TestCaseData> Libraries()
		{
			foreach (CorpusLibrary library in DiscoveredLibraries())
				yield return new TestCaseData(library).SetName(library.Name);
		}

		/// <summary>
		/// The pass itself: a server of this library's own, carrying its requisite closure and nothing else, and the
		/// library registers there.
		/// </summary>
		/// <remarks>
		/// The server is started inside the case rather than in a one-time setup because each case needs a different one;
		/// they run one at a time, each disposed before the next starts.
		/// </remarks>
		[TestCaseSource(nameof(Libraries))]
		public void TheLibraryRegistersAgainstItsDeclaredRequisites(CorpusLibrary library)
		{
			if (NotInTheRuntimeLayout.TryGetValue(library.Name, out string notAssembled))
				Assert.Inconclusive(String.Format("{0} {1}", library.Name, notAssembled));

			// The closure is resolved in the layout, so the folders copied are the ones the build assembled, and a library
			// the layout has no folder for is caught by the list above rather than by a copy that finds nothing. It may be
			// empty: General's requisites are satisfied by a server that carries no library folder at all, the server
			// creating that library itself, so this case must not assume the library under test is the closure's last
			// entry or that there is one.
			IReadOnlyList<CorpusLibrary> closure = CorpusLibrary.RequisiteClosure(TestEnvironment.LibrariesDirectory, library.Name);

			string error = null;
			using (TestServerInstance instance = new TestServerInstance("registration-" + library.Name, closure.Select(entry => entry.Directory).ToList()))
			{
				instance.Server.Start();
				try
				{
					instance.ExecuteScript(String.Format("EnsureLibraryRegistered('{0}');", library.Name));
				}
				catch (Exception exception)
				{
					error = FrontendFixture.FlattenMessages(exception);
				}
			}

			if (CannotRegisterOnABareServer.TryGetValue(library.Name, out (string Reason, string FailsWith) recorded))
			{
				HoldTheFailureToItsRecord(library, recorded, error);
				return;
			}

			if (error != null)
				Assert.Fail
				(
					String.Format
					(
						"{0} did not register on a server carrying {1}. Either its {2} declares less than its registration script needs - move the statements that script reaches for into its own Register.d4, as bug-system-internet-registration-needs-frontend did, or declare the library it needs - or what it registers is itself broken. The error: {3}",
						library.Name,
						closure.Count == 0 ? "no library folder at all" : String.Format("only the {0} its descriptor requires: {1}", closure.Count == 1 ? "library" : "libraries", String.Join(", ", closure.Select(entry => entry.Name))),
						CorpusLibrary.DescriptorExtension,
						error
					)
				);
		}

		/// <summary>
		/// Both directions of one <see cref="CannotRegisterOnABareServer"/> entry: the attempt must still fail, and with
		/// the text the entry records. Reported as a warning the way a known-failure coverage script is.
		/// </summary>
		private static void HoldTheFailureToItsRecord(CorpusLibrary library, (string Reason, string FailsWith) recorded, string error)
		{
			if (error == null)
				Assert.Fail(String.Format("{0} now registers on a server carrying only what it requires, so its {1} entry has to go and it becomes an ordinary case.", library.Name, nameof(CannotRegisterOnABareServer)));
			if (!error.Contains(recorded.FailsWith, StringComparison.Ordinal))
				Assert.Fail(String.Format("{0}: expected its registration to fail with an error containing \"{1}\", but it failed with: {2}", library.Name, recorded.FailsWith, error));
			Assert.Warn(String.Format("{0} {1} It was attempted and failed as recorded: {2}", library.Name, recorded.Reason, error));
		}

		/// <summary>
		/// Each corpus root holds libraries. Without this, a renamed or moved root would turn its share of the pass into no
		/// cases at all rather than a failure.
		/// </summary>
		[Test]
		public void EveryCorpusRootHoldsLibraries()
		{
			Assert.Multiple(() =>
			{
				foreach (string folderName in CorpusFolderNames)
					Assert.That
					(
						CorpusLibrary.DiscoverLibraries(RootDirectory(folderName)),
						Is.Not.Empty,
						String.Format("No folder under \"{0}\" holds a {1} file named after it, so this root covers nothing. Has it moved?", RootDirectory(folderName), CorpusLibrary.DescriptorExtension)
					);
			});
		}

		/// <summary>
		/// A library name is unique across the roots. The folders a server carries come from the runtime layout, which is
		/// one flat directory, so two libraries of the same name in two roots would silently be the same folder - and the
		/// second case would prove nothing about the library it is named for.
		/// </summary>
		[Test]
		public void NoLibraryNameAppearsInTwoRoots()
		{
			Assert.That
			(
				DiscoveredLibraries()
					.GroupBy(library => library.Name, StringComparer.OrdinalIgnoreCase)
					.Where(group => group.Count() > 1)
					.Select(group => String.Format("{0} ({1})", group.Key, String.Join(", ", group.Select(library => library.Directory)))),
				Is.Empty,
				String.Format("These library names appear in more than one of {0}. The runtime layout is one flat folder, so only one of each pair is ever the folder a server carries: rename one of them.", String.Join(" and ", CorpusFolderNames))
			);
		}

		/// <summary>
		/// The two lists and the tree have to agree, in both directions, so that neither becomes dead text hiding a library
		/// nobody looks at. Every entry names a library that is really there, no library is in both lists, and the
		/// libraries the runtime layout has no folder for are exactly the ones recorded as such.
		/// </summary>
		/// <remarks>
		/// One case rather than several: the agreement is a single statement about the whole corpus, and a case that needed
		/// its siblings to have run first would give the wrong answer under the name filters AGENTS.md runs the suite with.
		/// </remarks>
		[Test]
		public void EveryLibraryIsAccountedFor()
		{
			List<string> libraries = DiscoveredLibraries().Select(library => library.Name).ToList();
			HashSet<string> discovered = new HashSet<string>(libraries, StringComparer.OrdinalIgnoreCase);

			Assert.Multiple(() =>
			{
				foreach ((string listName, ICollection<string> entries) in Lists())
					Assert.That
					(
						entries.Where(name => !discovered.Contains(name)),
						Is.Empty,
						String.Format("These {0} entries name no library folder under {1}. Delete the entry, or find out what became of the library.", listName, String.Join(" or ", CorpusFolderNames))
					);

				Assert.That
				(
					libraries.Where(name => Lists().Count(list => list.Libraries.Contains(name)) > 1),
					Is.Empty,
					"These libraries are in both lists; each library has one reason, and the case reads the lists in order."
				);

				Assert.That
				(
					NotInTheRuntimeLayout.Keys.Where(LayoutHasTheLibrary),
					Is.Empty,
					String.Format("The runtime layout now has a library folder for these libraries, so they are ordinary cases: delete their {0} entries.", nameof(NotInTheRuntimeLayout))
				);

				Assert.That
				(
					libraries.Where(name => !LayoutHasTheLibrary(name) && !NotInTheRuntimeLayout.ContainsKey(name)),
					Is.Empty,
					String.Format("The runtime layout has no library folder for these libraries and nothing says why. Add the library to tools/layout/Layout.csproj, or an entry to {0} saying why the build leaves it out.", nameof(NotInTheRuntimeLayout))
				);
			});
		}

		/// <summary>Whether the runtime layout holds a library folder the server could carry for <paramref name="libraryName"/>.</summary>
		private static bool LayoutHasTheLibrary(string libraryName)
		{
			return CorpusLibrary.FindLibrary(TestEnvironment.LibrariesDirectory, libraryName) != null;
		}
	}
}
