/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Text.Json;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.TestFixtures;

using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// <c>dataphor library list</c>, <c>register</c>, <c>validate</c> and <c>test</c>: what each one refuses, what
	/// <c>validate</c> makes of a library folder that is wrong in each of the ways a deployment gets one wrong, and what
	/// the two isolation modes of <c>test</c> do differently.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The <c>validate</c> cases build their libraries as descriptor files under a directory of their own and reach no
	/// server at all, which is the point of that verb and is what makes the odd shapes - a descriptor declaring another
	/// name, a requisite cycle, a file that is not there - cheap to construct.
	/// </para>
	/// <para>
	/// The <c>list</c>, <c>register</c> and <c>test</c> cases share one run folder with an engine started inside this
	/// process, rather than taking a folder each: registering the Frontend library is a second or two and the document
	/// system every <c>test</c> case needs is that library's. Each case names a library of its own, so nothing one case
	/// leaves in that catalog is anything another case asks about. The fixture points the static instance directory at a
	/// folder of this run's own for the whole of its run, so that no case reads or writes <c>%ProgramData%</c>.
	/// </para>
	/// <para>
	/// The commands are driven through the program's own entry point with the parser's output streams supplied, so that
	/// the exit code under test is the one an operator's script sees.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: the cases start engines in this process (see the note on TestServerInstance), and the
	// fixture redirects the static instance directory for the whole of its run.
	public class CliLibraryCommandTest
	{
		/// <summary>The instance the shared run folder's engine is started as; it is in no instance list.</summary>
		private const string InstanceName = "CliLibrary";

		/// <summary>The version every library this fixture writes carries, so that a report can be asserted on it.</summary>
		private const string ProbeVersion = "1.2.3.4";

		/// <summary>A library with nothing in it: the registration this fixture asks for and reads back.</summary>
		private const string RegistrableLibrary = "Probe.Registrable";

		/// <summary>Two documents, the second of which creates what the first created.</summary>
		private const string TwoDocumentLibrary = "Probe.Two";

		/// <summary>A document that never finishes, and one after it that does.</summary>
		private const string SlowLibrary = "Probe.Slow";

		/// <summary><see cref="SlowLibrary"/> again, for a second attempt that meets nothing the first one left behind.</summary>
		private const string SlowAgainLibrary = "Probe.SlowAgain";

		/// <summary>A library with a documents folder and no documents in it.</summary>
		private const string EmptyLibrary = "Probe.Empty";

		/// <summary>A library whose registration script leaves a deferred check on a type of its own, then raises.</summary>
		private const string FailingRegistrationLibrary = "Probe.FailingRegistration";

		/// <summary>What <see cref="FailingRegistrationLibrary"/>'s registration script raises.</summary>
		private const string FailingRegistrationMessage = "registration failed on purpose";

		private string _instanceListDirectory;
		private string _runDirectory;
		private string _librariesDirectory;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instanceListDirectory = TestEnvironment.NewDirectory("CliLibraryInstanceList");
			InstanceManager.InstanceDirectory = _instanceListDirectory;

			_runDirectory = TestEnvironment.NewDirectory("CliLibraryRun");
			_librariesDirectory = Path.Combine(_runDirectory, TestServerInstance.LibrariesFolderName);

			// Frontend because a library's documents are read through its document system, and SimpleDevice because
			// Frontend requires it. The engine creates General in the library directory itself.
			TestEnvironment.CopyLibraries(_librariesDirectory, new string[] { "Frontend", "SimpleDevice" });

			WriteLibrary(_librariesDirectory, RegistrableLibrary);
			WriteLibrary(_librariesDirectory, EmptyLibrary);
			WriteLibrary
			(
				_librariesDirectory,
				FailingRegistrationLibrary,
				// The type of its own, the reference and the child row are each needed for the cleanup the failure leaves
				// to touch the library's types; see FailedRegistrationCleanupTest.
				new Document
				(
					"Register",
					"create type ProbeID like String;\r\n" +
					"create table ProbeParent { ID : ProbeID, key { ID } };\r\n" +
					"create table ProbeChild { ID : ProbeID, ParentID : ProbeID, key { ID }, reference ProbeChild_ProbeParent { ParentID } references ProbeParent { ID } };\r\n" +
					"insert row { ProbeID('P') ID } into ProbeParent;\r\n" +
					"insert row { ProbeID('C') ID, ProbeID('P') ParentID } into ProbeChild;\r\n" +
					"raise Error('" + FailingRegistrationMessage + "');\r\n"
				)
			);
			WriteLibrary
			(
				_librariesDirectory,
				TwoDocumentLibrary,
				new Document("AlphaCreate", "create table ProbeOne { ID : Integer, key { ID } };"),
				// Ordinal order of name is the order the documents run in, so this one is second. It is called
				// "Discovery" deliberately: an isolated run keeps each document's catalog in a folder named after it,
				// beside the folder of the engine that discovered the document list, and a document whose own name
				// collided with that folder would start on the catalog the first document left behind.
				new Document("Discovery", "create table ProbeOne { ID : Integer, key { ID } };")
			);
			WriteSlowLibrary(_librariesDirectory, SlowLibrary, "ProbeAfterTheSlowOne");
			WriteSlowLibrary(_librariesDirectory, SlowAgainLibrary, "ProbeAfterTheSlowOneAgain");

			// Registered once for every test case that needs the document system. A failure here is a failure of the
			// fixture rather than of a case, so it is raised with what the program said.
			Invocation registered = Invoke(InProcess("library", "register", "Frontend"));
			if (registered.ExitCode != ExitCode.Success)
				throw new InvalidOperationException("The fixture could not register the Frontend library.\r\n" + registered.Diagnosis);
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			// Cleared rather than put back: the property resolves the whole order rather than reporting what was set, so
			// there is no prior value to save.
			InstanceManager.InstanceDirectory = null;
			if (_runDirectory != null)
			{
				TestEnvironment.TryDeleteDirectory(_runDirectory);
				_runDirectory = null;
			}
			if (_instanceListDirectory != null)
			{
				TestEnvironment.TryDeleteDirectory(_instanceListDirectory);
				_instanceListDirectory = null;
			}
		}

		#region What the four verbs refuse

		private sealed class Refused
		{
			public Refused(string[] args, string messageFragment)
			{
				Args = args;
				MessageFragment = messageFragment;
			}

			public readonly string[] Args;

			/// <summary>Part of the diagnosis the caller must be given, so that a refusal says what to do instead.</summary>
			public readonly string MessageFragment;

			public override string ToString()
			{
				return String.Join(" ", Args);
			}
		}

		private static readonly Refused[] _refused =
			new Refused[]
			{
				// The group with no verb, and a verb that does not exist.
				new Refused(new string[] { "library" }, "Required command was not provided"),
				new Refused(new string[] { "library", "nope" }, "nope"),

				// Each verb's own positional, missing.
				new Refused(new string[] { "library", "register" }, "'library' missing"),
				new Refused(new string[] { "library", "test" }, "'library' missing"),

				// validate is a check of files, so the directories to check are not optional.
				new Refused(new string[] { "library", "validate" }, "'--library-directory' is required"),

				// A positional that is a misspelled switch. With a free positional on a command the parser would
				// otherwise bind it there and register a library of that name; see D4Commands.RejectSwitchShapedValues.
				new Refused(new string[] { "library", "register", "--no-reconcilation" }, "looks like an option"),

				// --available reads this machine's directories and connects to nothing, so a switch that names a server
				// to connect to cannot mean anything beside it.
				new Refused(new string[] { "library", "list", "--available", "--host", "appserver" }, "--available"),
				new Refused(new string[] { "library", "list", "--available", "--instance-directory", "d:\\x" }, "--available starts none"),
				// And the switch that starts the engine itself, for the same reason: --available starts none.
				new Refused(new string[] { "library", "list", "--available", "--in-process" }, "--available starts none"),

				// The directory switches still need --in-process everywhere else, --available being the one command that
				// reads them itself.
				new Refused(new string[] { "library", "list", "--library-directory", "d:\\x" }, "--in-process"),

				// --isolate starts an engine per document, which only means something for an engine this program starts.
				new Refused(new string[] { "library", "test", "Probe", "--isolate" }, "--in-process"),

				// A timeout already past would report a timeout for a document that is running perfectly well.
				new Refused(new string[] { "library", "test", "Probe", "--timeout", "0" }, "one or more"),

				// The two output formats the rest of the program takes, and no others.
				new Refused(new string[] { "library", "list", "--output", "xml" }, "text"),
				new Refused(new string[] { "library", "test", "Probe", "--output", "xml" }, "text")
			};

		[Test]
		public void EveryRefusedCommandLineExitsWithTheUsageCodeAndSaysWhy()
		{
			Assert.Multiple
			(
				() =>
				{
					foreach (Refused refused in _refused)
					{
						Invocation refusal = Invoke(refused.Args);

						Assert.That(refusal.ExitCode, Is.EqualTo(ExitCode.UsageError), String.Format("\"{0}\" was not refused with the usage exit code", refused));

						// Both streams: System.CommandLine splits its own usage diagnostics across them, and this suite
						// deliberately does not fight that (the exit code is the contract).
						Assert.That
						(
							refusal.Output + refusal.Error,
							Does.Contain(refused.MessageFragment),
							String.Format("\"{0}\" was refused without saying what is wrong", refused)
						);
					}
				}
			);
		}

		#endregion

		#region validate

		[Test]
		public void ValidateReportsEveryProblemOfOneLibraryAndNotJustTheFirst()
		{
			// Three of the five checks at once, on one library, because reporting all of them rather than stopping at the
			// first is itself what this verb promises a deployment.
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateAll");
			try
			{
				Schema.Library library = NewLibrary("Probe.Wrong");
				library.Name = "Probe.SomethingElse"; // what the descriptor declares, which a server ignores
				library.Files.Add(new Schema.FileReference("NotThere.dll", true));
				WriteDescriptor(directory, "Probe.Wrong", library);
				WriteDocument(directory, "Probe.Wrong", new Document("Truncated", "create table Oops { ID : Integer"));

				Invocation validated = Invoke("library", "validate", "--library-directory", directory);

				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						// The name the descriptor declares, and the name a server would read the library as.
						Assert.That(validated.Output, Does.Contain("Probe.SomethingElse"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("Probe.Wrong"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("NotThere.dll"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("Truncated.d4"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("3 problems"), validated.Diagnosis);
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ValidateOfANameWhoseDescriptorIsAbsentSaysWhatTheFolderHolds()
		{
			// The trap behind bug-attach-library-is-silent-when-it-finds-nothing, from the other side: the descriptor's
			// file name is built from the library's name, so a folder holding a descriptor under another name is not the
			// library the folder is called.
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateAbsent");
			try
			{
				Directory.CreateDirectory(Path.Combine(directory, "Probe.Named"));
				WriteDescriptor(directory, "Probe.Named", NewLibrary("Probe.Other"), "Probe.Other.d4l");

				Invocation validated = Invoke("library", "validate", "--library-directory", directory, "Probe.Named");

				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(validated.Output, Does.Contain("Probe.Named.d4l"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("Probe.Other.d4l"), validated.Diagnosis);
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ValidateReportsADescriptorItCannotRead()
		{
			// Both shapes of unreadable: a file that is not well-formed XML at all, and one that is well formed and is not
			// a library. The deserializer's own message has to reach the operator with the file named, and not as a stack
			// trace.
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateUnreadable");
			try
			{
				Directory.CreateDirectory(Path.Combine(directory, "Probe.Malformed"));
				File.WriteAllText(Path.Combine(directory, "Probe.Malformed", "Probe.Malformed.d4l"), "<?xml version=\"1.0\"?><library name=\"Probe.Malformed\"");
				Directory.CreateDirectory(Path.Combine(directory, "Probe.NotALibrary"));
				File.WriteAllText
				(
					Path.Combine(directory, "Probe.NotALibrary", "Probe.NotALibrary.d4l"),
					"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<notalibrary xmlns=\"Alphora.Dataphor.DAE.Schema,Alphora.Dataphor.DAE\" />\r\n"
				);

				Invocation validated = Invoke("library", "validate", "--library-directory", directory);

				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(validated.Output, Does.Contain("Probe.Malformed.d4l"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("Probe.NotALibrary.d4l"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Contain("could not be read"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Not.Contain("   at Alphora"), "the report carried a stack trace");
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ValidateFindsARequisiteInTheSecondOfSeveralLibraryDirectories()
		{
			// Several library directories is a supported configuration that nothing else tests
			// (debt-multiple-library-directories-are-untested), so this verb must not assume one. The two directories that
			// are not directories at all are here as well: each is reported and neither stops the check.
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateDirectories");
			try
			{
				string first = Path.Combine(directory, "First");
				string second = Path.Combine(directory, "Second");
				Directory.CreateDirectory(first);
				Directory.CreateDirectory(second);

				Schema.Library needs = NewLibrary("Probe.Needs");
				needs.Libraries.Add(new Schema.LibraryReference("Probe.Needed", VersionNumber.Parse(ProbeVersion)));
				WriteDescriptor(first, "Probe.Needs", needs);
				WriteDescriptor(second, "Probe.Needed", NewLibrary("Probe.Needed"));

				string notADirectory = Path.Combine(directory, "AFile");
				File.WriteAllText(notADirectory, "not a directory");

				Invocation validated =
					Invoke
					(
						"library",
						"validate",
						"--library-directory",
						first,
						"--library-directory",
						second,
						"--library-directory",
						Path.Combine(directory, "NotThere"),
						"--library-directory",
						notADirectory,
						"Probe.Needs"
					);

				// Exit 1 for the two directories, and the library itself passed: a requisite is looked for in every
				// directory given.
				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(validated.Output, Does.Contain("Probe.Needs: ok"), validated.Diagnosis);
						Assert.That(validated.Error, Does.Contain("is not there"), validated.Diagnosis);
						Assert.That(validated.Error, Does.Contain("is a file, not a directory"), validated.Diagnosis);
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ValidateReportsADocumentNoServerWillList()
		{
			// A file whose name is not a D4 identifier is a document to nobody: the Frontend library's document system
			// lists it under no name, so "library test" neither runs it nor can report it as skipped - against a server
			// in another process it cannot see the file at all. This verb reads the folder, so this is where it is said.
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateDocumentName");
			try
			{
				WriteDescriptor(directory, "Probe.Names", NewLibrary("Probe.Names"));
				WriteDocument(directory, "Probe.Names", new Document("my-script", "create table ProbeNamed { ID : Integer, key { ID } };"));
				WriteDocument(directory, "Probe.Names", new Document("Reportable", "create table ProbeNamed { ID : Integer, key { ID } };"));

				Invocation validated = Invoke("library", "validate", "--library-directory", directory);

				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(validated.Output, Does.Contain("my-script.d4"), validated.Diagnosis);
						// One problem, not two: the document that parses and carries a nameable name is not a problem,
						// and the unnameable one is reported once rather than also being reported as unparseable.
						Assert.That(validated.Output, Does.Contain("1 problem"), validated.Diagnosis);
						Assert.That(validated.Output, Does.Not.Contain("Reportable"), validated.Diagnosis);
					}
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ValidateReportsACircularRequisiteRatherThanWalkingIt()
		{
			string directory = TestEnvironment.NewDirectory("CliLibraryValidateCycle");
			try
			{
				Schema.Library first = NewLibrary("Probe.First");
				first.Libraries.Add(new Schema.LibraryReference("Probe.Second", VersionNumber.Parse(ProbeVersion)));
				WriteDescriptor(directory, "Probe.First", first);

				Schema.Library second = NewLibrary("Probe.Second");
				second.Libraries.Add(new Schema.LibraryReference("Probe.First", VersionNumber.Parse(ProbeVersion)));
				WriteDescriptor(directory, "Probe.Second", second);

				Invocation validated = Invoke("library", "validate", "--library-directory", directory);

				Assert.That(validated.ExitCode, Is.EqualTo(ExitCode.Failure), validated.Diagnosis);
				Assert.That(validated.Output, Does.Contain("Probe.First requires Probe.Second requires Probe.First"), validated.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		#endregion

		#region list

		[Test]
		public void ListingWhatIsAvailableAsksNoServerAndCreatesNothing()
		{
			// Reading an available list goes through the library directories, and library loading elsewhere in the product
			// writes into them: a server creates General there, rewrites descriptors and creates a folder per library under
			// the instance directory (LibraryUtility.LoadFromFile does that last one for the suspect-information file,
			// which is why this verb reads the descriptors itself). So the whole run folder is compared before and after,
			// directories included, and so is this run's instance list.
			string directory = TestEnvironment.NewDirectory("CliLibraryAvailable");
			try
			{
				string libraries = Path.Combine(directory, TestServerInstance.LibrariesFolderName);
				TestEnvironment.CopyLibraries(libraries, new string[] { "SimpleDevice" });
				WriteLibrary(libraries, "Probe.Listed");

				List<string> runFolderBefore = Snapshot(directory);
				List<string> instanceListBefore = Snapshot(_instanceListDirectory);

				Invocation listed = Invoke("library", "list", "--available", "--library-directory", libraries, "--output", "json");

				Assert.That(listed.ExitCode, Is.EqualTo(ExitCode.Success), listed.Diagnosis);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(Snapshot(directory), Is.EqualTo(runFolderBefore), "listing what is available changed the library directory");
						Assert.That(Snapshot(_instanceListDirectory), Is.EqualTo(instanceListBefore), "listing what is available changed the instance list");
					}
				);

				using (JsonDocument document = JsonDocument.Parse(listed.Output))
				{
					JsonElement listing = document.RootElement;
					JsonElement probe = Entry(listing, "Probe.Listed", listed);
					Assert.Multiple
					(
						() =>
						{
							Assert.That(probe.GetProperty("versionOnDisk").GetString(), Is.EqualTo(ProbeVersion), listed.Diagnosis);
							// Null and not false: no server was asked, so this listing cannot say.
							Assert.That(probe.GetProperty("registered").ValueKind, Is.EqualTo(JsonValueKind.Null), listed.Diagnosis);
							Assert.That(Entry(listing, "SimpleDevice", listed).GetProperty("directory").GetString(), Is.EqualTo(Path.Combine(libraries, "SimpleDevice")), listed.Diagnosis);
						}
					);
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ListingAnInstanceSaysWhichLibrariesAreRegisteredAndAtWhichVersion()
		{
			Invocation listed = Invoke(InProcess("library", "list", "--output", "json"));
			Assert.That(listed.ExitCode, Is.EqualTo(ExitCode.Success), listed.Diagnosis);

			using (JsonDocument document = JsonDocument.Parse(listed.Output))
			{
				JsonElement listing = document.RootElement;
				JsonElement frontend = Entry(listing, "Frontend", listed);
				JsonElement probe = Entry(listing, EmptyLibrary, listed);
				Assert.Multiple
				(
					() =>
					{
						// Registered by the fixture, so both versions are known and are the same one. Compared with each
						// other rather than with a number written here: the version is the shipped library's own.
						Assert.That(frontend.GetProperty("registered").GetBoolean(), Is.True, listed.Diagnosis);
						Assert.That(frontend.GetProperty("versionRegistered").GetString(), Is.EqualTo(frontend.GetProperty("versionOnDisk").GetString()), listed.Diagnosis);

						// Available and not registered, which is the state a stalled deployment leaves behind.
						Assert.That(probe.GetProperty("registered").GetBoolean(), Is.False, listed.Diagnosis);
						Assert.That(probe.GetProperty("versionOnDisk").GetString(), Is.EqualTo(ProbeVersion), listed.Diagnosis);
						Assert.That(probe.GetProperty("versionRegistered").ValueKind, Is.EqualTo(JsonValueKind.Null), listed.Diagnosis);
					}
				);
			}
		}

		#endregion

		#region register

		[Test]
		public void RegisteringALibraryReportsTheVersionItIsNowRegisteredAt()
		{
			Invocation registered = Invoke(InProcess("library", "register", RegistrableLibrary));

			Assert.That(registered.ExitCode, Is.EqualTo(ExitCode.Success), registered.Diagnosis);
			Assert.Multiple
			(
				() =>
				{
					Assert.That(registered.Output, Does.Contain(RegistrableLibrary), registered.Diagnosis);
					// The version comes from the catalog after the registration rather than from the descriptor the
					// command was given, which is what makes this report evidence that the registration happened.
					Assert.That(registered.Output, Does.Contain(ProbeVersion), registered.Diagnosis);
				}
			);
		}

		[Test]
		public void RegisteringALibraryNoDirectoryProvidesFailsWithItsNameInTheMessage()
		{
			Invocation registered = Invoke(InProcess("library", "register", "Probe.NoSuchLibrary"));

			Assert.That(registered.ExitCode, Is.EqualTo(ExitCode.Failure), registered.Diagnosis);
			Assert.That(registered.Error, Does.Contain("Probe.NoSuchLibrary"), registered.Diagnosis);
		}

		/// <summary>
		/// The error an operator is shown for a registration script that raises is the one it raised. The command stops its
		/// process in a finally, so an exception from stopping it used to replace the script's error with
		/// "Object "&lt;library&gt;" not found", naming the library as missing when it was its script that failed.
		/// </summary>
		[Test]
		public void RegisteringALibraryWhoseScriptRaisesReportsWhatTheScriptRaised()
		{
			Invocation registered = Invoke(InProcess("library", "register", FailingRegistrationLibrary));

			Assert.That(registered.ExitCode, Is.EqualTo(ExitCode.Failure), registered.Diagnosis);
			Assert.That(registered.Error, Does.Contain(FailingRegistrationMessage), registered.Diagnosis);
		}

		#endregion

		#region test

		[Test]
		public void ADocumentThatBreaksTheNextOneFailsAgainstOneServerAndPassesWithIsolate()
		{
			// The one case that proves the two modes are different. Against one server the second document meets what the
			// first created and fails; with an engine of its own it does not.
			Invocation shared = Invoke(InProcess("library", "test", TwoDocumentLibrary, "--output", "json"));
			Assert.That(shared.ExitCode, Is.EqualTo(ExitCode.Failure), shared.Diagnosis);
			using (JsonDocument document = JsonDocument.Parse(shared.Output))
			{
				JsonElement run = document.RootElement;
				Assert.Multiple
				(
					() =>
					{
						Assert.That(run.GetProperty("mode").GetString(), Is.EqualTo("shared"), shared.Diagnosis);
						Assert.That(DocumentEntry(run, "AlphaCreate", shared).GetProperty("succeeded").GetBoolean(), Is.True, shared.Diagnosis);
						Assert.That(DocumentEntry(run, "Discovery", shared).GetProperty("succeeded").GetBoolean(), Is.False, shared.Diagnosis);
						Assert.That(DocumentEntry(run, "Discovery", shared).GetProperty("message").GetString(), Does.Contain("ProbeOne"), shared.Diagnosis);
					}
				);
			}

			Invocation isolated = Invoke(InProcess("library", "test", TwoDocumentLibrary, "--isolate", "--output", "json"));
			Assert.That(isolated.ExitCode, Is.EqualTo(ExitCode.Success), isolated.Diagnosis);
			using (JsonDocument document = JsonDocument.Parse(isolated.Output))
			{
				JsonElement run = document.RootElement;
				Assert.Multiple
				(
					() =>
					{
						Assert.That(run.GetProperty("mode").GetString(), Is.EqualTo("isolated"), isolated.Diagnosis);
						Assert.That(run.GetProperty("passed").GetInt32(), Is.EqualTo(2), isolated.Diagnosis);
						Assert.That(run.GetProperty("failed").GetInt32(), Is.EqualTo(0), isolated.Diagnosis);
					}
				);
			}
		}

		[Test]
		public void ADocumentThatDoesNotFinishIsAFailureAndTheRunGoesOn()
		{
			// Two seconds rather than the default two minutes, so that the case is cheap; what it is about is that the
			// document is stopped, reported as a timeout, and followed by the next one.
			int timeout = 2;
			Invocation tested = TestSlowLibrary(SlowLibrary, timeout);

			// A busy machine can need more than two seconds for the document that should pass, so that one outcome is
			// tried again with a longer limit. A longer limit from the start would cost every run the whole of it, because
			// Forever always uses all it is given - which is also why the second attempt cannot hide a command that
			// charges one document's time to the next.
			if (TimedOut(tested, "ZSucceeds"))
			{
				timeout = 30;
				TestContext.Progress.WriteLine("ZSucceeds did not finish within 2 s; trying again with {0} s.\r\n{1}", timeout, tested.Diagnosis);
				tested = TestSlowLibrary(SlowAgainLibrary, timeout);
			}

			using (JsonDocument document = JsonDocument.Parse(tested.Output))
			{
				JsonElement run = document.RootElement;
				JsonElement forever = DocumentEntry(run, "Forever", tested);
				Assert.Multiple
				(
					() =>
					{
						Assert.That(forever.GetProperty("succeeded").GetBoolean(), Is.False, tested.Diagnosis);
						Assert.That(forever.GetProperty("timedOut").GetBoolean(), Is.True, tested.Diagnosis);
						Assert.That(forever.GetProperty("message").GetString(), Does.Contain(String.Format("within {0} s", timeout)), tested.Diagnosis);
						Assert.That(DocumentEntry(run, "ZSucceeds", tested).GetProperty("succeeded").GetBoolean(), Is.True, tested.Diagnosis);
					}
				);
			}
		}

		/// <summary>Runs one of the slow libraries, which must fail because its first document never finishes.</summary>
		private Invocation TestSlowLibrary(string libraryName, int timeout)
		{
			Invocation result = Invoke(InProcess("library", "test", libraryName, "--timeout", timeout.ToString(), "--output", "json"));
			Assert.That(result.ExitCode, Is.EqualTo(ExitCode.Failure), result.Diagnosis);
			return result;
		}

		private static bool TimedOut(Invocation tested, string documentName)
		{
			using (JsonDocument document = JsonDocument.Parse(tested.Output))
				return DocumentEntry(document.RootElement, documentName, tested).GetProperty("timedOut").GetBoolean();
		}

		[Test]
		public void ALibraryWithNoDocumentsIsARunOfNothingAndASuccess()
		{
			Invocation tested = Invoke(InProcess("library", "test", EmptyLibrary, "--output", "json"));

			Assert.That(tested.ExitCode, Is.EqualTo(ExitCode.Success), tested.Diagnosis);
			using (JsonDocument document = JsonDocument.Parse(tested.Output))
				Assert.That(document.RootElement.GetProperty("documentCount").GetInt32(), Is.EqualTo(0), tested.Diagnosis);
		}

		[Test]
		public void ADocumentNameThatMatchesNothingIsAUsageErrorNamingWhatWasAvailable()
		{
			Invocation tested = Invoke(InProcess("library", "test", TwoDocumentLibrary, "--document", "NoSuchDocument"));

			Assert.That(tested.ExitCode, Is.EqualTo(ExitCode.UsageError), tested.Diagnosis);
			Assert.Multiple
			(
				() =>
				{
					Assert.That(tested.Error, Does.Contain("NoSuchDocument"), tested.Diagnosis);
					Assert.That(tested.Error, Does.Contain("AlphaCreate"), tested.Diagnosis);
				}
			);
		}

		#endregion

		#region The libraries this fixture writes

		/// <summary>One document of a library this fixture writes: its name, and the D4 in it.</summary>
		private sealed class Document
		{
			public Document(string name, string text)
			{
				Name = name;
				Text = text;
			}

			public readonly string Name;
			public readonly string Text;
		}

		/// <summary>A library of a document that never finishes and one after it that creates <paramref name="tableName"/>.</summary>
		private static void WriteSlowLibrary(string libraryDirectory, string name, string tableName)
		{
			WriteLibrary
			(
				libraryDirectory,
				name,
				new Document("Forever", "var LCounter : Integer := 0;\r\nwhile true do\r\n\tLCounter := LCounter + 1;"),
				new Document("ZSucceeds", "create table " + tableName + " { ID : Integer, key { ID } };")
			);
		}

		/// <summary>A library of this fixture's own, with a documents folder holding <paramref name="documents"/>.</summary>
		private static void WriteLibrary(string libraryDirectory, string name, params Document[] documents)
		{
			WriteDescriptor(libraryDirectory, name, NewLibrary(name));
			Directory.CreateDirectory(Path.Combine(libraryDirectory, name, "Documents"));
			foreach (Document document in documents)
				WriteDocument(libraryDirectory, name, document);
		}

		/// <summary>A library requiring nothing, carrying nothing, at this fixture's version.</summary>
		private static Schema.Library NewLibrary(string name)
		{
			Schema.Library result = new Schema.Library(name);
			result.Version = VersionNumber.Parse(ProbeVersion);
			return result;
		}

		private static void WriteDescriptor(string libraryDirectory, string folderName, Schema.Library library)
		{
			WriteDescriptor(libraryDirectory, folderName, library, folderName + ".d4l");
		}

		/// <summary>
		/// Writes a descriptor with the serializer the product writes one with, so that what these cases read back is the
		/// format a server reads.
		/// </summary>
		/// <param name="folderName">The folder, which is the name a server reads the library as - not necessarily the name the descriptor declares.</param>
		private static void WriteDescriptor(string libraryDirectory, string folderName, Schema.Library library, string fileName)
		{
			string folder = Path.Combine(libraryDirectory, folderName);
			Directory.CreateDirectory(folder);
			Schema.LibraryUtility.SaveToFile(library, Path.Combine(folder, fileName));
		}

		private static void WriteDocument(string libraryDirectory, string name, Document document)
		{
			string documents = Path.Combine(libraryDirectory, name, "Documents");
			Directory.CreateDirectory(documents);
			File.WriteAllText(Path.Combine(documents, document.Name + ".d4"), document.Text);
		}

		/// <summary>Every directory and file under <paramref name="directory"/>, each file with its length.</summary>
		/// <remarks>
		/// The directories as well as the files, because what library loading creates under an instance directory is an
		/// empty folder per library, which a listing of files alone would not notice.
		/// </remarks>
		private static List<string> Snapshot(string directory)
		{
			List<string> result = new List<string>();
			foreach (string folder in Directory.GetDirectories(directory, "*", SearchOption.AllDirectories))
				result.Add("dir  " + Path.GetRelativePath(directory, folder));
			foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
				result.Add(String.Format("file {0} {1}", Path.GetRelativePath(directory, file), new FileInfo(file).Length));
			result.Sort(StringComparer.Ordinal);
			return result;
		}

		#endregion

		#region The run folder and the command lines

		/// <summary>The given command line with the switches that start an engine over this fixture's run folder appended.</summary>
		private string[] InProcess(params string[] args)
		{
			List<string> result = new List<string>(args);
			result.Add("--in-process");
			result.Add("--instance");
			result.Add(InstanceName);
			result.Add("--library-directory");
			result.Add(_librariesDirectory);
			result.Add("--instance-directory");
			result.Add(Path.Combine(_runDirectory, TestServerInstance.InstanceFolderName));
			return result.ToArray();
		}

		/// <summary>The listing's entry for one library, or a failure naming what the listing held instead.</summary>
		private static JsonElement Entry(JsonElement listing, string name, Invocation invocation)
		{
			foreach (JsonElement entry in listing.EnumerateArray())
				if (entry.GetProperty("name").GetString() == name)
					return entry;
			Assert.Fail(String.Format("The listing has no entry for \"{0}\".\r\n{1}", name, invocation.Diagnosis));
			return default(JsonElement);
		}

		/// <summary>The run's entry for one document, or a failure naming what the run held instead.</summary>
		private static JsonElement DocumentEntry(JsonElement run, string name, Invocation invocation)
		{
			foreach (JsonElement entry in run.GetProperty("documents").EnumerateArray())
				if (entry.GetProperty("name").GetString() == name)
					return entry;
			Assert.Fail(String.Format("The run has no entry for the document \"{0}\".\r\n{1}", name, invocation.Diagnosis));
			return default(JsonElement);
		}

		/// <summary>What one run of the program produced.</summary>
		private sealed class Invocation
		{
			public int ExitCode;
			public string Output;
			public string Error;
			public string CommandLine;

			/// <summary>What to put in a failing assertion: the command line, and both streams.</summary>
			public string Diagnosis
			{
				get { return String.Format("dataphor {0}\r\nexit code {1}\r\nstandard output:\r\n{2}\r\nstandard error:\r\n{3}", CommandLine, ExitCode, Output, Error); }
			}
		}

		private static Invocation Invoke(params string[] args)
		{
			StringWriter output = new StringWriter();
			StringWriter error = new StringWriter();
			InvocationConfiguration configuration = new InvocationConfiguration();
			configuration.Output = output;
			configuration.Error = error;

			Invocation result = new Invocation();
			result.CommandLine = String.Join(" ", args);
			result.ExitCode = Program.Run(args, configuration);
			result.Output = output.ToString();
			result.Error = error.ToString();
			return result;
		}

		#endregion
	}
}
