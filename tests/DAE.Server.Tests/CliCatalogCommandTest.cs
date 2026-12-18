/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Data.SQLite;
using System.IO;
using System.Text;
using System.Text.Json;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// <c>dataphor catalog rebuild</c>, <c>export</c> and <c>verify</c>: what each one refuses before it does anything,
	/// and what each one does against an engine started inside this process.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every case here runs against an in-process engine in a directory of its own under the run folder, so none needs a
	/// port, a service or any state of this machine's: there is nothing in these three verbs that a remote connection
	/// reaches differently, the connection being <c>ConnectionOptions</c>' and covered by
	/// <c>CliD4CommandTest</c>. The fixture points the static instance directory at a folder of this run's own for the
	/// whole of its run, so that no case reads or writes <c>%ProgramData%</c>.
	/// </para>
	/// <para>
	/// The commands are driven through the program's own entry point with the parser's output streams supplied, so that
	/// the exit code under test is the one an operator's script sees.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: the cases start engines in this process (see the note on TestServerInstance), and the
	// fixture redirects the static instance directory for the whole of its run.
	public class CliCatalogCommandTest
	{
		/// <summary>
		/// The one instance this fixture puts in its instance list: an instance whose catalog is a database on a SQL
		/// Server rather than a file, which is what <c>--fresh</c> has to refuse.
		/// </summary>
		private const string DatabaseStoreInstanceName = "CliCatalogDatabaseStore";

		private const string DatabaseStoreClassName = "Alphora.Dataphor.DAE.Store.MSSQL.MSSQLStore,Alphora.Dataphor.DAE.MSSQL";

		/// <summary>The device-user password the export cases write and then look for, in one form or the other.</summary>
		private const string DeviceUserPassword = "export-device-secret";

		/// <summary>What a sealed secret's stored form starts with, which is how the default export's device-user statement is recognized.</summary>
		/// <remarks>
		/// The engine's own constant rather than the six characters spelled again: this fixture asks whether the value in the file
		/// is <em>a sealed secret</em>, not what that form is - which is <c>InstanceSecretKeyTest</c>'s - so a later change to the
		/// form must not fail a case about the command line.
		/// </remarks>
		private const string SealedSecretPrefix = Schema.SecurityUtility.SealedSecretPrefix;

		/// <summary>This run's own instance list, which the commands read in place of the machine's.</summary>
		private string _instanceListDirectory;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instanceListDirectory = TestEnvironment.NewDirectory("CliCatalogInstanceList");
			InstanceManager.InstanceDirectory = _instanceListDirectory;

			// Written once, with the one instance a case needs to find in the list. Every other case names an instance
			// that is in no list, which is the case an operator's rebuild is: the default configuration with the two
			// directory switches applied over it.
			InstanceConfiguration configuration = new InstanceConfiguration();
			ServerConfiguration onADatabase = new ServerConfiguration();
			onADatabase.Name = DatabaseStoreInstanceName;
			onADatabase.PortNumber = 18063;
			onADatabase.CatalogStoreClassName = DatabaseStoreClassName;
			// A server nothing can reach. The case that reads this entry is refused before anything connects, which is
			// the property it exists to prove.
			onADatabase.CatalogStoreConnectionString = "Data Source=NoSuchHost;Initial Catalog=NoSuchCatalog";
			configuration.Instances.Add(onADatabase);
			configuration.Save(Path.Combine(_instanceListDirectory, InstanceManager.InstanceConfigurationFileName));
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			// Cleared rather than put back: the property resolves the whole order rather than reporting what was set, so
			// there is no prior value to save.
			InstanceManager.InstanceDirectory = null;
			if (_instanceListDirectory != null)
			{
				TestEnvironment.TryDeleteDirectory(_instanceListDirectory);
				_instanceListDirectory = null;
			}
		}

		#region What the three verbs refuse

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
				new Refused(new string[] { "catalog" }, "Required command was not provided"),
				new Refused(new string[] { "catalog", "nope" }, "nope"),

				// A rebuild that would do nothing at all, which is almost always a command line that lost a switch.
				new Refused(new string[] { "catalog", "rebuild" }, "would do nothing"),

				// --fresh deletes a file on this machine, so it only means something for an engine this program starts.
				new Refused(new string[] { "catalog", "rebuild", "--fresh", "--yes", "--script", "x.d4" }, "--in-process"),

				// --yes answers the confirmation --fresh asks for; with no --fresh it answers nothing.
				new Refused(new string[] { "catalog", "rebuild", "--in-process", "--yes", "--script", "x.d4" }, "drop --yes"),

				// The two export selections are two different scripts, so one of them at most.
				new Refused(new string[] { "catalog", "export", "--library", "General", "--server-state" }, "two different scripts"),

				// export has no --output: its result is one D4 script and not a table. Refused with the reason rather
				// than with the parser's "unrecognized argument", which would leave an operator who knows --output from
				// the d4 commands guessing.
				new Refused(new string[] { "catalog", "export", "--output", "json" }, "--output does not apply"),

				// verify does take --output, and takes only the two formats the rest of the program takes.
				new Refused(new string[] { "catalog", "verify", "--output", "xml" }, "text"),

				// A selection given nothing, which is a deployment script whose variable was not set. Refused rather
				// than taken as "no selection": an export that wrote the library loads under a command line that asked
				// for one library's objects, and exited 0, is the same silent success as an empty script for an
				// unregistered library.
				new Refused(new string[] { "catalog", "export", "--library", "" }, "no library name"),
				new Refused(new string[] { "catalog", "export", "--output-file", "" }, "no path"),

				// --include-secrets puts the recoverable back-end passwords in the clear, and only --server-state writes them.
				// Refused rather than ignored: a deployment that asked for them and was handed a script without them would find
				// that out on the machine it was rebuilding onto.
				new Refused(new string[] { "catalog", "export", "--include-secrets" }, "applies to --server-state"),
				new Refused(new string[] { "catalog", "export", "--library", "General", "--include-secrets" }, "applies to --server-state")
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

		#region verify

		[Test]
		public void VerifyOfABareEngineWalksEveryCatalogObjectAndFindsNoFailure()
		{
			// The case that pins the object-set rule (the remarks on CatalogCommands.ObjectsToVerifyExpression). A bare
			// catalog is the engine's own System set and every object in it is correct by construction, so a rule that
			// walks the wrong rows shows up here and nowhere else: too much, and the objects that belong to another
			// object - a column, a key, a representation - fail to resolve and are reported as failures; too little, and
			// the count falls short of what the catalog holds.
			string directory = NewRunDirectory("CliCatalogVerifyBare");
			try
			{
				Invocation verified = Invoke(InProcess(directory, "CliCatalogVerifyBare", "catalog", "verify", "--output", "json"));
				Assert.That(verified.ExitCode, Is.EqualTo(ExitCode.Success), verified.Diagnosis);

				int objectsChecked;
				using (JsonDocument document = JsonDocument.Parse(verified.Output))
				{
					JsonElement root = document.RootElement;
					Assert.That(root.GetProperty("succeeded").GetBoolean(), Is.True, verified.Diagnosis);
					Assert.That(root.GetProperty("failureCount").GetInt32(), Is.EqualTo(0), verified.Diagnosis);
					Assert.That(root.GetProperty("failures").GetArrayLength(), Is.EqualTo(0), verified.Diagnosis);
					objectsChecked = root.GetProperty("objectsChecked").GetInt32();
				}

				// Compared with what the same catalog says it holds rather than with a number written here: a bare
				// catalog's object count is a function of the engine and moves with it, and what this case is about is
				// that the walk covers the catalog objects and nothing else.
				Invocation counted = Invoke(InProcess(directory, "CliCatalogVerifyBare", "d4", "eval", "Count(CatalogObjects)", "--output", "json"));
				Assert.That(counted.ExitCode, Is.EqualTo(ExitCode.Success), counted.Diagnosis);
				using (JsonDocument document = JsonDocument.Parse(counted.Output))
					Assert.That
					(
						objectsChecked,
						Is.EqualTo(Int32.Parse(document.RootElement.GetProperty("batches")[0].GetProperty("value").GetString())),
						"verify did not ask for exactly the catalog objects this catalog holds: " + verified.Diagnosis
					);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void VerifyReportsAnObjectWhoseStoredDefinitionCannotBeLoaded()
		{
			// The other half of the boundary the bare-engine case sits on, and the case that says the verb is not
			// vacuous: a walk that reported zero failures whatever the catalog held would pass that one and be useless.
			// The catalog is loaded lazily, so a stored definition that cannot be read is found only when something asks
			// for the object - in a deployment, when a user opens a form - and asking for all of them is what this verb
			// is. The definition is corrupted in the store file directly because nothing a server will accept creates a
			// broken object: the engine checks a definition on the way in.
			string directory = NewRunDirectory("CliCatalogVerifyBroken");
			try
			{
				string script = Path.Combine(directory, "widget.d4");
				File.WriteAllText(script, "create table BrokenWidget { ID : Integer, key { ID } };\r\n");

				Invocation created = Invoke(InProcess(directory, "CliCatalogVerifyBroken", "catalog", "rebuild", "--script", script));
				Assert.That(created.ExitCode, Is.EqualTo(ExitCode.Success), created.Diagnosis);

				int broken = CorruptTheStoredDefinitionOf(directory, "BrokenWidget");
				Assert.That(broken, Is.EqualTo(1), "the object's row was not found in the catalog store, so nothing was corrupted");

				Invocation verified = Invoke(InProcess(directory, "CliCatalogVerifyBroken", "catalog", "verify", "--output", "json"));

				Assert.That(verified.ExitCode, Is.EqualTo(ExitCode.Failure), verified.Diagnosis);
				using (JsonDocument document = JsonDocument.Parse(verified.Output))
				{
					JsonElement root = document.RootElement;
					Assert.That(root.GetProperty("succeeded").GetBoolean(), Is.False, verified.Diagnosis);
					// One failure and not the whole catalog: a walk that gave up at the first bad object, or one that
					// left a process unusable after a raise, would report the rest as broken too.
					Assert.That(root.GetProperty("failureCount").GetInt32(), Is.EqualTo(1), verified.Diagnosis);
					Assert.That(root.GetProperty("objectsChecked").GetInt32(), Is.GreaterThan(1), verified.Diagnosis);

					JsonElement failure = root.GetProperty("failures")[0];
					Assert.That(failure.GetProperty("name").GetString(), Does.Contain("BrokenWidget"), verified.Diagnosis);
					Assert.That(failure.GetProperty("library").GetString(), Is.EqualTo("General"), verified.Diagnosis);
					Assert.That(failure.GetProperty("id").GetInt32(), Is.GreaterThan(0), verified.Diagnosis);
					Assert.That(failure.GetProperty("message").GetString(), Does.Contain("deserialize"), verified.Diagnosis);
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>Writes nonsense over the stored definition of the named object, and says how many rows it changed.</summary>
		/// <remarks>
		/// The emitted D4 the catalog store keeps for each object is what a lazy load reads back and compiles, so this is
		/// what a catalog with a broken object looks like from the engine's side. Without pooling, so that nothing holds
		/// the file open when the run folder is deleted.
		/// </remarks>
		private static int CorruptTheStoredDefinitionOf(string directory, string objectName)
		{
			string connectionString =
				new SQLiteConnectionStringBuilder
				{
					DataSource = Path.Combine(CatalogDirectoryOf(directory), DefaultCatalogStoreFileName),
					Pooling = false
				}.ConnectionString;

			using (SQLiteConnection connection = new SQLiteConnection(connectionString))
			{
				connection.Open();
				using (SQLiteCommand command = new SQLiteCommand("update DAEObjects set ServerData = 'this is not D4 at all' where Name like '%' || @Name", connection))
				{
					command.Parameters.AddWithValue("@Name", objectName);
					return command.ExecuteNonQuery();
				}
			}
		}

		#endregion

		#region rebuild

		[Test]
		public void AFreshRebuildRegistersALibraryRunsItsScriptsAndSurvivesARestart()
		{
			// The end-to-end claim the verb makes, at the smallest layer that shows it: StoreRebuildWorkflowTest's
			// sequence driven from a command line. Frontend is registered rather than SimpleDevice although SimpleDevice
			// is the cheaper library, because Frontend requires it: the engine registering a library's requisites is what
			// makes naming an application's top library enough, and that is a claim --help makes.
			string directory = NewRunDirectory("CliCatalogRebuild", "SimpleDevice", "Frontend");
			try
			{
				string scripts = Path.Combine(directory, "Scripts");
				Directory.CreateDirectory(scripts);
				string schema = Path.Combine(scripts, "schema.d4");
				File.WriteAllText(schema, "create table RebuiltWidget { ID : Integer, Name : String, key { ID } };\r\n");
				string security = Path.Combine(scripts, "security.d4");
				File.WriteAllText(security, "create role RebuiltReader;\r\nGrantRightToRole('System.CreateUser', 'RebuiltReader');\r\n");

				Invocation rebuilt =
					Invoke
					(
						InProcess
						(
							directory,
							"CliCatalogRebuild",
							"catalog", "rebuild", "--fresh", "--yes",
							"--register", "Frontend",
							"--script", schema,
							"--script", security
						)
					);

				Assert.That(rebuilt.ExitCode, Is.EqualTo(ExitCode.Success), rebuilt.Diagnosis);
				Assert.That(rebuilt.Output, Does.Contain("Registered library \"Frontend\""), rebuilt.Diagnosis);
				Assert.That(rebuilt.Output, Does.Contain(schema), rebuilt.Diagnosis);
				Assert.That(rebuilt.Output, Does.Contain(security), rebuilt.Diagnosis);
				Assert.That(rebuilt.Output, Does.Not.Contain("FAILED"), rebuilt.Diagnosis);
				// Said out loud because it is surprising, and because the assertion below is what it is for.
				Assert.That(rebuilt.Output, Does.Contain("Current library set back to \"General\""), rebuilt.Diagnosis);

				// The engine the rebuild started has been stopped by here, so the next invocation is a restart: it opens
				// the catalog the rebuild left behind and finds what the scripts created in it.
				Invocation read =
					Invoke
					(
						InProcess
						(
							directory,
							"CliCatalogRebuild",
							"d4", "eval",
							"row { exists (LoadedLibraries where Name = 'Frontend') Frontend,"
								+ " exists (LoadedLibraries where Name = 'SimpleDevice') Requisite,"
								+ " exists (CatalogObjects where Name = 'General.RebuiltWidget') Widget,"
								+ " exists (CatalogObjects where Name = 'General.RebuiltReader') Role }",
							"--output", "json"
						)
					);

				Assert.That(read.ExitCode, Is.EqualTo(ExitCode.Success), read.Diagnosis);
				using (JsonDocument document = JsonDocument.Parse(read.Output))
				{
					JsonElement row = document.RootElement.GetProperty("batches")[0].GetProperty("rows")[0];
					Assert.That(row[0].GetString(), Is.EqualTo("True"), "Frontend is not registered after the restart: " + read.Diagnosis);
					Assert.That(row[1].GetString(), Is.EqualTo("True"), "Frontend's requisite SimpleDevice is not registered after the restart: " + read.Diagnosis);
					// Asked for by qualified name, which is the assertion that pins where a rebuild's scripts create
					// their objects: registering a library leaves the session's current library set to that library
					// (measured 2026-11-30), so without the rebuild putting it back these two would be
					// Frontend.RebuiltWidget and Frontend.RebuiltReader, and the same script run with no --register
					// would create them in General - a rebuild that is not reproducible.
					Assert.That(row[2].GetString(), Is.EqualTo("True"), "the first script's table is not in General after the restart: " + read.Diagnosis);
					Assert.That(row[3].GetString(), Is.EqualTo("True"), "the second script's role is not in General after the restart: " + read.Diagnosis);
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void FreshDeletesTheCatalogStoreAndEverySidecarBesideIt()
		{
			// StoreRebuildWorkflowTest asserts that a stopped SQLite catalog directory holds only the catalog file; a
			// --fresh that deleted that file and left a write-ahead log or a journal behind would start the next server
			// on a half-deleted catalog, which is worse than a failure. The sidecars are written by hand because a clean
			// stop drains them, so an engine this test stops leaves none to delete.
			string directory = NewRunDirectory("CliCatalogFresh");
			try
			{
				// An engine started and stopped, so that there is a real catalog store to delete.
				Invocation created = Invoke(InProcess(directory, "CliCatalogFresh", "d4", "eval", "1"));
				Assert.That(created.ExitCode, Is.EqualTo(ExitCode.Success), created.Diagnosis);

				string catalogDirectory = CatalogDirectoryOf(directory);
				string catalogFile = Path.Combine(catalogDirectory, DefaultCatalogStoreFileName);
				Assert.That(File.Exists(catalogFile), Is.True, "the engine did not write the catalog store file this case is about deleting");
				File.WriteAllText(catalogFile + "-wal", "not a real write-ahead log");
				File.WriteAllText(catalogFile + "-shm", "not a real shared-memory file");

				Invocation emptied = Invoke(InProcess(directory, "CliCatalogFresh", "catalog", "rebuild", "--fresh", "--yes"));

				Assert.That(emptied.ExitCode, Is.EqualTo(ExitCode.Success), emptied.Diagnosis);
				// The path is printed before the delete, because an operator has to be able to see that it is the one
				// they meant.
				Assert.That(emptied.Output, Does.Contain(catalogFile), emptied.Diagnosis);
				Assert.That
				(
					Directory.GetFiles(catalogDirectory),
					Is.Empty,
					"the catalog directory still holds files after --fresh: " + emptied.Diagnosis
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void FreshIsRefusedForAnInstanceWhoseCatalogIsNotAFile()
		{
			// The SQL Server and PostgreSQL stores keep the catalog in a database on a server, where "delete the
			// catalog" means dropping tables on someone else's server. Refused before anything is resolved or
			// connected, which is why this case needs no database server to show it.
			Invocation refused = Invoke("catalog", "rebuild", "--fresh", "--yes", "--in-process", "--instance", DatabaseStoreInstanceName);

			Assert.That(refused.ExitCode, Is.EqualTo(ExitCode.UsageError), refused.Diagnosis);
			Assert.That(refused.Error, Does.Contain(DatabaseStoreClassName), refused.Diagnosis);
			Assert.That(refused.Error, Does.Contain("without --fresh"), refused.Diagnosis);
			// Not the store's connection string: the message names the class, and a store connection string can carry a
			// password (ServerCommands' listing leaves it out for the same reason).
			Assert.That(refused.Output + refused.Error, Does.Not.Contain("NoSuchHost"), refused.Diagnosis);
		}

		[Test]
		public void FreshSaysTheInstanceIsRunningRatherThanReportingAFilePermission()
		{
			// An open catalog store file cannot be deleted, and the one thing that holds one open is a server running on
			// the instance. The framework's own message for that is a sharing violation, which says nothing an operator
			// can act on.
			string directory = NewRunDirectory("CliCatalogFreshRunning");
			Server running = null;
			try
			{
				running = StartAnEngineOn(directory, "CliCatalogFreshRunning");

				Invocation refused = Invoke(InProcess(directory, "CliCatalogFreshRunning", "catalog", "rebuild", "--fresh", "--yes"));

				Assert.That(refused.ExitCode, Is.EqualTo(ExitCode.Failure), refused.Diagnosis);
				Assert.That(refused.Error, Does.Contain("stop it first"), refused.Diagnosis);
				Assert.That(refused.Error, Does.Contain(Path.Combine(CatalogDirectoryOf(directory), DefaultCatalogStoreFileName)), refused.Diagnosis);
				Assert.That(File.Exists(Path.Combine(CatalogDirectoryOf(directory), DefaultCatalogStoreFileName)), Is.True, "the catalog store was deleted from under a running server");
			}
			finally
			{
				if (running != null)
					running.Stop();
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AScriptFileThatIsNotThereStopsTheRunBeforeAnythingElseHappens()
		{
			// A rebuild that silently skipped a step is the failure mode this verb exists to prevent, and a rebuild that
			// registered half an application and then stopped at a file it could not open would leave the instance worse
			// off than it started. So every script file is read before anything is registered and before --fresh deletes
			// anything: here, nothing starts at all, which is what the absent instance folder proves.
			string directory = NewRunDirectory("CliCatalogMissingScript", "SimpleDevice");
			try
			{
				Invocation ran =
					Invoke
					(
						InProcess
						(
							directory,
							"CliCatalogMissingScript",
							"catalog", "rebuild",
							"--register", "SimpleDevice",
							"--script", Path.Combine(directory, "Scripts", "there-is-no-such-file.d4")
						)
					);

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Failure), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain("there-is-no-such-file.d4"), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain("nothing was registered and nothing was run"), ran.Diagnosis);
				Assert.That(ran.Output, Is.Empty, ran.Diagnosis);
				Assert.That
				(
					Directory.Exists(Path.Combine(directory, TestServerInstance.InstanceFolderName)),
					Is.False,
					"an engine was started although a script file could not be read"
				);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnEmptyScriptFileIsASuccessWithNoBatches()
		{
			string directory = NewRunDirectory("CliCatalogEmptyScript");
			try
			{
				string empty = Path.Combine(directory, "empty.d4");
				File.WriteAllText(empty, String.Empty);

				Invocation ran = Invoke(InProcess(directory, "CliCatalogEmptyScript", "catalog", "rebuild", "--script", empty));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("Ran"), ran.Diagnosis);
				Assert.That(ran.Error, Is.Empty, ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AScriptThatFailsIsReportedAndOnlyStopOnErrorStopsTheRun()
		{
			// What an operator reads when a rebuild of a real application goes wrong, which is the path this verb exists
			// for and the one where a wrong report costs the most: a rebuild that exited 1 saying "1 failed" and nothing
			// about which of the scripts after it ran would leave an operator guessing what state the catalog is in. Both
			// arms are here because the default and --stop-on-error disagree on exactly that, and the summary line is how
			// they say so.
			string directory = NewRunDirectory("CliCatalogFailingScript");
			try
			{
				string first = Path.Combine(directory, "first.d4");
				File.WriteAllText(first, "create table FirstWidget { ID : Integer, key { ID } };\r\n");
				// A type that is not there: a compile error rather than a run-time one, so the script fails whole and the
				// catalog is left as it was.
				string failing = Path.Combine(directory, "failing.d4");
				File.WriteAllText(failing, "create table FailingWidget { ID : NoSuchType, key { ID } };\r\n");
				string last = Path.Combine(directory, "last.d4");
				File.WriteAllText(last, "create table LastWidget { ID : Integer, key { ID } };\r\n");

				Invocation ran = Invoke(InProcess(directory, "CliCatalogFailingScript", "catalog", "rebuild", "--script", first, "--script", failing, "--script", last));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Failure), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("FAILED \"" + failing + "\""), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain("NoSuchType"), ran.Diagnosis);
				// The scripts on either side of the failure ran, and the summary says how many of how many did: "1 of 3
				// failed" alone would read as though the other two had been skipped.
				Assert.That(ran.Output, Does.Contain("Ran \"" + last + "\""), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("3 of 3 scripts ran, 1 failed"), ran.Diagnosis);

				// The other arm, over the catalog the first run left: the failing script stops the run, so the one after
				// it is not reported at all and the summary says what stopped there.
				Invocation stopped =
					Invoke
					(
						InProcess
						(
							directory,
							"CliCatalogFailingScript",
							"catalog", "rebuild", "--stop-on-error",
							"--script", failing,
							"--script", last
						)
					);

				Assert.That(stopped.ExitCode, Is.EqualTo(ExitCode.Failure), stopped.Diagnosis);
				Assert.That(stopped.Output, Does.Contain("1 of 2 scripts ran, 1 failed; --stop-on-error stopped the run there"), stopped.Diagnosis);
				Assert.That(stopped.Output, Does.Not.Contain(last), stopped.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ALibraryThatIsNotInTheLibraryDirectoriesIsReportedWithThoseDirectories()
		{
			// The engine's own message for a library it cannot find is Object "<name>" not found, which names no
			// directory - and the mistake behind it is nearly always a rebuild pointed at the wrong library folder.
			string directory = NewRunDirectory("CliCatalogMissingLibrary");
			try
			{
				Invocation ran = Invoke(InProcess(directory, "CliCatalogMissingLibrary", "catalog", "rebuild", "--register", "NoSuchLibrary"));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Failure), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain("NoSuchLibrary"), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain(Path.Combine(directory, TestServerInstance.LibrariesFolderName)), ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ALibraryThatIsAlreadyRegisteredIsAStepThatDidNothing()
		{
			// An operator re-running a rebuild hits this on every library of the set. The engine's RegisterLibrary is
			// itself a no-op for a library that is already loaded, so what is at stake is the report: a step that says
			// it registered something when it did nothing is a rebuild an operator cannot read.
			string directory = NewRunDirectory("CliCatalogReRegister", "SimpleDevice");
			try
			{
				Invocation ran =
					Invoke
					(
						InProcess
						(
							directory,
							"CliCatalogReRegister",
							"catalog", "rebuild",
							"--register", "SimpleDevice",
							"--register", "SimpleDevice"
						)
					);

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("Registered library \"SimpleDevice\""), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("was already registered; nothing was done"), ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		#endregion

		#region export

		[Test]
		public void ExportOfALibraryThatIsNotRegisteredIsAFailureAndNotAnEmptyScript()
		{
			// Measured 2026-11-30: ScriptLibrary does not raise for a library the server has not registered. It emits the
			// objects of the named library, and a library that is not loaded has none, so it answers with an empty string
			// and the verb would exit 0 having written an empty file - which a deployment would then carry forward as its
			// application's catalog. Both halves of the distinction are asked for here: a library the server has available
			// but has not registered, and a name it has never heard of.
			string directory = NewRunDirectory("CliCatalogExportMissing", "SimpleDevice");
			try
			{
				Invocation unregistered = Invoke(InProcess(directory, "CliCatalogExportMissing", "catalog", "export", "--library", "SimpleDevice"));
				Assert.That(unregistered.ExitCode, Is.EqualTo(ExitCode.Failure), unregistered.Diagnosis);
				Assert.That(unregistered.Error, Does.Contain("SimpleDevice"), unregistered.Diagnosis);
				Assert.That(unregistered.Error, Does.Contain("register it first"), unregistered.Diagnosis);
				Assert.That(unregistered.Output, Is.Empty, unregistered.Diagnosis);

				Invocation unknown = Invoke(InProcess(directory, "CliCatalogExportMissing", "catalog", "export", "--library", "NoSuchLibrary"));
				Assert.That(unknown.ExitCode, Is.EqualTo(ExitCode.Failure), unknown.Diagnosis);
				Assert.That(unknown.Error, Does.Contain("NoSuchLibrary"), unknown.Diagnosis);
				Assert.That(unknown.Error, Does.Contain("no library of that name"), unknown.Diagnosis);
				Assert.That(unknown.Output, Is.Empty, unknown.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void ExportWritesTheFileExactlyAsTheEmitterProducedItAndCreatesTheDirectory()
		{
			// The exported script is read in Dataphoria and fed back to catalog rebuild, so it has to round-trip: the
			// bytes of the file must be the emitted text in UTF-8 with no byte-order mark and with the emitter's own
			// carriage-return/line-feed pairs, because a plain StreamReader - which is what dataphor d4 run, D4Runner
			// and this program all read a script with - takes a file with no mark as UTF-8.
			string directory = NewRunDirectory("CliCatalogExportFile");
			try
			{
				string path = Path.Combine(directory, "written", "catalog.d4");

				Invocation exported = Invoke(InProcess(directory, "CliCatalogExportFile", "catalog", "export", "--output-file", path));
				Assert.That(exported.ExitCode, Is.EqualTo(ExitCode.Success), exported.Diagnosis);
				Assert.That(exported.Output, Does.Contain("Created the directory"), exported.Diagnosis);
				Assert.That(File.Exists(path), Is.True, exported.Diagnosis);

				byte[] written = File.ReadAllBytes(path);
				Assert.That(written.Length, Is.GreaterThan(0), "the exported script is empty, so this case proves nothing about its bytes");
				Assert.That
				(
					(written.Length >= 3) && (written[0] == 0xEF) && (written[1] == 0xBB) && (written[2] == 0xBF),
					Is.False,
					"the exported script carries a byte-order mark"
				);

				string text = Encoding.UTF8.GetString(written);
				// Every line feed is part of a pair: the emitter writes CRLF (TextEmitter.NewLine), and a file whose
				// endings had been translated to bare line feeds would not be the text the server emitted.
				for (int index = 0; index < text.Length; index++)
					if (text[index] == '\n')
						Assert.That(index > 0 && text[index - 1] == '\r', Is.True, "the exported script carries a line feed that is not part of a CRLF pair");
				Assert.That(text, Does.Contain("\r\n"), "the exported script carries no line break at all, so the ending check above proves nothing");

				// What the default selection emits, characterized because the 3.x reference page for ScriptCatalog says
				// it "returns a D4 script that would create the entire catalog" and it does not: it emits a LoadLibrary
				// statement per registered library and nothing else. General is the one library a bare engine has
				// registered, so this is that whole script. The help text and the user's guide describe the selections
				// by what they emit because of this, and a change in the engine that made it emit objects as well
				// should be a decision rather than a surprise.
				Assert.That(text, Does.Contain("LoadLibrary('General');"), exported.Diagnosis);
				Assert.That(text, Does.Not.Contain("create "), "the default export emitted object definitions as well as the library loads: " + exported.Diagnosis);

				// What the same instance writes to standard output, which is the same emitted text by another route.
				Invocation toStandardOutput = Invoke(InProcess(directory, "CliCatalogExportFile", "catalog", "export"));
				Assert.That(toStandardOutput.ExitCode, Is.EqualTo(ExitCode.Success), toStandardOutput.Diagnosis);
				Assert.That(toStandardOutput.Output, Is.EqualTo(text), "the file and standard output did not carry the same script");

				// A second export over the file says it replaced it rather than saying nothing about it.
				Invocation again = Invoke(InProcess(directory, "CliCatalogExportFile", "catalog", "export", "--output-file", path));
				Assert.That(again.ExitCode, Is.EqualTo(ExitCode.Success), again.Diagnosis);
				Assert.That(again.Output, Does.Contain("Replaced the file"), again.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void IncludeSecretsWritesADeviceUserPasswordInTheClearAndWarnsAboutTheFileItWrote()
		{
			// The cross-machine half of the rebuild workflow. A device user's password is sealed under the instance's own key, so
			// the default state script replays on that instance and nowhere else; --include-secrets is how an operator asks for the
			// password itself, and what it then has to say is that the file it wrote is a credential. Both scripts are asked for
			// over the same instance directory, so the second one unseals what the first one emitted sealed.
			string directory = NewRunDirectory("CliCatalogExportSecrets");
			try
			{
				string setup = Path.Combine(directory, "setup.d4");
				File.WriteAllText
				(
					setup,
					"create device ExportSecretsDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };\r\n"
						+ "CreateDeviceUser('Admin', Name('ExportSecretsDevice'), 'DeviceLogin', '" + DeviceUserPassword + "');\r\n"
				);

				Invocation prepared = Invoke(InProcess(directory, "CliCatalogExportSecrets", "catalog", "rebuild", "--script", setup));
				Assert.That(prepared.ExitCode, Is.EqualTo(ExitCode.Success), prepared.Diagnosis);

				string sealedPath = Path.Combine(directory, "state.d4");
				Invocation sealedExport = Invoke(InProcess(directory, "CliCatalogExportSecrets", "catalog", "export", "--server-state", "--output-file", sealedPath));
				Assert.That(sealedExport.ExitCode, Is.EqualTo(ExitCode.Success), sealedExport.Diagnosis);
				string sealedScript = File.ReadAllText(sealedPath);
				Assert.That(sealedScript, Does.Contain("CreateDeviceUserWithEncryptedPassword("), sealedExport.Diagnosis);
				Assert.That(sealedScript, Does.Contain(SealedSecretPrefix), sealedExport.Diagnosis);
				Assert.That(sealedScript, Does.Not.Contain(DeviceUserPassword), "the default export wrote the device user's password in the clear");
				Assert.That(sealedExport.Error, Is.Empty, "the default export warned about a secret it did not write: " + sealedExport.Diagnosis);

				string plainPath = Path.Combine(directory, "state-with-secrets.d4");
				Invocation plainExport = Invoke(InProcess(directory, "CliCatalogExportSecrets", "catalog", "export", "--server-state", "--include-secrets", "--output-file", plainPath));
				Assert.That(plainExport.ExitCode, Is.EqualTo(ExitCode.Success), plainExport.Diagnosis);
				string plainScript = File.ReadAllText(plainPath);

				// The plaintext form calls the operator that seals what it is given, which is the only one the instance being
				// rebuilt onto would accept a password in the clear from.
				Assert.That(plainScript, Does.Contain("CreateDeviceUser('Admin'"), plainExport.Diagnosis);
				Assert.That(plainScript, Does.Contain(DeviceUserPassword), plainExport.Diagnosis);
				Assert.That(plainScript, Does.Not.Contain("CreateDeviceUserWithEncryptedPassword("), plainExport.Diagnosis);
				Assert.That(plainScript, Does.Not.Contain(SealedSecretPrefix), plainExport.Diagnosis);

				// The warning is on standard error and names the file, because that is the file the operator now has to protect -
				// and it is not in the script, which has to stay the bytes the server emitted.
				Assert.That(plainExport.Error, Does.Contain("WARNING"), plainExport.Diagnosis);
				Assert.That(plainExport.Error, Does.Contain(Path.GetFullPath(plainPath)), plainExport.Diagnosis);
				Assert.That(plainScript, Does.Not.Contain("WARNING"), "the warning was written into the script");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		#endregion

		#region The run folder and the command lines

		/// <summary>The name of the catalog store file an instance that configures no store of its own ends up with.</summary>
		/// <remarks>
		/// Built from the engine's own constants rather than spelled here, so that this fixture asks about the file the
		/// engine would create. Note that it is not the file the suite's own instances carry: TestServerInstance
		/// configures a connection string of its own and gets DAECatalog with no extension.
		/// </remarks>
		private static string DefaultCatalogStoreFileName
		{
			get { return Path.ChangeExtension(Server.DefaultCatalogDatabaseName, ".sqlite"); }
		}

		private static string CatalogDirectoryOf(string directory)
		{
			return Path.Combine(directory, TestServerInstance.InstanceFolderName, Server.DefaultCatalogDirectory);
		}

		/// <summary>A run folder with a library directory holding the named libraries, or an empty one for none.</summary>
		/// <remarks>
		/// The engine requires a library directory and writes into it - it creates General there - so it is never
		/// pointed at the runtime layout or the repository.
		/// </remarks>
		private static string NewRunDirectory(string name, params string[] libraries)
		{
			string result = TestEnvironment.NewDirectory(name);
			TestEnvironment.CopyLibraries(Path.Combine(result, TestServerInstance.LibrariesFolderName), libraries);
			return result;
		}

		/// <summary>
		/// An engine of this test's own over <paramref name="directory"/>, started and left running, with the catalog
		/// store an instance that configures none gets.
		/// </summary>
		/// <remarks>
		/// Not a <see cref="TestServerInstance"/>, deliberately: that class configures a catalog store connection string
		/// of its own, so its catalog file is not the file the command line resolves for an instance that is in no
		/// instance list. What this case is about is the two naming the same file.
		/// </remarks>
		private static Server StartAnEngineOn(string directory, string instanceName)
		{
			ServerConfiguration configuration = new ServerConfiguration();
			configuration.Name = instanceName;
			configuration.LibraryDirectories = Path.Combine(directory, TestServerInstance.LibrariesFolderName);
			configuration.InstanceDirectory = Path.Combine(directory, TestServerInstance.InstanceFolderName);

			Server result = new Server();
			configuration.ApplyTo(result);
			result.LoggingEnabled = TestEnvironment.LoggingEnabled;
			try
			{
				result.Start();
				return result;
			}
			catch
			{
				result.Dispose();
				throw;
			}
		}

		/// <summary>The given command line with the switches that start an engine over <paramref name="directory"/> appended.</summary>
		private static string[] InProcess(string directory, string instanceName, params string[] args)
		{
			List<string> result = new List<string>(args);
			result.Add("--in-process");
			result.Add("--instance");
			result.Add(instanceName);
			result.Add("--library-directory");
			result.Add(Path.Combine(directory, TestServerInstance.LibrariesFolderName));
			result.Add("--instance-directory");
			result.Add(Path.Combine(directory, TestServerInstance.InstanceFolderName));
			return result.ToArray();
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
