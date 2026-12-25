/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Reflection;

using NUnit.Framework;

using Microsoft.Data.SqlClient;

using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Connection.PGSQL;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Where the tests read the runtime layout from, and the temporary folder they write into: one per test process,
	/// under %TEMP%\Dataphor.Tests. Nothing a test does should reach outside that folder.
	/// </summary>
	/// <remarks>
	/// The runtime-layout lookups, the temporary folders and the library copying are
	/// <see cref="TestFixtureEnvironment"/>'s since test-ui-smoke, and are forwarded from here so that this suite's call
	/// sites did not have to move with them; they are in tests/TestFixtures because tests/UI.Tests needs them too. What
	/// is still this class's own is the repository and goldens paths, which are recorded in this assembly, and the
	/// database-server settings, which no hosted server has any business with.
	/// </remarks>
	public static class TestEnvironment
	{
		/// <summary>The AssemblyMetadata key under which the project file records $(DataphorLayoutDir) of the configuration being built.</summary>
		public const string LayoutDirectoryMetadataKey = TestFixtureEnvironment.LayoutDirectoryMetadataKey;

		/// <summary>The AssemblyMetadata key under which the project file records the test server program's build output.</summary>
		public const string TestHarnessPathMetadataKey = TestFixtureEnvironment.TestHarnessPathMetadataKey;

		/// <summary>The AssemblyMetadata key under which the project file records the repository's root directory.</summary>
		public const string RepositoryDirectoryMetadataKey = "DataphorRepositoryDir";

		/// <summary>The AssemblyMetadata key under which the project file records the directory holding the checked-in golden files.</summary>
		public const string GoldensDirectoryMetadataKey = "DataphorGoldensDir";

		/// <summary>The AssemblyMetadata key under which the project file records $(DataphorInstallerDir), where the MSI is built.</summary>
		public const string InstallerDirectoryMetadataKey = "DataphorInstallerDir";

		/// <summary>The AssemblyMetadata key under which the project file records $(DataphorImageDir), the tree the MSI is made of.</summary>
		public const string ImageDirectoryMetadataKey = "DataphorImageDir";

		/// <summary>Set to 1 to turn on the engine's logging and keep every test directory; see AGENTS.md "Build and test".</summary>
		public const string LoggingVariable = TestFixtureEnvironment.LoggingVariable;

		/// <summary>
		/// Set to a connection string naming a <em>SQL Server</em> - not a database - to run the passes that need a live one;
		/// see AGENTS.md "Build and test". Every pass that reads it puts its own database on whatever is set.
		/// </summary>
		public const string MSSQLVariable = "DATAPHOR_TEST_MSSQL";

		public const string RunRootName = TestFixtureEnvironment.RunRootName;

		// The members below are TestFixtureEnvironment's (tests/TestFixtures), forwarded so that this suite's call sites
		// and this file's own remarks stay where they were: test-ui-smoke moved the temporary folders, the runtime-layout
		// lookups and the library copying into a project tests/UI.Tests can reference too.
		public static bool KeepFiles => TestFixtureEnvironment.KeepFiles;

		/// <summary>
		/// Whether test servers log. Off by default because a logging server also creates and writes the Windows event-log
		/// source when the process is elevated, as on CI runners.
		/// </summary>
		public static bool LoggingEnabled => TestFixtureEnvironment.LoggingEnabled;

		public static string LayoutDirectory => TestFixtureEnvironment.LayoutDirectory;

		public static string LibrariesDirectory => TestFixtureEnvironment.LibrariesDirectory;

		public static string BinDirectory => TestFixtureEnvironment.BinDirectory;

		/// <summary>The test server program (tests/TestHarness), which a fixture starts as a child process.</summary>
		public static string TestHarnessPath => TestFixtureEnvironment.TestHarnessPath;

		/// <summary>This process's folder, %TEMP%\Dataphor.Tests\&lt;process id&gt;-&lt;random&gt;.</summary>
		public static string RunDirectory => TestFixtureEnvironment.RunDirectory;

		/// <summary>Creates a new, empty, uniquely named folder in <see cref="RunDirectory"/> and returns its absolute path.</summary>
		public static string NewDirectory(string name)
		{
			return TestFixtureEnvironment.NewDirectory(name);
		}

		/// <summary>Deletes a test directory, best effort, unless <see cref="KeepFiles"/>.</summary>
		public static void TryDeleteDirectory(string directory)
		{
			TestFixtureEnvironment.TryDeleteDirectory(directory);
		}

		/// <summary>Copies each named library folder of the runtime layout, recursively, into <paramref name="targetDirectory"/>.</summary>
		public static void CopyLibraries(string targetDirectory, IEnumerable<string> names)
		{
			TestFixtureEnvironment.CopyLibraries(targetDirectory, names);
		}

		/// <summary>
		/// Copies each of <paramref name="sourceDirectories"/>, recursively, into <paramref name="targetDirectory"/>,
		/// keeping each folder's own name - which is the library name a server reads it as.
		/// </summary>
		public static void CopyLibraryFolders(string targetDirectory, IEnumerable<string> sourceDirectories)
		{
			TestFixtureEnvironment.CopyLibraryFolders(targetDirectory, sourceDirectories);
		}

		/// <summary>Copies a folder recursively; <paramref name="target"/> may exist, but must not already hold the files copied.</summary>
		public static void CopyDirectory(string source, string target)
		{
			TestFixtureEnvironment.CopyDirectory(source, target);
		}

		/// <summary>What the project file recorded under <paramref name="key"/>, or null.</summary>
		/// <remarks>Its own, rather than TestFixtureEnvironment's: the repository and goldens paths below are recorded in <em>this</em> assembly.</remarks>
		private static string Metadata(string key)
		{
			string result = null;
			foreach (AssemblyMetadataAttribute attribute in typeof(TestEnvironment).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
				if (attribute.Key == key)
					result = attribute.Value;
			return result;
		}

		// Lazy<T> caches a failure, so every test that needs the repository fails with the same message.
		private static readonly Lazy<string> _repositoryDirectory = new Lazy<string>(FindRepositoryDirectory);
		/// <summary>
		/// The repository's own root, for the corpus tests that read source files (D4 scripts, form documents) rather than
		/// the runtime layout. The layout holds only the libraries the build assembles, so a test that must see everything
		/// in the tree reads the tree.
		/// </summary>
		public static string RepositoryDirectory => _repositoryDirectory.Value;

		private static string FindRepositoryDirectory()
		{
			string repositoryDirectory = Metadata(RepositoryDirectoryMetadataKey);
			if (String.IsNullOrEmpty(repositoryDirectory))
				throw new InvalidOperationException(String.Format("The test assembly does not record the repository directory (AssemblyMetadata \"{0}\"). Build it through its project file: dotnet build Dataphor.slnx", RepositoryDirectoryMetadataKey));

			// The solution file is the marker the whole suite identifies the repository by; its absence means the recorded
			// path is stale (a moved or copied test assembly), which is worth saying plainly rather than failing later.
			if (!File.Exists(Path.Combine(repositoryDirectory, "Dataphor.slnx")))
				throw new InvalidOperationException(String.Format("The recorded repository directory \"{0}\" does not hold Dataphor.slnx. Rebuild the test project: dotnet build Dataphor.slnx", repositoryDirectory));

			return repositoryDirectory;
		}

		// Lazy<T> caches a failure, so every test that needs the goldens fails with the same message.
		private static readonly Lazy<string> _goldensDirectory = new Lazy<string>(FindGoldensDirectory);
		/// <summary>
		/// Where the checked-in golden files live (tests/goldens). One tree per kind of golden beneath it, so that the
		/// passes comparing generated output against a reviewed file - derived forms today, device SQL later - keep their
		/// files side by side rather than each inside its own test project.
		/// </summary>
		/// <remarks>
		/// Unlike the layout and the test program, the directory is not required to exist: the pass that owns a tree
		/// creates it the first time it writes one, and a missing tree is a set of missing goldens, which that pass
		/// reports file by file.
		/// </remarks>
		public static string GoldensDirectory => _goldensDirectory.Value;

		private static string FindGoldensDirectory()
		{
			string goldensDirectory = Metadata(GoldensDirectoryMetadataKey);
			if (String.IsNullOrEmpty(goldensDirectory))
				throw new InvalidOperationException(String.Format("The test assembly does not record the goldens directory (AssemblyMetadata \"{0}\"). Build it through its project file: dotnet build Dataphor.slnx", GoldensDirectoryMetadataKey));

			// The recorded path is a build-machine absolute path and a pass that updates its goldens writes to it, so a
			// moved or copied test assembly must not be allowed to write into a tree that is not the repository's.
			// RepositoryDirectory checks itself against Dataphor.slnx.
			if (!goldensDirectory.StartsWith(RepositoryDirectory, StringComparison.OrdinalIgnoreCase))
				throw new InvalidOperationException(String.Format("The recorded goldens directory \"{0}\" is not inside the repository \"{1}\". Rebuild the test project: dotnet build Dataphor.slnx", goldensDirectory, RepositoryDirectory));

			return goldensDirectory;
		}

		/// <summary>Where <c>dotnet build installer/msi/Dataphor.Installer.wixproj</c> writes the MSI, for this configuration.</summary>
		/// <remarks>
		/// Like <see cref="GoldensDirectory"/> the folder is not required to exist, and unlike the goldens it usually does
		/// not: neither the installer nor the install image is produced by an ordinary build, so the one fixture that reads
		/// them (<c>InstallerPackageTest</c>) reports Inconclusive rather than failing when they are absent.
		/// </remarks>
		public static string InstallerDirectory => RecordedDirectory(InstallerDirectoryMetadataKey);

		/// <summary>The install image the MSI is made of, for this configuration; see <see cref="InstallerDirectory"/>.</summary>
		public static string ImageDirectory => RecordedDirectory(ImageDirectoryMetadataKey);

		private static string RecordedDirectory(string key)
		{
			string result = Metadata(key);
			if (String.IsNullOrEmpty(result))
				throw new InvalidOperationException(String.Format("The test assembly does not record the directory \"{0}\". Build it through its project file: dotnet build Dataphor.slnx", key));
			return result;
		}

		#region The configured SQL Server

		/// <summary>What <see cref="MSSQLVariable"/> holds, or null where it is unset or empty.</summary>
		public static string MSSQLConnectionString
		{
			get
			{
				string result = Environment.GetEnvironmentVariable(MSSQLVariable);
				return String.IsNullOrEmpty(result) ? null : result;
			}
		}

		/// <summary>Whether this machine has been given a SQL Server to test against.</summary>
		/// <remarks>
		/// The variable being set is the only test, and every pass that needs a server asks this before it does anything that
		/// could connect. Nothing may connect in order to decide whether to connect: reaching for a server that is not there
		/// costs the driver's whole timeout - measured 2026-11-22 at 33.6 s and 21.0 s for two sample libraries - which is
		/// more than the live passes take when a server is there.
		/// </remarks>
		public static bool MSSQLConfigured => MSSQLConnectionString != null;

		/// <summary>
		/// What a case says when it is skipped for want of a server. <paramref name="whatWouldRun"/> completes the sentence
		/// "Set DATAPHOR_TEST_MSSQL ... to &lt;whatWouldRun&gt;."
		/// </summary>
		public static string MSSQLNotConfigured(string whatWouldRun)
		{
			return
				String.Format
				(
					"Set {0} to a SQL Server connection string - a server, not a database, for example \"Data Source=(localdb)\\MSSQLLocalDB;Integrated Security=SSPI\" - to {1}.",
					MSSQLVariable,
					whatWouldRun
				);
		}

		/// <summary>The configured server's connection string with <paramref name="databaseName"/> as its database.</summary>
		/// <remarks>
		/// Everything else is carried through as the variable holds it, as MSSQLStoreContractTests' own housekeeping
		/// connections are: what is set has to be reachable as it stands, so a server whose certificate this machine does not
		/// trust needs Encrypt=False said in the variable. Only the device goes through a connection-string builder that
		/// defaults that away for itself (MSSQLADODotNetConnectionStringBuilder).
		/// </remarks>
		public static string MSSQLConnectionStringFor(string databaseName)
		{
			SqlConnectionStringBuilder builder = new SqlConnectionStringBuilder(MSSQLConnectionString);
			builder.InitialCatalog = databaseName;
			return builder.ConnectionString;
		}

		/// <summary>
		/// The whole of the D4 that gives a server a SQL Server device named <paramref name="deviceName"/> against the
		/// configured server, holding its tables in <paramref name="databaseName"/> and reconciling in
		/// <paramref name="reconciliationMode"/> ("command" for a device that data-definition commands reach, "none" for one
		/// that is only read): the create-device statement, and after it the device user where the variable names a SQL login.
		/// Ends in a line break, so a caller can concatenate it into a script.
		/// </summary>
		/// <remarks>
		/// One operation rather than two, because the two statements are not separable: a device created from these attributes
		/// against a server that needs a SQL login carries no credentials of its own (see MSSQLDeviceUser), so a site that
		/// emitted the definition and forgot the device user would pass on integrated security and fail against a login - which
		/// is the shape of the defect that put the device user here in the first place. It is also the one place the device's
		/// registered class name is spelled: the alias is "MSSQLDevice.MSSQLDevice" - "MSSQLDevice" alone, as the
		/// commented-out definition in TestFramework.Coverage.Base's Device.d4 spells it, is not an alias of anything.
		/// </remarks>
		public static string MSSQLDeviceDefinition(string deviceName, string databaseName, string reconciliationMode)
		{
			return
				String.Format
				(
					"create device {0} reconciliation {{ mode = {{ {1} }}, master = device }} class \"MSSQLDevice.MSSQLDevice\" attributes {{ {2} }};\r\n{3}",
					deviceName,
					reconciliationMode,
					MSSQLDeviceAttributes(databaseName),
					MSSQLDeviceUser(deviceName, Engine.AdminUserID)
				);
		}

		/// <summary>
		/// The attribute list of a D4 SQL Server device definition against the configured server, for a device holding its
		/// tables in <paramref name="databaseName"/>: the server name, the database name and whatever the variable says about
		/// authentication and encryption, and nothing else.
		/// </summary>
		/// <remarks>
		/// <para>Deliberately minimal - no ConnectionClass and no ConnectionStringBuilderClass - because a definition naming
		/// only its server and database is what most deployments have, so that is the one worth proving connects.</para>
		/// <para>Encrypt and TrustServerCertificate have no device tag of their own and would be dropped on the way through
		/// the device's connection-string builder, which for a server that requires encryption would mean the device could
		/// not connect at all. They are carried as the device's ConnectionParameters, which SQLDevice.GetConnectionParameters
		/// applies after the builder has run and which is therefore what overrides the builder's Encrypt=False default.</para>
		/// </remarks>
		// A SQL login is not among them: it goes to a device user instead (MSSQLDeviceUser below), so that no password is
		// stored as the literal text of a device definition - which is where one in the variable used to land, and where the
		// catalog of a run kept with DATAPHOR_TEST_LOGGING=1 would leave it on disk.
		private static string MSSQLDeviceAttributes(string databaseName)
		{
			SqlConnectionStringBuilder server = new SqlConnectionStringBuilder(MSSQLConnectionString);
			List<string> attributes = new List<string>();
			attributes.Add(DeviceAttribute("ServerName", server.DataSource));
			attributes.Add(DeviceAttribute("DatabaseName", databaseName));
			if (server.IntegratedSecurity)
				attributes.Add(DeviceAttribute("UseIntegratedSecurity", "True"));

			string connectionParameters = MSSQLConnectionParameters();
			if (connectionParameters.Length > 0)
				attributes.Add(DeviceAttribute("ConnectionParameters", connectionParameters));

			return String.Join(", ", attributes);
		}

		/// <summary>
		/// The statement that gives the device named <paramref name="deviceName"/> the SQL login the variable names, to run
		/// after the device has been created; empty where the variable asks for integrated security, which needs no login.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A device user rather than credentials on the device itself: a device user's password is stored encrypted, where an
		/// attribute of a device definition is stored as the literal text of the definition. The Dataphor user is Admin
		/// for every device in this suite, and a case that reaches a device as another user as well asks for that one.
		/// </para>
		/// <para>
		/// It is a separate statement because a SQL login cannot be a device attribute at all: Schema.Device's own credential
		/// properties are UserID and Password, not the UserName and Password tag names the connection-string builders map -
		/// and MSSQLDeviceAttributes emitted those tag names until a run against a server that needed a login reported
		/// "Class MSSQLDevice does not contain a property named UserName". The device resolves a device user ahead of its own
		/// credentials (Device.GetDeviceSessionInfo), so a device user is the spelling that works whichever it is given.
		/// </para>
		/// </remarks>
		internal static string MSSQLDeviceUser(string deviceName, string userID)
		{
			SqlConnectionStringBuilder server = new SqlConnectionStringBuilder(MSSQLConnectionString);
			if (server.IntegratedSecurity)
				return String.Empty;

			return
				String.Format
				(
					"CreateDeviceUser('{0}', '{1}', '{2}', '{3}');",
					userID,
					deviceName,
					D4StringLiteral(server.UserID),
					D4StringLiteral(server.Password)
				);
		}

		/// <summary>The body of a D4 string literal; a single quote in the value is doubled, which is the only escape it has.</summary>
		internal static string D4StringLiteral(string value)
		{
			return (value ?? String.Empty).Replace("'", "''");
		}

		/// <summary>One D4 device attribute; a double quote in the value is doubled, which is the only escape a D4 string literal has.</summary>
		private static string DeviceAttribute(string name, string value)
		{
			return String.Format("\"{0}\" = \"{1}\"", name, (value ?? String.Empty).Replace("\"", "\"\""));
		}

		/// <summary>
		/// The device ConnectionParameters the variable calls for: its Encrypt and TrustServerCertificate settings, if it
		/// names them, in the name=value;name=value form SQLDevice.StringToTags reads. Empty when it names neither.
		/// </summary>
		/// <remarks>
		/// Read off the string the variable holds rather than off the parsed builder, so that the device gets what the
		/// developer wrote: the builder answers Encrypt=False for a variable that says nothing about encryption, which is the
		/// client's default rather than a request, and spelling it on the device would hide the device's own default from the
		/// one pass that can prove it.
		/// </remarks>
		private static string MSSQLConnectionParameters()
		{
			DbConnectionStringBuilder asWritten = new DbConnectionStringBuilder();
			asWritten.ConnectionString = MSSQLConnectionString;
			List<string> parameters = new List<string>();
			foreach (string keyword in new string[] { "Encrypt", "TrustServerCertificate" })
				if (asWritten.ContainsKey(keyword))
					parameters.Add(String.Format("{0}={1}", keyword, asWritten[keyword]));
			return String.Join(";", parameters);
		}

		/// <summary>
		/// Makes <paramref name="databaseName"/> exist on the configured server and empties it - every foreign key and every
		/// table dropped - so that the case about to run starts on a database with nothing of an earlier run's in it.
		/// </summary>
		/// <remarks>
		/// At the start of a case rather than at the end, which is the rule MSSQLStoreContractTests established for its own
		/// database: a run kept with DATAPHOR_TEST_LOGGING=1, or one that crashed, then leaves its database to be looked at
		/// and the next run is still not poisoned by it. Nothing drops these databases afterwards - unlike the store
		/// contract's, which its own teardown drops - because what a device left in one is the evidence of what the device
		/// did, which is the whole point of running against a real server. So a machine that has run the live passes keeps
		/// one empty database per pass on whatever server was configured.
		/// </remarks>
		// NOTE: the database name is a shared resource with a fixed name, as the store contract's is. Two runs against one
		// server at the same time - two developers, or a developer and a CI agent, with DATAPHOR_TEST_MSSQL pointed at one
		// shared instance - would empty each other's database mid-case. If that day comes, name the database after the run,
		// as the run directory above is named after the process, and accept that a crashed run then leaves one behind per run.
		// NOTE: the same fixed names collide across two LocalDB instances on one machine, and there they fail the create rather
		// than racing: every LocalDB instance defaults a new database's files into the user's profile folder, so once one
		// instance holds DataphorCoverageScripts the next instance cannot create it - "Cannot create file
		// 'C:\Users\...\DataphorCoverageScripts.mdf' because it already exists" (met twice while measuring
		// the supported-version matrix, 2026-11-26). Drop this suite's databases from the first instance before pointing the
		// variable at a second one; the alternative, giving the create an explicit file path, would move where a run leaves
		// its evidence, which is the one thing these fixed names are for.
		public static void EmptyMSSQLDatabase(string databaseName)
		{
			EmptyMSSQLDatabase(databaseName, null);
		}

		/// <summary>
		/// <see cref="EmptyMSSQLDatabase(string)"/> for a pass that needs the database to sort and compare text in a
		/// particular way: <paramref name="collation"/> is the SQL Server collation to create it with, or null for the
		/// server's default.
		/// </summary>
		/// <remarks>
		/// It applies to the create only, so a database an earlier run left behind keeps the collation it was made with - which
		/// is why a caller that depends on the collation has to ask what it got rather than assume
		/// (<see cref="MSSQLDatabaseComparesTextCaseSensitively"/>). Altering it in place instead would be the alternative,
		/// and it is not worth the exclusive access that needs: the names these passes use are their own, so the only database
		/// that can be found with the wrong collation is one a developer made by hand.
		/// </remarks>
		public static void EmptyMSSQLDatabase(string databaseName, string collation)
		{
			ExecuteOnMSSQL
			(
				MSSQLConnectionStringFor("master"),
				String.Format
				(
					"if db_id('{0}') is null create database [{0}]{1};",
					databaseName,
					collation == null ? String.Empty : " collate " + collation
				)
			);
			ExecuteOnMSSQL
			(
				MSSQLConnectionStringFor(databaseName),
				"declare @statements nvarchar(max) = N'';" +
					" select @statements = @statements + N'alter table [' + object_name(parent_object_id) + N'] drop constraint [' + name + N'];' from sys.foreign_keys;" +
					" select @statements = @statements + N'drop table [' + name + N'];' from sys.tables;" +
					" exec sp_executesql @statements;"
			);
		}

		/// <summary>Runs one statement on the configured server, for a pass's own housekeeping.</summary>
		// Through the connection class the device and the store share, so that these housekeeping statements reach the server
		// the way the passes they prepare for do. Public because MSSQLStoreContractTests prepares its own database with it:
		// one place reads the variable, and one place reaches the server to prepare for a pass.
		public static void ExecuteOnMSSQL(string connectionString, string statement)
		{
			using (MSSQLConnection connection = new MSSQLConnection(connectionString))
				connection.Execute(statement);
		}

		/// <summary>
		/// The first column of the first row <paramref name="expression"/> returns on the configured server, as a string, or null
		/// where it returns no row or that column is null.
		/// </summary>
		// Beside ExecuteOnMSSQL and for the same reason: one place reads the variable and one place reaches the server, through
		// the connection class the device and the store share. The client-side cursor explicitly, because these expressions have
		// no from clause and sp_cursoropen - which DetectCursorLocation would choose for a statement starting with select - needs
		// something to range over.
		// IsNull is asked rather than letting Convert.ToString answer, because the cursor hands a null column back as
		// DBNull.Value and Convert.ToString turns that into the empty string - which a caller testing the result for null to
		// mean "the server had no answer" would read as an answer. The functions these expressions call return null for an
		// object that is not there (databasepropertyex of an absent database), so that distinction is the whole point.
		public static string QueryMSSQL(string connectionString, string expression)
		{
			using (MSSQLConnection connection = new MSSQLConnection(connectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = SQLCursorLocation.Client;
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = expression;
				using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadCommitted))
					return cursor.Next() && !cursor.IsNull(0) ? Convert.ToString(cursor[0]) : null;
			}
		}

		/// <summary>
		/// Whether <paramref name="databaseName"/> on the configured server tells two spellings differing only in case apart.
		/// </summary>
		/// <remarks>
		/// Asked of the server rather than read off the collation name, because it is the property a pass depends on and the
		/// name is only a proxy for it: the collation a database was created with can have been altered, and a pass that
		/// needs case to matter and silently got a database where it does not would pass against the defect it is there to
		/// catch. The comparison is of two literals, so it is the database's own default collation that answers.
		/// </remarks>
		public static bool MSSQLDatabaseComparesTextCaseSensitively(string databaseName)
		{
			return QueryMSSQL(MSSQLConnectionStringFor(databaseName), "select case when 'a' = 'A' then 0 else 1 end") == "1";
		}

		#endregion

		#region The configured PostgreSQL server

		/// <summary>
		/// Set to a connection string naming a <em>PostgreSQL server</em> - not a database - to run the passes that need a
		/// live one; see AGENTS.md "Build and test". Every pass that reads it puts its own database on whatever is set.
		/// </summary>
		public const string PGSQLVariable = "DATAPHOR_TEST_PGSQL";

		/// <summary>What <see cref="PGSQLVariable"/> holds, or null where it is unset or empty.</summary>
		public static string PGSQLConnectionString
		{
			get
			{
				string result = Environment.GetEnvironmentVariable(PGSQLVariable);
				return String.IsNullOrEmpty(result) ? null : result;
			}
		}

		/// <summary>Whether this machine has been given a PostgreSQL server to test against.</summary>
		/// <remarks>
		/// The variable being set is the only test, for the reason given on <see cref="MSSQLConfigured"/>: nothing may connect
		/// in order to decide whether to connect.
		/// </remarks>
		public static bool PGSQLConfigured => PGSQLConnectionString != null;

		/// <summary>
		/// What a case says when it is skipped for want of a PostgreSQL server. <paramref name="whatWouldRun"/> completes the
		/// sentence "Set DATAPHOR_TEST_PGSQL ... to &lt;whatWouldRun&gt;."
		/// </summary>
		public static string PGSQLNotConfigured(string whatWouldRun)
		{
			return
				String.Format
				(
					"Set {0} to a PostgreSQL connection string - a server, not a database, for example \"Host=localhost;Port=5432;Username=postgres;Password=<a throwaway password>\" - to {1}.",
					PGSQLVariable,
					whatWouldRun
				);
		}

		/// <summary>
		/// The first of <paramref name="keywords"/> the variable names, or <paramref name="defaultValue"/> where it names none.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Read with the framework's own connection-string parser rather than with Npgsql's, so that the harness does not have
		/// to track the driver's keyword table. The cost is that every keyword spelling the driver accepts has to be listed by
		/// the callers below; DbConnectionStringBuilder matches a key case-insensitively but not across a difference in
		/// spacing, so "User ID" and "UserID" are two entries.
		/// </para>
		/// <para>
		/// Until store-pgsql-port this project did not reference the PostgreSQL driver at all, and that was deliberate: the
		/// driver arrives with the D4 library libraries/PGSQLConnection, which the server loads out of the runtime layout, so
		/// a live device run also showed that the layout puts the driver where that library can find it. It no longer does.
		/// The PostgreSQL catalog store's connection classes are that library's, so the store project references it and this
		/// project references the store (PGSQLStoreContractTests), which puts Npgsql.dll in this assembly's own folder - where
		/// the default load path finds it and the library resolver, an AssemblyResolve handler, never fires. What proves the
		/// layout instead: the .d4l file check in tools/layout/Layout.csproj, HostProgramTest's dependency-file case, and
		/// starting a server out of the layout on a PostgreSQL catalog store, which store-pgsql-port's handoff records.
		/// </para>
		/// </remarks>
		private static string PGSQLSetting(string defaultValue, params string[] keywords)
		{
			DbConnectionStringBuilder asWritten = new DbConnectionStringBuilder();
			asWritten.ConnectionString = PGSQLConnectionString;
			foreach (string keyword in keywords)
				if (asWritten.ContainsKey(keyword))
					return Convert.ToString(asWritten[keyword]);
			return defaultValue;
		}

		/// <summary>The configured server's connection string with <paramref name="databaseName"/> as its database.</summary>
		/// <remarks>
		/// Everything else is carried through as the variable holds it, for the reason
		/// <see cref="MSSQLConnectionStringFor"/> gives: what is set has to be reachable as it stands. Npgsql's canonical
		/// keyword is Database, and the generic builder matches a key case-insensitively, so a variable that spells it in
		/// another case is replaced rather than joined by a second entry; a variable naming a database at all is a misuse of
		/// this one, which names a server.
		/// </remarks>
		public static string PGSQLConnectionStringFor(string databaseName)
		{
			DbConnectionStringBuilder builder = new DbConnectionStringBuilder();
			builder.ConnectionString = PGSQLConnectionString;
			builder["Database"] = databaseName;
			return builder.ConnectionString;
		}

		/// <summary>Runs one statement on the configured PostgreSQL server, for a pass's own housekeeping.</summary>
		/// <remarks>
		/// The sibling of <see cref="ExecuteOnMSSQL"/>, and like it goes through the connection class the device and the store
		/// share. The store passes need it because their database has to be dropped and emptied from outside the store, and
		/// because dropping one needs a connection to another database; the device passes empty theirs over the device's own
		/// connection instead (see <see cref="PGSQLEmptyDatabaseStatement"/>) and stay as they are - a device's statements
		/// going out over the device is part of what those passes are for.
		/// </remarks>
		public static void ExecuteOnPGSQL(string connectionString, string statement)
		{
			using (PostgreSQLConnection connection = new PostgreSQLConnection(connectionString))
				connection.Execute(statement);
		}

		/// <summary>The stock database every PostgreSQL installation has, which the housekeeping below connects to.</summary>
		public const string PGSQLStockDatabaseName = "postgres";

		/// <summary>Drops <paramref name="databaseName"/> on the configured server if it is there, so that the pass about to run makes it itself.</summary>
		/// <remarks>
		/// From the stock database, because PostgreSQL cannot drop the database a connection is open on, and
		/// <c>with (force)</c> because it has no single-user mode: a pooled connection of an earlier run would otherwise hold
		/// the database open. <c>with (force)</c> needs PostgreSQL 13 or later, which is below the documented floor of 14
		/// (docs/users-guide/dataphor-service.md).
		/// </remarks>
		public static void DropPGSQLDatabase(string databaseName)
		{
			ExecuteOnPGSQL
			(
				PGSQLConnectionStringFor(PGSQLStockDatabaseName),
				String.Format("drop database if exists \"{0}\" with (force)", databaseName)
			);
		}

		/// <summary>The configured server's host, defaulted as the driver defaults it.</summary>
		public static string PGSQLHost => PGSQLSetting("localhost", "Host", "Server");

		/// <summary>The configured server's port, defaulted as the driver and the device both default it.</summary>
		public static string PGSQLPort => PGSQLSetting("5432", "Port");

		/// <summary>
		/// The login the configured server is reached as. PostgreSQL has no equivalent of the integrated security the SQL
		/// Server passes fall back on, so a device against it always carries a user.
		/// </summary>
		public static string PGSQLUserID => PGSQLSetting(String.Empty, "Username", "User ID", "UserID", "User Id", "User Name", "UserName");

		public static string PGSQLPassword => PGSQLSetting(String.Empty, "Password", "pwd", "psw");

		/// <summary>
		/// The whole of the D4 that gives a server a PostgreSQL device named <paramref name="deviceName"/> against the
		/// configured server, holding its tables in <paramref name="databaseName"/> and reconciling in
		/// <paramref name="reconciliationMode"/> ("command" for a device that data-definition commands reach, "none" for one
		/// that is only read): the create-device statement and the device user after it. Ends in a line break, so a caller can
		/// concatenate it into a script.
		/// </summary>
		/// <remarks>
		/// <para>
		/// One operation rather than two, for the reason <see cref="MSSQLDeviceDefinition"/> gives: a PostgreSQL device carries
		/// no credentials of its own that this driver would be given, so a definition emitted without its device user would
		/// connect as nobody. It is also the one place this device's registered class name is spelled -
		/// "PostgreSQLDevice.PostgreSQLDevice".
		/// </para>
		/// <para>
		/// ShouldDetermineVersion is turned on, where the device defaults it off. What the device does with the version it
		/// reads is almost nothing (MajorVersion decides no SQL this device emits today), but DetermineVersion parses the
		/// string <c>version()</c> returns and a live pass is the only thing that can show whether that still works against a
		/// server nobody has tried - a device that never asked would hide it. The other two connecting settings,
		/// ShouldEnsureDatabase and ShouldEnsureOperators, are left at their defaults, which are on: creating the database and
		/// the DAE_ support functions is what starting this device is expected to do, and the live passes rest on it.
		/// </para>
		/// </remarks>
		public static string PGSQLDeviceDefinition(string deviceName, string databaseName, string reconciliationMode)
		{
			return
				String.Format
				(
					"create device {0} reconciliation {{ mode = {{ {1} }}, master = device }} class \"PostgreSQLDevice.PostgreSQLDevice\" attributes {{ {2} }};\r\n{3}\r\n",
					deviceName,
					reconciliationMode,
					PGSQLDeviceAttributes(databaseName),
					PGSQLDeviceUser(deviceName, Engine.AdminUserID)
				);
		}

		/// <summary>
		/// The attribute list of a D4 PostgreSQL device definition against the configured server, for a device holding its
		/// tables in <paramref name="databaseName"/>: the host, the port, the database and the version switch above.
		/// </summary>
		// The login is not among them: it goes to a device user instead, so that no password is stored as the literal text of
		// a device definition - which is where one in the variable would otherwise land, and where a run kept with
		// DATAPHOR_TEST_LOGGING=1 would leave it on disk.
		private static string PGSQLDeviceAttributes(string databaseName)
		{
			List<string> attributes = new List<string>();
			attributes.Add(DeviceAttribute("Server", PGSQLHost));
			attributes.Add(DeviceAttribute("Port", PGSQLPort));
			attributes.Add(DeviceAttribute("Database", databaseName));
			attributes.Add(DeviceAttribute("ShouldDetermineVersion", "True"));
			return String.Join(", ", attributes);
		}

		/// <summary>The statement that gives the device named <paramref name="deviceName"/> the login the variable names, to run after the device has been created.</summary>
		/// <remarks>
		/// A device user rather than credentials on the device itself, for the reason <see cref="MSSQLDeviceDefinition"/>
		/// gives: a device user's password is stored encrypted, and Schema.Device has no property the "User Id" tag name this
		/// device's connection-string builder maps would bind to anyway.
		/// </remarks>
		internal static string PGSQLDeviceUser(string deviceName, string userID)
		{
			return
				String.Format
				(
					"CreateDeviceUser('{0}', '{1}', '{2}', '{3}');",
					userID,
					deviceName,
					D4StringLiteral(PGSQLUserID),
					D4StringLiteral(PGSQLPassword)
				);
		}

		/// <summary>
		/// The D4 that drops every table of every non-system schema of the database the started device named
		/// <paramref name="deviceName"/> is pointed at, so that the case about to run starts on a database with nothing of an
		/// earlier run's in it. Ends in a line break, so a caller can concatenate it into a script.
		/// </summary>
		/// <remarks>
		/// <para>
		/// At the start of a case rather than at the end, which is the rule the store contract established and
		/// <see cref="EmptyMSSQLDatabase"/> follows: a run kept with DATAPHOR_TEST_LOGGING=1, or one that crashed, then leaves
		/// its database to be looked at and the next run is still not poisoned by it. Nothing drops these databases afterwards,
		/// because what a device left in one is the evidence of what the device did.
		/// </para>
		/// <para>
		/// Through the device rather than through a connection of the harness's own, which is the opposite of what the SQL
		/// Server passes do and for the reason given on <see cref="PGSQLSetting"/>: this project does not reference the
		/// PostgreSQL driver, so the statement goes out over the device's own connection, through the library the server
		/// loaded. It therefore needs a started device, and a caller runs it after that start has created the database and the
		/// DAE_ support functions - which is also why it drops only tables and leaves those functions alone.
		/// </para>
		/// </remarks>
		// NOTE: the database name is a shared resource with a fixed name, as the SQL Server passes' are. Two runs against one
		// server at the same time - two developers, or a developer and a CI agent, with DATAPHOR_TEST_PGSQL pointed at one
		// shared server - would empty each other's database mid-case. If that day comes, name the database after the run.
		public static string PGSQLEmptyDatabaseStatement(string deviceName)
		{
			return String.Format("SQLDevice.SQLExecute('{0}', '{1}');\r\n", deviceName, D4StringLiteral(PGSQLDropAllTablesStatement));
		}

		/// <summary>
		/// The statement that drops every table of every non-system schema of the database it is executed against, so that
		/// the pass about to run starts on a database with nothing of an earlier run's in it.
		/// </summary>
		/// <remarks>
		/// relkind 'r' is an ordinary table, and cascade takes the foreign keys referencing it along, so no separate pass over
		/// the constraints is needed. A do block because PostgreSQL has no "drop every table" statement and both callers take
		/// one statement: the device passes wrap it in <see cref="PGSQLEmptyDatabaseStatement"/>, and PGSQLStoreContractTests
		/// sends it to the server with <see cref="ExecuteOnPGSQL"/>.
		/// </remarks>
		public const string PGSQLDropAllTablesStatement =
			"do $$ declare r record; begin" +
				" for r in select n.nspname as s, c.relname as t from pg_class c" +
				" join pg_namespace n on n.oid = c.relnamespace" +
				" where c.relkind = 'r' and n.nspname not in ('pg_catalog', 'information_schema')" +
				" loop execute 'drop table ' || quote_ident(r.s) || '.' || quote_ident(r.t) || ' cascade'; end loop;" +
				" end $$;";

		#endregion

		#region The configured ODBC data source

		/// <summary>
		/// Set to a whole ODBC connection string to run the passes that need a live ODBC data source; see AGENTS.md
		/// "Build and test".
		/// </summary>
		/// <remarks>
		/// Unlike <see cref="MSSQLVariable"/> and <see cref="PGSQLVariable"/>, which name a server and leave the harness to
		/// build each pass's connection string around it, this one holds the string that is opened as it stands. An ODBC
		/// connection string has to name a driver or a registered data source as well as a server - there is no one driver to
		/// default to - and the data source behind it need not be a SQL Server at all, so there is nothing for the harness to
		/// fill in and nothing it could parse that would hold for every driver.
		/// </remarks>
		public const string ODBCVariable = "DATAPHOR_TEST_ODBC";

		/// <summary>What <see cref="ODBCVariable"/> holds, or null where it is unset or empty.</summary>
		public static string ODBCConnectionString
		{
			get
			{
				string result = Environment.GetEnvironmentVariable(ODBCVariable);
				return String.IsNullOrEmpty(result) ? null : result;
			}
		}

		/// <summary>Whether this machine has been given an ODBC data source to test against.</summary>
		/// <remarks>
		/// The variable being set is the only test, for the reason given on <see cref="MSSQLConfigured"/>: nothing may connect
		/// in order to decide whether to connect.
		/// </remarks>
		public static bool ODBCConfigured => ODBCConnectionString != null;

		/// <summary>
		/// What a case says when it is skipped for want of an ODBC data source. <paramref name="whatWouldRun"/> completes the
		/// sentence "Set DATAPHOR_TEST_ODBC ... to &lt;whatWouldRun&gt;."
		/// </summary>
		public static string ODBCNotConfigured(string whatWouldRun)
		{
			return
				String.Format
				(
					"Set {0} to a whole ODBC connection string, naming a driver installed on this machine - for example "
						+ "\"Driver={{ODBC Driver 17 for SQL Server}};Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=Yes;\" "
						+ "after sqllocaldb start MSSQLLocalDB - to {1}.",
					ODBCVariable,
					whatWouldRun
				);
		}

		#endregion
	}
}
