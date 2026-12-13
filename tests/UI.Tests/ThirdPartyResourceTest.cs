/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Runtime.Loader;
using System.Text.Json;

using NUnit.Framework;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Every resource of every assembly the runtime layout ships that this repository did not build: each is loaded out
	/// of the layout and every entry of every resource set in it is read, so that a shipped binary whose resources this
	/// framework cannot read is caught by a test run rather than by a program that will not start.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The defect this guards against cost the development environment a month of not opening a window, and nothing in
	/// a build sees it. A .NET Framework assembly whose <c>.resx</c> held a picture keeps that picture in its compiled
	/// resources as a BinaryFormatter payload, and .NET 9 and later refuse to deserialize one: reading the entry throws
	/// <c>NotSupportedException</c>, <em>BinaryFormatter serialization and deserialization are disabled within this
	/// application</em>, and the program fails at whatever moment it first needs that picture. Two of the five binaries
	/// this tree used to carry were affected - the docking library and the Ascend navigation pane, both replaced now -
	/// and <c>docs/architecture/third-party-code/resource-guard.md</c> is this fixture's own page, with the measurement
	/// that found them on its parent, <c>docs/architecture/third-party-code.md</c>.
	/// </para>
	/// <para>
	/// <b>Which assemblies are the subject, and why by exclusion.</b> Everything managed under the layout's <c>bin/</c>
	/// and <c>Libraries/</c> is swept unless there is positive evidence that this repository built it, which is the safe
	/// direction: a third-party assembly wrongly taken for ours is the hole this guard exists to close, while one of
	/// ours wrongly swept costs a few milliseconds and nothing else - so nothing here asserts against that second
	/// direction, and a later reader should not add such an assertion. The evidence is in two files the build writes and
	/// other checks already read: the <c>runtime</c> and <c>runtimeTargets</c> assets of a <c>project</c> entry in a
	/// <c>bin/*.deps.json</c> (<c>HostProgramTest</c> in <c>tests/DAE.Server.Tests</c> walks the same files), and the
	/// <c>-</c> owner of a <c>file</c> line of the layout's shipped-package manifest, which is the only record of a
	/// library folder's provenance (<c>tools/notices-check/README.md</c> has the format). A <c>reference</c>-type entry
	/// is evidence of neither kind: those are this repository's own assemblies arriving through the
	/// <c>SkipGetTargetFrameworkProperties</c> references in <c>tools/layout/Layout.csproj</c>, every one of which is
	/// also named as a <c>project</c> asset somewhere - and the same entry shape is what a loose third-party
	/// <c>&lt;Reference&gt;</c> would produce, so a file that is only ever a <c>reference</c> asset must be swept rather
	/// than trusted. That is what closes the hole by construction: a <c>&lt;Reference&gt;</c> with a <c>HintPath</c>
	/// coming back is a file no <c>project</c> asset names, so this fixture takes it by default and nobody has to
	/// remember anything.
	/// </para>
	/// <para>
	/// <b>What is pinned and what is not.</b> Not entry counts: the four resource fixtures beside this one
	/// (<c>ControlResourceTest</c>, <c>DataphoriaResourceTest</c>, <c>WindowsClientResourceTest</c>,
	/// <c>FrontendClientResourceTest</c>) pin a count per set because those resources are this repository's and a
	/// quietly emptied set is a defect, while these are mostly package string tables that every package bump moves -
	/// pinning them would buy nothing and turn this fixture into a chore. What is pinned instead is the failure table
	/// below, asserted in both directions, and the four anchor assemblies of
	/// <see cref="TheSweepReachesTheAssembliesItMustReach"/>, which are what keeps a classification change from putting
	/// everything in the "ours" bucket and leaving this case passing while it checks nothing.
	/// </para>
	/// </remarks>
	// No [Apartment(ApartmentState.STA)]: nothing here creates a control, and the four resource fixtures beside this one
	// already deserialize ImageListStreamer values without one.
	[TestFixture]
	public class ThirdPartyResourceTest
	{
		/// <summary>The suffix that tells a compiled resource set from a raw embedded file in an assembly's manifest.</summary>
		private const string ResourceSetSuffix = ".resources";

		/// <summary>The entry column of a failure row where the set itself could not be opened or enumerated, there being no one entry to name.</summary>
		private const string WholeSet = "(the set)";

		/// <summary>
		/// The resources of a shipped third-party assembly that this framework cannot read. A row is keyed on
		/// <c>assembly file name | resource set base name | entry name | exception type name</c> and carries the ticket
		/// that owns it; the key is the assembly's <em>file name</em> and not its path, so that the several copies of one
		/// assembly under <c>bin/runtimes/&lt;rid&gt;/</c> make one row to drain rather than three.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <b>The table is empty, and asserted in both directions</b>: a failure that is not a row here fails the run, and
		/// a row whose entry now reads fails the run too - so it drains as binaries are replaced instead of going stale.
		/// Add a row only to record a failure a human has decided to live with for now, with the ticket that replaces or
		/// repairs the component; the answer to a new failure is nearly always to replace the binary, as both of this
		/// tree's own cases were answered.
		/// </para>
		/// <para>
		/// The worked example is not hypothetical: the two binaries this guard exists for were taken out of history
		/// (<c>git show d6507254^:external/&lt;name&gt;.dll</c>, the commit before <c>ui-docking-replace</c> deleted them),
		/// dropped into a folder of the layout's <c>bin/</c> and swept, on 2026-12-12. That run produced 26 rows - the
		/// docking library's 23 button images, from <c>WeifenLuo.WinFormsUI.Docking.dll |
		/// WeifenLuo.WinFormsUI.Docking.Resources | DockPane_Close | NotSupportedException</c> through its twenty-two
		/// siblings, and the pane's three, <c>Ascend.Windows.Forms.dll | Ascend.Windows.Forms.Properties.Resources |
		/// NavigationPaneChevron | NotSupportedException</c> and the two <c>MenuViewPan*</c> beside it - which is the same
		/// 23 and 3 the by-hand measurement table on <c>docs/architecture/third-party-code.md</c> records. Note that the
		/// set component of a key is the <em>manifest</em> base name and not the short <c>.resx</c> name that table uses.
		/// </para>
		/// </remarks>
		private static readonly Dictionary<string, string> _recordedFailures =
			new Dictionary<string, string>(StringComparer.Ordinal)
			{
			};

		/// <summary>
		/// Four assemblies that must be among the subjects and must each yield at least one resource set with at least
		/// one entry, so that this fixture cannot pass while checking nothing: the risk being a classification change
		/// that quietly puts everything in the "ours" bucket, which no failure would report. Three come out of
		/// <c>bin/</c> and one out of a library folder, so both halves of the classification are anchored.
		/// </summary>
		/// <remarks>
		/// Measured 2026-12-12: the docking library has 1 set of 80 entries, its theme package 2 sets of 45 entries (24
		/// of them pictures), the code editor 4 sets of 15 entries and the ODBC driver 1 set of 103 entries. The counts
		/// are not asserted - see the note on entry counts in the remarks on this class - only that each anchor is swept
		/// and yields something. These four are what a maintainer drains deliberately when a component goes, exactly as
		/// the failure table drains.
		/// </remarks>
		private static readonly string[] _anchorFileNames =
			new string[]
			{
				"WeifenLuo.WinFormsUI.Docking.dll",
				"WeifenLuo.WinFormsUI.Docking.ThemeVS2005.dll",
				"ICSharpCode.TextEditorEx.dll",
				"System.Data.Odbc.dll"
			};

		/// <summary>The one anchor that must come out of a library folder rather than out of <c>bin/</c>; asserted against the list above, so it cannot name an assembly that is not an anchor.</summary>
		private const string AnchorInALibraryFolder = "System.Data.Odbc.dll";

		#region The sweep

		/// <summary>One shipped assembly, over however many copies of it the layout holds.</summary>
		private sealed class Subject
		{
			public Subject(string fileName)
			{
				FileName = fileName;
				Paths = new List<string>();
			}

			public readonly string FileName;
			public readonly List<string> Paths;
			public int ResourceSets;
			public int Entries;
		}

		/// <summary>What one sweep of the layout found.</summary>
		private sealed class Sweep
		{
			/// <summary>The managed third-party assemblies swept, by file name.</summary>
			public readonly Dictionary<string, Subject> Subjects = new Dictionary<string, Subject>(StringComparer.OrdinalIgnoreCase);

			/// <summary>Failure row key to the exception message that produced it; see <see cref="_recordedFailures"/> for the key's shape.</summary>
			public readonly Dictionary<string, string> Failures = new Dictionary<string, string>(StringComparer.Ordinal);

			public readonly List<string> Unloadable = new List<string>();
			public readonly List<string> MissingSets = new List<string>();

			public int OurFiles;
			public int NativeFiles;

			/// <summary>Managed third-party <em>files</em> read, which is not <see cref="Subjects"/>' count: each culture's copy of a satellite assembly, and each architecture's copy of an assembly under <c>bin/runtimes/</c>, is a file of its own and the same subject.</summary>
			public int ManagedFiles;
			public int ResourceSets;
			public int RawResources;
			public int Entries;
			public int Values;
			public long Milliseconds;
		}

		// One sweep for the whole fixture: it takes about half a second, and both cases below read the same result.
		// Lazy<T> caches a failure as well, so a run whose runtime layout was not built fails both cases with the one
		// reason rather than with hundreds of missing-file reports.
		private static readonly Lazy<Sweep> _sweep = new Lazy<Sweep>(RunSweep);

		private static Sweep RunSweep()
		{
			// Touched before anything else, so that a run whose runtime layout was not built fails with the reason
			// TestFixtureEnvironment gives rather than with hundreds of missing-file reports, as EngineResourceTest does it.
			Assert.That(TestFixtureEnvironment.LibrariesDirectory, Is.Not.Null);

			Stopwatch watch = Stopwatch.StartNew();
			HashSet<string> ourAssetFileNames = ProjectAssetFileNames();
			HashSet<string> ourLibraryFiles = OurLibraryFiles();
			Sweep result = new Sweep();
			Dictionary<string, AssemblyLoadContext> contexts = new Dictionary<string, AssemblyLoadContext>(StringComparer.OrdinalIgnoreCase);

			foreach (string path in ShippedAssemblyFiles())
			{
				if (IsOurs(path, ourAssetFileNames, ourLibraryFiles))
				{
					result.OurFiles++;
					continue;
				}

				if (!HasManagedMetadata(path))
				{
					// The native files: the SQL Server driver's network interface and the SQLite interop for each
					// architecture, and the seven application hosts beside this repository's own programs - an application
					// host is a native executable with the program's name in it, carrying no managed resource at all.
					result.NativeFiles++;
					continue;
				}

				result.ManagedFiles++;
				string directory = Path.GetDirectoryName(path);
				AssemblyLoadContext context;
				if (!contexts.TryGetValue(directory, out context))
				{
					context = new ShippedAssemblyContext(directory);
					contexts.Add(directory, context);
				}
				ReadEveryResource(path, context, result);
			}

			result.Milliseconds = watch.ElapsedMilliseconds;
			TestContext.Progress.WriteLine
			(
				"Third-party resource sweep: {0} managed assembly files ({1} distinct assemblies), {2} native files skipped, {3} of this repository's own files skipped, {4} resource sets, {5} raw resources skipped, {6} entries ({7} non-null values), {8} failures, {9} ms.",
				result.ManagedFiles, result.Subjects.Count, result.NativeFiles, result.OurFiles, result.ResourceSets, result.RawResources, result.Entries, result.Values, result.Failures.Count, result.Milliseconds
			);
			return result;
		}

		/// <summary>Every <c>.dll</c> and <c>.exe</c> the runtime layout ships, in <c>bin/</c> and in the library folders, at any depth.</summary>
		/// <remarks>
		/// The install image needs no sweep of its own. It is a flattened self-contained publish of the same programs, so
		/// every third-party file in it is one of these: the <c>runtimes/&lt;rid&gt;/</c> subtrees resolved to the
		/// <c>win-x64</c> copy this sweep reads anyway, and the satellite assemblies dropped
		/// (<c>SatelliteResourceLanguages=en</c>). What it adds rather than shares is the .NET runtime itself, which is
		/// the shared framework this test process is already running on.
		/// </remarks>
		private static IEnumerable<string> ShippedAssemblyFiles()
		{
			foreach (string directory in new string[] { TestFixtureEnvironment.BinDirectory, TestFixtureEnvironment.LibrariesDirectory })
				foreach (string pattern in new string[] { "*.dll", "*.exe" })
					foreach (string path in Directory.GetFiles(directory, pattern, SearchOption.AllDirectories))
						yield return path;
		}

		/// <summary>The sections of a dependency file's target that name a file a library entry provides beside the executable.</summary>
		private static readonly string[] _dependencyFileSections = new string[] { "runtime", "runtimeTargets" };

		/// <summary>
		/// The file names the layout's programs' dependency files name as assets of a <c>project</c> entry: what this
		/// repository built.
		/// </summary>
		/// <remarks>
		/// Compared by file name alone, as <c>HostProgramTest</c>'s walk of the same files is: the paths a dependency
		/// file gives are the package's or the project's own, which the layout flattens, and a name is unique across a
		/// published folder anyway - two files of one name would be the version split the layout already fails the build
		/// on.
		/// </remarks>
		private static HashSet<string> ProjectAssetFileNames()
		{
			string binDirectory = TestFixtureEnvironment.BinDirectory;
			string[] dependencyFiles = Directory.GetFiles(binDirectory, "*.deps.json");
			if (dependencyFiles.Length == 0)
				throw new InvalidOperationException(String.Format("The runtime layout's \"{0}\" holds no dependency file (*.deps.json), so there is no record of which assemblies this repository built. Run dotnet build Dataphor.slnx (with the same -c configuration) before running the tests.", binDirectory));

			HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string dependencyFile in dependencyFiles)
				using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(dependencyFile)))
				{
					JsonElement libraries = document.RootElement.GetProperty("libraries");
					foreach (JsonProperty target in document.RootElement.GetProperty("targets").EnumerateObject())
						foreach (JsonProperty library in target.Value.EnumerateObject())
						{
							JsonElement declaration;
							JsonElement type;
							if (!libraries.TryGetProperty(library.Name, out declaration) || !declaration.TryGetProperty("type", out type) || (type.GetString() != "project"))
								continue;
							foreach (string section in _dependencyFileSections)
							{
								JsonElement files;
								if (!library.Value.TryGetProperty(section, out files))
									continue;
								foreach (JsonProperty file in files.EnumerateObject())
									result.Add(Path.GetFileName(file.Name.Replace('/', Path.DirectorySeparatorChar)));
							}
						}
				}
			return result;
		}

		/// <summary>
		/// The library-folder files the build produced or copied rather than a package: the <c>-</c> owner of a
		/// <c>file</c> line of the layout's shipped-package manifest, library-relative with forward slashes.
		/// </summary>
		/// <remarks>
		/// A manifest that cannot be read is a failure with a build-the-layout message and never a silent pass, which is
		/// the rule <c>tools/notices-check</c> follows over the same file: falling through to "then everything in a
		/// library folder is third-party" would leave this fixture passing while it swept this repository's own
		/// assemblies.
		/// </remarks>
		private static HashSet<string> OurLibraryFiles()
		{
			string manifestPath = TestFixtureEnvironment.ShippedPackagesManifestPath;
			string[] lines;
			try
			{
				lines = File.ReadAllLines(manifestPath);
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
			{
				throw new InvalidOperationException(String.Format("Cannot read the layout's shipped-package manifest \"{0}\" ({1}): there is then no record of which files in a library folder came from a package. Run dotnet build Dataphor.slnx (with the same -c configuration), which writes it.", manifestPath, exception.Message), exception);
			}

			HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string line in lines)
			{
				// "file <owner> <path>", the owner before the path so that a file name containing a space still parses.
				string[] fields = line.Trim().Split((char[])null, 3, StringSplitOptions.RemoveEmptyEntries);
				if ((fields.Length == 3) && (fields[0] == "file") && (fields[1] == "-"))
					result.Add(fields[2].Replace('\\', '/'));
			}

			if (result.Count == 0)
				throw new InvalidOperationException(String.Format("The layout's shipped-package manifest \"{0}\" names no file this repository built, which cannot be: rebuild the runtime layout with dotnet build Dataphor.slnx, or check the format against tools/notices-check/README.md.", manifestPath));
			return result;
		}

		/// <summary>Whether <paramref name="path"/> is one this repository built, by the two records the build writes.</summary>
		private static bool IsOurs(string path, HashSet<string> ourAssetFileNames, HashSet<string> ourLibraryFiles)
		{
			if (ourAssetFileNames.Contains(Path.GetFileName(path)))
				return true;

			// A package that reaches only a library folder is named by no program's dependency file, so a library
			// folder's provenance is in the shipped-package manifest and nowhere else.
			return IsInALibraryFolder(path) && ourLibraryFiles.Contains(Path.GetRelativePath(TestFixtureEnvironment.LibrariesDirectory, path).Replace('\\', '/'));
		}

		/// <summary>Whether <paramref name="path"/> is in the runtime layout's <c>Libraries</c> folder rather than its <c>bin</c> folder.</summary>
		private static bool IsInALibraryFolder(string path)
		{
			return path.StartsWith(TestFixtureEnvironment.LibrariesDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Whether <paramref name="path"/> is a managed assembly rather than a native file.</summary>
		private static bool HasManagedMetadata(string path)
		{
			try
			{
				using (FileStream stream = File.OpenRead(path))
					using (PEReader reader = new PEReader(stream))
						return reader.HasMetadata;
			}
			catch (BadImageFormatException)
			{
				// Not a PE file at all, which HasMetadata throws on rather than answering false: the layout carries the
				// Linux (ELF) and macOS (Mach-O) builds of SQLite.Interop.dll under bin\runtimes\.
				return false;
			}
		}

		/// <summary>
		/// One load context per folder, probing that folder for a dependency before anything else.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <c>LayoutAssemblies.LayoutFolderContext</c> in <c>tests/DAE.Server.Tests</c> is the precedent - it began as
		/// <c>EngineResourceTest.LayoutLibraryContext</c> and moved to a file of its own when the registered-class
		/// inventory needed it too - and its remarks give the reason: loading the layout's copy of an assembly into the
		/// default context would shadow, for every fixture that runs after this one, whatever copy this test process
		/// already holds under the same identity.
		/// </para>
		/// <para>
		/// That context probes the subject's own folder first as <see cref="Load"/> does, and for the same reason:
		/// reading a resource set can need the subject's siblings - measured, a context that resolves nothing fails
		/// <c>Microsoft.CodeAnalysis.CSharp</c>'s and <c>Microsoft.CodeAnalysis.VisualBasic</c>'s sets with
		/// <c>FileNotFoundException</c> for <c>Microsoft.CodeAnalysis</c>. The delta here is stopping there: that context
		/// then sweeps the layout's other library folders, which is right for a library assembly's dependency on another
		/// library's and wrong for these subjects, most of which are in <c>bin/</c> and are nobody's private copy.
		/// Returning null for everything outside the subject's own folder is also what keeps Windows Forms, WPF and
		/// System.Drawing types coming from the default context, where the types a picture deserializes into already
		/// live. Several out-of-band package assemblies in the layout have
		/// shared-framework-looking names (<c>System.ServiceModel.*</c>, <c>System.Configuration.ConfigurationManager</c>,
		/// <c>System.Security.Cryptography.Pkcs</c>) and are therefore loaded from the layout rather than from the
		/// framework - which is what the shipped programs do with them, so it is the right answer rather than a hazard.
		/// </para>
		/// </remarks>
		// NOTE: a loaded assembly's file stays mapped until the test process exits, so this run holds the layout's own copies open - as EngineResourceTest already does with the library assemblies, for 191 files rather than nine. A build running at the same time as a test run could then fail to mirror the layout; nothing in CI or the ticket runner does both at once. If that ever bites, read each subject out of a copy instead.
		private sealed class ShippedAssemblyContext : AssemblyLoadContext
		{
			public ShippedAssemblyContext(string directory)
				: base("DataphorShippedAssemblies:" + directory)
			{
				_directory = directory;
			}

			private readonly string _directory;

			protected override Assembly Load(AssemblyName assemblyName)
			{
				string candidate = Path.Combine(_directory, assemblyName.Name + ".dll");
				return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
			}
		}

		/// <summary>Reads every entry of every resource set of one shipped assembly, recording what fails rather than throwing.</summary>
		private static void ReadEveryResource(string path, AssemblyLoadContext context, Sweep result)
		{
			string fileName = Path.GetFileName(path);
			Subject subject;
			if (!result.Subjects.TryGetValue(fileName, out subject))
			{
				subject = new Subject(fileName);
				result.Subjects.Add(fileName, subject);
			}
			// Every copy is read - bin\, bin\runtimes\<rid>\ and a library folder can hold different builds of one
			// assembly - and they share this entry, failures being keyed by file name.
			subject.Paths.Add(path);

			Assembly assembly;
			string[] manifestResourceNames;
			try
			{
				assembly = context.LoadFromAssemblyPath(path);
				manifestResourceNames = assembly.GetManifestResourceNames();
			}
			catch (Exception exception)
			{
				// Reported as a failure of the case rather than as a subject quietly skipped: a shipped assembly the
				// runtime refuses to load is at least as bad as one whose resources it refuses to read.
				result.Unloadable.Add(String.Format("{0}: {1}: {2}", path, exception.GetType().Name, exception.Message));
				return;
			}

			foreach (string manifestResourceName in manifestResourceNames)
			{
				if (!manifestResourceName.EndsWith(ResourceSetSuffix, StringComparison.Ordinal))
				{
					// A raw embedded file - the code editor's syntax-highlighting definitions and such - whose bytes are
					// readable by definition: there is nothing to deserialize, so there is nothing here to fail.
					result.RawResources++;
					continue;
				}

				// A satellite assembly needs no special case and no lookup through its parent: its own manifest carries
				// the culture in the name (Microsoft.CodeAnalysis.CSharp.CSharpResources.cs.resources), so stripping the
				// suffix gives a base name that resolves in the satellite itself.
				string baseName = manifestResourceName.Substring(0, manifestResourceName.Length - ResourceSetSuffix.Length);
				result.ResourceSets++;
				subject.ResourceSets++;
				ReadResourceSet(assembly, baseName, subject, result);
			}
		}

		/// <summary>Reads every entry of one resource set, recording what fails.</summary>
		private static void ReadResourceSet(Assembly assembly, string baseName, Subject subject, Sweep result)
		{
			// Through ResourceManager and never a ResourceReader of this fixture's own: a .NET Framework assembly's set
			// is read by System.Resources.ResourceReader, while an SDK-built assembly's names
			// System.Resources.Extensions.DeserializingResourceReader and refuses the plain reader - so a sweep with the
			// wrong reader reports a failure that is not there, which is how the first measurement of the code editor
			// package went wrong. ResourceManager picks the reader each format needs.
			ResourceManager manager = new ResourceManager(baseName, assembly);
			ResourceSet set;
			try
			{
				set = manager.GetResourceSet(CultureInfo.InvariantCulture, true, true);
			}
			catch (Exception exception)
			{
				Record(result, subject.FileName, baseName, WholeSet, exception);
				return;
			}

			if (set == null)
			{
				// Reported rather than skipped silently: this fixture asked for a set the assembly's own manifest names.
				result.MissingSets.Add(subject.FileName + " / " + baseName);
				return;
			}

			using (set)
			{
				List<string> entryNames;
				try
				{
					entryNames = EntryNames(set);
				}
				catch (Exception exception)
				{
					// Reading the names did not get past whatever it was reading, so there is no one entry to name.
					Record(result, subject.FileName, baseName, WholeSet, exception);
					return;
				}

				foreach (string entryName in entryNames)
				{
					result.Entries++;
					subject.Entries++;
					try
					{
						// Reading the value is what deserializes it, and deserializing is what fails: the names alone
						// would leave a lazy reader's payload unread, which is the whole subject here.
						if (set.GetObject(entryName) != null)
							result.Values++;
					}
					catch (Exception exception)
					{
						Record(result, subject.FileName, baseName, entryName, exception);
					}
				}
			}
		}

		/// <summary>The names of one resource set's entries, read without reading a value.</summary>
		/// <remarks>
		/// Why the names first and the values one at a time after, rather than a <c>foreach</c> over the set: a resource
		/// enumerator's <c>Current</c> materializes the value, so one unreadable entry throws out of the <c>foreach</c>
		/// itself and the rest of that set is never read. Measured 2026-12-12 against the binary this guard exists for,
		/// the pre-replacement WeifenLuo 2.2 docking assembly taken out of history and dropped into the layout: that way
		/// its whole <c>Resources</c> set came back as one <c>(the set)</c> row, this way as its 23 unreadable images one
		/// by one. The enumerator's <c>Key</c> reads the name alone and <c>GetObject</c> then reads one value, so a
		/// failure is one row naming its entry and the set is still read to the end.
		/// </remarks>
		private static List<string> EntryNames(ResourceSet set)
		{
			List<string> result = new List<string>();
			IDictionaryEnumerator entries = set.GetEnumerator();
			while (entries.MoveNext())
				result.Add(Convert.ToString(entries.Key));
			return result;
		}

		/// <summary>Records one failure row; see <see cref="_recordedFailures"/> for the key's shape and why it is keyed on the file name.</summary>
		private static void Record(Sweep result, string fileName, string baseName, string entryName, Exception exception)
		{
			string key = String.Join(" | ", fileName, baseName, entryName, exception.GetType().Name);
			if (!result.Failures.ContainsKey(key))
				result.Failures.Add(key, exception.Message);
		}

		#endregion

		[Test]
		public void EveryThirdPartyResourceSetReadsEveryEntry()
		{
			Sweep sweep = _sweep.Value;

			Assert.That(sweep.Unloadable, Is.Empty, "assemblies the runtime layout ships that this process cannot load at all; a program that ships one fails at the first use of it");
			Assert.That(sweep.MissingSets, Is.Empty, "resource sets an assembly's own manifest names and ResourceManager answered with nothing");

			string[] unrecorded =
				sweep.Failures.Keys
					.Where(key => !_recordedFailures.ContainsKey(key))
					.OrderBy(key => key, StringComparer.Ordinal)
					.Select(key => key + ": " + sweep.Failures[key])
					.ToArray();
			Assert.That
			(
				unrecorded,
				Is.Empty,
				"resources of a shipped third-party assembly that this framework cannot read, which this fixture's failure table does not record."
					+ " A NotSupportedException naming BinaryFormatter is the usual one: the assembly was built for .NET Framework and keeps a"
					+ " picture in its resources as a BinaryFormatter payload, which .NET 9 and later refuse to deserialize, so every program"
					+ " shipping it fails at the moment it first needs that picture. Replace the component with one built for .NET, as"
					+ " ui-docking-replace and 37-ui-toolbox-replace-ascend did; record a row in _recordedFailures only for a failure a human"
					+ " has decided to live with, naming the ticket that answers it"
			);

			string[] drained =
				_recordedFailures.Keys
					.Where(key => !sweep.Failures.ContainsKey(key))
					.OrderBy(key => key, StringComparer.Ordinal)
					.Select(key => key + " (" + _recordedFailures[key] + ")")
					.ToArray();
			Assert.That(drained, Is.Empty, "rows of this fixture's failure table whose resource now reads, or whose assembly no longer ships: remove the row, and close the ticket it names if nothing else is left of it");
		}

		/// <summary>
		/// The guard on the case above, which would otherwise pass while checking nothing if the classification ever put
		/// every assembly in the "ours" bucket: four assemblies that must be swept and must yield resources. See
		/// <see cref="_anchorFileNames"/> for what each holds.
		/// </summary>
		[Test]
		public void TheSweepReachesTheAssembliesItMustReach()
		{
			Assert.That(_anchorFileNames, Does.Contain(AnchorInALibraryFolder), AnchorInALibraryFolder + " is recorded as the anchor in a library folder and is not an anchor at all; correct one or the other");

			Sweep sweep = _sweep.Value;
			foreach (string fileName in _anchorFileNames)
			{
				Subject subject;
				Assert.That
				(
					sweep.Subjects.TryGetValue(fileName, out subject),
					Is.True,
					String.Format("{0} is not among the third-party assemblies this fixture swept. Either the runtime layout no longer ships it - in which case drain it from _anchorFileNames, as a maintainer does when a component goes - or the classification now takes it for one of this repository's own, which would leave the sweep checking nothing", fileName)
				);
				Assert.That(subject.ResourceSets, Is.GreaterThan(0), String.Format("{0} was swept and has no resource set at all; it had one when this anchor was recorded", fileName));
				Assert.That(subject.Entries, Is.GreaterThan(0), String.Format("{0} was swept and every resource set in it is empty; they were not when this anchor was recorded", fileName));
			}

			// The anchor for the other half of the classification, which reads the shipped-package manifest rather than a
			// dependency file: a library folder's own third-party assembly.
			Assert.That
			(
				sweep.Subjects[AnchorInALibraryFolder].Paths.Any(IsInALibraryFolder),
				Is.True,
				String.Format("{0} was swept, and not out of the runtime layout's Libraries folder, so nothing here anchors the half of the classification that reads the shipped-package manifest", AnchorInALibraryFolder)
			);
		}
	}
}
