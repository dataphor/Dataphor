/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	using D4 = Alphora.Dataphor.DAE.Language.D4;

	/// <summary>
	/// The PostgreSQL device executing against a real PostgreSQL server, through the device-coverage corpus of
	/// TestFramework.Coverage.Devices. Ignored unless DATAPHOR_TEST_PGSQL names a server.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The sibling of <see cref="LiveDeviceTest"/>, which does the same for the SQL Server device, and the first pass in this
	/// repository that sends a statement to a PostgreSQL server: nothing had since about 2017, and
	/// <see cref="PGSQLDeviceTranslationGoldenTests"/> - the only other pass that sees this device - contacts no server at
	/// all. So this fixture is where the device's type mapping, its parameter handling, its connection-string keywords and
	/// its error codes are actually exercised.
	/// </para>
	/// <para>
	/// The oracle is the D4 script, not this file (decision D2). TestPGSQLDevice.d4 runs the corpus - one row of
	/// Coverage.Devices.DeviceCase per case - against a device and raises an error naming every case that failed; this
	/// fixture creates the device the script needs, runs the script and reports what came back. There is deliberately no
	/// assertion here about what PostgreSQL ought to do with a value: a new expectation written in C# would be a second,
	/// unreviewed oracle beside the one the corpus already is.
	/// </para>
	/// <para>
	/// Two devices, for the reason <see cref="LiveDeviceTest"/> gives: registering TestFramework.Coverage.Devices runs its
	/// Register.d4, which sets TestingDevice as the library's default device and alters it, so that device has to exist
	/// first and the corpus's own tables are created on it; TestPGSQLDevice.d4 then drives TestDevice. Both are created in
	/// TestFramework.Coverage.Base, which is registered before the corpus library and is one of its requisites.
	/// </para>
	/// <para>
	/// Both devices are pointed at one database, as the SQL Server pass's are, and the database is emptied at the start of
	/// the run rather than at the end - see <see cref="TestEnvironment.PGSQLEmptyDatabaseStatement"/> for why, and for why
	/// the emptying goes out over the device's own connection instead of over one of the harness's.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server, and two engines in one process share the engine's static state (see the note
	// on TestServerInstance).
	[TestFixture]
	public class LivePGSQLDeviceTest
	{
		/// <summary>The library holding the device-coverage corpus and the script that runs it.</summary>
		private const string CorpusLibraryName = "TestFramework.Coverage.Devices";

		/// <summary>The library the two devices are created in; see the fixture's remarks.</summary>
		private const string DeviceLibraryName = "TestFramework.Coverage.Base";

		/// <summary>The device the corpus library's own registration needs, as its descriptor's default device name.</summary>
		private const string LibraryDeviceName = "TestingDevice";

		/// <summary>The device TestPGSQLDevice.d4 drives.</summary>
		private const string DeviceUnderTestName = "TestDevice";

		/// <summary>The script that runs the corpus, in the corpus library's Documents folder.</summary>
		private const string ScriptName = "TestPGSQLDevice";

		/// <summary>
		/// The database this pass puts both devices' tables in, on the server DATAPHOR_TEST_PGSQL names. Lower case because
		/// PostgreSQL folds an unquoted identifier to lower case, and a database named in mixed case has to be quoted
		/// everywhere afterwards.
		/// </summary>
		private const string DatabaseName = "dataphordevicecoverage";

		/// <summary>
		/// The library folders the server carries. Frontend first in the registration below, because System.Internet's
		/// registration script - which nothing here needs, but which the library set could grow to include - calls a Frontend
		/// operator without declaring the dependency (bug-system-internet-registration-needs-frontend). MSSQLDevice is here
		/// although no SQL Server is involved: the corpus library's descriptor requires it, and registering a library
		/// registers its requisites, so its folder has to be present or the corpus library cannot be registered at all.
		/// </summary>
		private static readonly string[] Libraries =
		[
			"Frontend",
			"SimpleDevice",
			"Connection",
			"SQLDevice",
			"MSSQLDevice",
			"PGSQLConnection",
			"PGSQLDevice",
			"TestFramework",
			DeviceLibraryName,
			CorpusLibraryName
		];

		private TestServerInstance _instance;

		/// <summary>What the server says it is, for the matrix row this run produces; null where the query failed.</summary>
		private string _serverVersion;

		[OneTimeSetUp]
		public void BuildTheServer()
		{
			if (!TestEnvironment.PGSQLConfigured)
				return;

			_instance = new TestServerInstance("LivePGSQLDevice", Libraries);
			try
			{
				_instance.Server.Start();
				_instance.ExecuteScript(Registration());
				_serverVersion = ServerVersion();
				TestContext.Progress.WriteLine("PostgreSQL: {0}", _serverVersion ?? "(the version query failed)");
			}
			catch
			{
				_instance.Dispose();
				_instance = null;
				throw;
			}
		}

		[OneTimeTearDown]
		public void StopTheServer()
		{
			if (_instance != null)
			{
				_instance.Dispose();
				_instance = null;
			}
		}

		/// <summary>
		/// Everything the server needs before the script can run: the libraries the corpus rests on, the two devices, the
		/// database emptied, the corpus library itself - registering it creates the corpus tables on TestingDevice - and then
		/// the device under test started.
		/// </summary>
		/// <remarks>
		/// <para>
		/// PGSQLDevice is registered by name although the devices are created from its class: the class alias
		/// PostgreSQLDevice.PostgreSQLDevice does not exist until the library that declares it has been registered.
		/// </para>
		/// <para>
		/// TestingDevice is started here, in a statement of its own, before the database is emptied: the emptying goes out
		/// over that device's connection, so the device has to be started first - and starting it is also what creates the
		/// database and the DAE_ support functions, which the emptying must therefore not remove (it drops tables only).
		/// The device under test is started in a statement of its own for the reason LiveDeviceTest records: a D4 query over
		/// a catalog table the store answers sees committed data only, so the operator maps a device start writes have to be
		/// committed before the script reads for them.
		/// </para>
		/// </remarks>
		private static string Registration()
		{
			return
				String.Format
				(
					"EnsureLibraryRegistered('Frontend');\r\n" +
						"EnsureLibraryRegistered('TestFramework');\r\n" +
						"EnsureLibraryRegistered('PGSQLDevice');\r\n" +
						"EnsureLibraryRegistered('{0}');\r\n" +
						"SetLibrary('{0}');\r\n" +
						"{1}" +
						"{2}" +
						"Diagnostics.EnsureDeviceStarted('{3}');\r\n" +
						"{4}" +
						"EnsureLibraryRegistered('{5}');\r\n" +
						"Diagnostics.EnsureDeviceStarted('{6}');\r\n",
					DeviceLibraryName,
					DeviceDefinition(LibraryDeviceName),
					DeviceDefinition(DeviceUnderTestName),
					LibraryDeviceName,
					TestEnvironment.PGSQLEmptyDatabaseStatement(LibraryDeviceName),
					CorpusLibraryName,
					DeviceUnderTestName
				);
		}

		/// <summary>
		/// One PostgreSQL device against the configured server, in the reconciliation mode the corpus needs: the device is
		/// the master and data-definition commands reach it, which is what lets the corpus create and drop its tables there.
		/// </summary>
		private static string DeviceDefinition(string deviceName)
		{
			return TestEnvironment.PGSQLDeviceDefinition(deviceName, DatabaseName, "command");
		}

		/// <summary>
		/// What the server reports for <c>version()</c>, read through the device, or null where that query failed. Recorded
		/// for the supported-version matrix in docs/users-guide/dataphor-service.md: this fixture is what that matrix is
		/// measured with, one PostgreSQL version at a time.
		/// </summary>
		private string ServerVersion()
		{
			IServerSession session = _instance.Server.Connect(new SessionInfo("Admin", String.Empty, DeviceLibraryName));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor =
						process.OpenCursor
						(
							// The key is a D4 key definition, not a column list: SQLQueryNode hands it to Parser.ParseKeyDefinition.
							String.Format("SQLDevice.SQLQuery('{0}', 'select version() as \"Version\"', 'key {{ Version }}')", LibraryDeviceName),
							null
						);
					try
					{
						if (!cursor.Next())
							return null;
						using (IRow row = cursor.Select())
							return Convert.ToString(row["Version"]);
					}
					finally
					{
						process.CloseCursor(cursor);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_instance.Server.Disconnect(session);
			}
		}

		/// <summary>
		/// The device read the version of the server it is pointed at. DetermineVersion takes the second space-separated word
		/// of what <c>version()</c> returns and the characters before its first dot as the major version, so a server whose
		/// version string it cannot parse fails the device's start outright - and no other pass can see that, because without
		/// a server nothing calls it. The version string itself goes to the test output, so that the TRX of any run records
		/// which server the run proved.
		/// </summary>
		/// <remarks>
		/// MajorVersion is read off the started device by reflection because the device assembly is loaded from the runtime
		/// layout at run time - that is what a library is - so this project cannot reference it. The same reason
		/// MSSQLVersionMatrixTest reads it that way.
		/// </remarks>
		[Test]
		public void TheDeviceReadsTheServerVersion()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("measure what the PostgreSQL device makes of a PostgreSQL version"));

			TestContext.Out.WriteLine("PostgreSQL: {0}", _serverVersion);
			Assert.That(_serverVersion, Does.StartWith("PostgreSQL "), "the server did not report a version string of the shape the device parses.");

			string reported = _serverVersion.Split(' ')[1];
			int reportedMajor = Int32.Parse(reported.Substring(0, reported.IndexOf('.')));
			Assert.That(DeviceProperty(LibraryDeviceName, "MajorVersion"), Is.EqualTo(reportedMajor), "the device did not determine the server's major version.");
		}

		/// <summary>
		/// The families of device-case failure this corpus still has against a PostgreSQL server, each with the ticket that
		/// owns it and a pattern the roll-up must contain. The same bargain a known-failure entry of the coverage manifest
		/// strikes, and the one <see cref="LiveDeviceTest"/> strikes in C#: the corpus must fail, and fail in these ways, or
		/// the run fails - so a family that is fixed, or a new one that appears, is reported rather than absorbed.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured 2026-11-26 against PostgreSQL 18.7 in a container, three runs of the same build. The four patterns below
		/// were present in every run; two further families are real and are not pinned here because they are intermittently
		/// hidden, for the reason in the next paragraph: "System.UserID compared sensitively" (two cases - PostgreSQL compares
		/// a character varying column by the database collation, which is case-sensitive, where the corpus expects D4's
		/// case-insensitive UserID; it is the mirror of the case-insensitive arm of bug-mssql-device-text-columns-lose-characters,
		/// and recorded there), and the Time cases after the first.
		/// </para>
		/// <para>
		/// Which members of the ordering family fail changed between identical runs, and that part is fixed: the engine's
		/// in-memory device broke a tie between two rows with a random value, so the memory side of each ordering case was a
		/// coin toss (bug-a-memory-table-order-index-uses-a-random-key, landed). What is left of the family is the cases where
		/// the two really do order differently - System.UserID here, System.Guid against SQL Server - which belongs to
		/// bug-mssql-device-text-columns-lose-characters, so the family's owner below is that ticket. Only the message is
		/// pinned, never a case id: this fixture has not been re-measured against a PostgreSQL server since the tie-break was
		/// fixed, so whether the family is now the UserID cases alone is not yet known. Against SQL Server it is - the same
		/// corpus, re-measured there on 2026-12-08, leaves the System.Guid pair and nothing else in this family (see
		/// LiveDeviceTest).
		/// </para>
		/// <para>
		/// The corpus also cannot run to its end today, and that is itself one of the recorded families: a PostgreSQL
		/// transaction is unusable after any statement error, the corpus runs inside one transaction, and the connection class
		/// does not report the failure - so the first server-side error (the Time one) makes every later case fail with 25P02
		/// or with a leftover table from the case that could not clean up. About sixty cases are hidden behind it.
		/// bug-pgsql-connection-discards-the-error-code owns that.
		/// </para>
		/// <para>
		/// One family has been removed outright rather than repointed: the current-time one, which was two cases -
		/// "System.DateTime current time values were not retrieved properly" and its System.Date sibling. Its cause was that
		/// both SQL devices translated the three current-time operators to the database server's clock, and the fix was to
		/// stop translating them (bug-device-current-time-comes-from-the-database-clock, landed), so nothing replaces the
		/// message: it is gone, not changed. It was measured gone against SQL Server, where the same corpus's case 133
		/// disappeared, and the generated SQL was measured for both devices through PGSQLDeviceTranslationGoldenTests, which
		/// needs no server; a run here with DATAPHOR_TEST_PGSQL set is what confirms it for PostgreSQL. Were it somehow still
		/// failing, the roll-up warning below would still carry it - which is why removing an entry is the safe direction and
		/// keeping one that no longer matches is not.
		/// </para>
		/// </remarks>
		private static readonly (string Ticket, Regex Pattern)[] KnownFailureFamilies =
		[
			(
				"bug-mssql-device-text-columns-lose-characters",
				new Regex(@"Next\(\) returned an unexpected row", RegexOptions.CultureInvariant)
			),
			// NOTE: this family is expected to be gone, and to have been replaced. bug-binary-comparison-needs-the-mssql-device
			// has landed - the engine now orders Binary, so the keyless table device case 70 creates infers its Binary column as its
			// key and no longer takes the duplicate below. What it does instead was measured without a server, through the recording
			// device of DeviceTranslationGoldenTests: SQLDevice.CheckSupported refuses the table at compile time, because no SQL
			// device maps a comparison for System.Binary and a device will not store a table whose key holds a column it cannot
			// compare. So expect the fixture to fail on this entry with a "does not support comparison for the type" message in the
			// roll-up instead; bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device owns that, and this entry moves to it
			// once someone with a PostgreSQL server has seen the new message.
			(
				"bug-binary-comparison-needs-the-mssql-device",
				new Regex(@"Violation of insert transition for constraint ""Key"" defined on table ""[^""]*ListBinaryTestTable""", RegexOptions.CultureInvariant)
			),
			(
				"bug-pgsql-device-time-is-timestamp",
				new Regex(@"operator does not exist: time without time zone <> timestamp without time zone", RegexOptions.CultureInvariant)
			),
			(
				"bug-pgsql-connection-discards-the-error-code",
				new Regex(@"25P02: current transaction is aborted", RegexOptions.CultureInvariant)
			)
		];

		/// <summary>
		/// The device-coverage corpus against a real PostgreSQL server, checked against the failure families recorded above.
		/// The script's own error is reported whole: it is the list of every device case that failed, and that list is the
		/// result of the run.
		/// </summary>
		[Test]
		public void TheDeviceCoverageCorpusRunsAgainstTheServer()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured(String.Format("run the device-coverage corpus ({0}) against a PostgreSQL server", ScriptName)));

			string error = RunTheScript();
			if (error == null)
				Assert.Fail(String.Format("{0} now runs to the end against PostgreSQL ({1}). Every recorded failure family has gone: record what it does now here, which is what this fixture is for.", ScriptName, _serverVersion));

			foreach ((string ticket, Regex pattern) in KnownFailureFamilies)
				if (!pattern.IsMatch(error))
					Assert.Fail(String.Format("known-failure ({0}): expected the roll-up to match \"{1}\", and it did not. Against PostgreSQL ({2}) {3} failed with:\r\n{4}", ticket, pattern, _serverVersion, ScriptName, error));

			Assert.Warn(String.Format("known failures against PostgreSQL ({0}): {1} failed with:\r\n{2}", _serverVersion, ScriptName, error));
		}

		/// <summary>The value the byte-array case below writes and reads back, as D4 spells one - the base64 the MSSQLBinary selector takes.</summary>
		private const string ByteArrayValue = "07f9b0d7ea0843708a9e24245b19e12e";

		/// <summary>The table the byte-array case creates, qualified: Evaluate runs on a session with no default library.</summary>
		private const string ByteArrayTableName = DeviceLibraryName + ".ByteArrayColumnTest";

		/// <summary>
		/// A column of the shared SQL-device scalar type <c>SQLDevice.MSSQLBinary</c> can be created on the device, written to
		/// and read back. Both halves were broken, and each in a place nothing else in the tree touches: the device declared
		/// the column <c>bytea(30)</c>, which PostgreSQL rejects outright because <c>bytea</c> takes no type modifier, and
		/// <c>PostgreSQLCommand</c> had no branch for the <c>SQLByteArrayType</c> parameter such a column binds, so an insert
		/// raised <em>unknown SQL data type</em> from the connection class before reaching the server.
		/// </summary>
		/// <remarks>
		/// A case in C# rather than one in the corpus because the corpus cannot reach it: its MSSQLBinary cases are named for
		/// the SQL Server device's own scalar type, so they are not applicable to this device, and the translation goldens pin
		/// a corpus shared by both devices that has no column of this type. The read-back compares the bytes in the engine
		/// rather than in D4 - through TestServerInstance.Evaluate, which the SQL Server sibling uses too - so that what is
		/// asserted is the device's own round trip and not the pushed-down comparison of this type, which is a separate open
		/// question (bug-binary-comparison-needs-the-mssql-device). The table is dropped
		/// again, because this fixture's database is emptied only at the start of a run.
		/// </remarks>
		[Test]
		public void TheDeviceRoundTripsAByteArrayColumn()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("write and read an SQLDevice.MSSQLBinary column on a PostgreSQL device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table ByteArrayColumnTest in {1} {{ ID : Integer, Payload : SQLDevice.MSSQLBinary, key {{ ID }} }};\r\n" +
						"insert table {{ row {{ 1 ID, SQLDevice.MSSQLBinary(\"{2}\") Payload }} }} into ByteArrayColumnTest;\r\n",
					DeviceLibraryName,
					DeviceUnderTestName,
					ByteArrayValue
				)
			);
			try
			{
				Assert.That
				(
					_instance.Evaluate(String.Format("{0}[1 by {{ ID }}].Payload", ByteArrayTableName)),
					Is.EqualTo(Convert.FromBase64String(ByteArrayValue)),
					"the value read back from the SQLDevice.MSSQLBinary column is not the one that was written."
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table ByteArrayColumnTest;\r\n", DeviceLibraryName));
			}
		}

		/// <summary>Creates the table the current-time case below uses, on the device under test.</summary>
		private const string CurrentTimeTableCreation =
			@"SetLibrary('" + DeviceLibraryName + @"');
create table CurrentTimeColumnTest in " + DeviceUnderTestName + @" { ID : Integer, Stamp : DateTime, key { ID } };
";

		/// <summary>Takes it away again: this fixture empties its database at the start of a run, not at the end.</summary>
		private const string CurrentTimeTableDrop =
			@"SetLibrary('" + DeviceLibraryName + @"');
drop table CurrentTimeColumnTest;
";

		/// <summary>
		/// The one statement - so one transaction - that stores the current time through the device and then looks the row
		/// back up by it; the sibling of <see cref="LiveDeviceTest"/>'s, and the same D4 word for word, because what the two
		/// devices have to agree about is which clock a current-time operator means.
		/// </summary>
		private const string CurrentTimeComparison =
			@"SetLibrary('" + DeviceLibraryName + @"');
begin
	var LNow : DateTime := DateTime();
	insert table { row { 1 ID, DateTime() Stamp } } into CurrentTimeColumnTest;
	if CurrentTimeColumnTest[1 by { ID }].Stamp <> DateTime() then
		raise Error
		(
			'the row stored with DateTime() was not found by a restriction on DateTime(): stored '
				+ IfNil(CurrentTimeColumnTest[1 by { ID }].Stamp.Ticks.ToString(), '<nil>') + ' ticks, the engine''s DateTime() '
				+ IfNil(LNow.Ticks.ToString(), '<nil>') + ' ticks.'
		);
end;
";

		/// <summary>
		/// A value stored through the device as <c>DateTime()</c> is still found by a restriction on <c>DateTime()</c>. This
		/// device used to translate the three current-time operators to the PostgreSQL server's clock - <c>now()</c> - so a
		/// pushed-down comparison asked a different clock, read at a different moment, at a different resolution and in the
		/// database server's own time zone, and the row Dataphor had just stored did not come back. Of the two corpus cases
		/// that showed it here, <c>System.DateTime</c> failed wherever the millisecond differed and <c>System.Date</c>
		/// wherever the two machines' time zones put them on different days.
		/// </summary>
		/// <remarks>
		/// <para>
		/// One D4 statement, so one transaction, and that is what makes the assertion sound rather than lucky:
		/// <c>DateTime()</c> is the outermost transaction's start time truncated to the whole second
		/// (docs/reference/system-library/operators/System.DateTime.md), so two calls are required to agree only within one
		/// transaction. Across two statements they agree until a run straddles a second boundary, which is how the corpus's
		/// own case for this is written.
		/// </para>
		/// <para>
		/// A <c>DateTime</c> column and not a <c>Time</c> one deliberately: the device declares a D4 <c>Time</c> column
		/// <c>time</c> while the operators it registers over it are written for <c>timestamp</c>, so a comparison over such
		/// a column fails on the server for a reason of its own (bug-pgsql-device-time-is-timestamp). The
		/// <c>DateTime</c> column is <c>timestamp</c> on both sides.
		/// </para>
		/// <para>
		/// NOTE: this case has not been run against a PostgreSQL server. The fix it covers was measured against SQL Server
		/// and, for the generated SQL, against both devices through <see cref="PGSQLDeviceTranslationGoldenTests"/>, which
		/// needs no server; the machine that wrote it had no PostgreSQL to point at. The first run with
		/// DATAPHOR_TEST_PGSQL set is what proves it here.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceFindsARowStoredWithTheCurrentTime()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("look a row stored with DateTime() back up by DateTime() through a PostgreSQL device"));

			_instance.ExecuteScript(CurrentTimeTableCreation);
			try
			{
				_instance.ExecuteScript(CurrentTimeComparison);
			}
			catch (Exception exception)
			{
				Assert.Fail(FrontendFixture.FlattenMessages(exception));
			}
			finally
			{
				_instance.ExecuteScript(CurrentTimeTableDrop);
			}
		}

		/// <summary>
		/// The table the unbounded-column case below adopts, in lower case because PostgreSQL folds an unquoted identifier
		/// to lower case and the device's reconciliation query matches the folded name.
		/// </summary>
		private const string UnboundedTableName = "unboundedcolumntest";

		/// <summary>
		/// The table that case adopts, created on the server rather than through the device - <c>character varying</c> with
		/// no length at all, which is idiomatic in PostgreSQL and which the device itself never writes.
		/// </summary>
		private static readonly string CreateTheUnboundedTable =
			String.Format
			(
				"SetLibrary('{0}');\r\nSQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null primary key, note character varying)');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				UnboundedTableName
			);

		/// <summary>
		/// A column PostgreSQL declared with no length bound reconciles as a D4 column that accepts a value. The device's
		/// reconciliation query used to report such a column's length as 0 - information_schema reports null for it and the
		/// query collapsed every null length to zero - and SQLDevice.GetDeviceTables reads that number as the column's
		/// capacity in characters and compiles a constraint from it, so the reconciled column admitted the empty string and
		/// rejected every other value, in the engine, before anything reached the server. The query now reports -1, which is
		/// what GetDeviceTables already reads as "the server declared no bound" and answers by compiling no constraint at all.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The insert is the point of the case: the tag assertions are there so that a failure says which half went wrong,
		/// but a D4 column that will not take a one-character value is the defect as a deployment meets it.
		/// </para>
		/// <para>
		/// One table reconciled by name, not the whole device, because this fixture shares one database with the
		/// device-coverage corpus: reconciling the device whole would pull the corpus's own tables into the catalog under
		/// the names the corpus uses for them. The table variable and its columns are then found by their Storage.Name tags
		/// rather than by a name spelled here, because the D4 name a reconciliation produces goes through the device's
		/// schema qualification and identifier folding - which is itself an open question
		/// (bug-pgsql-device-identifier-case) and is not what this case is about.
		/// </para>
		/// <para>
		/// NOTE: this case has not been run against a PostgreSQL server. The arm of the fix it covers was read out of the
		/// code rather than measured - the machine that wrote it had no PostgreSQL to point at, and the SQL Server arm of
		/// the same ticket was measured instead. The first run with DATAPHOR_TEST_PGSQL set is what proves it.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceReconcilesAColumnWithNoDeclaredLength()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL column declared with no length bound"));

			_instance.ExecuteScript(CreateTheUnboundedTable);
			try
			{
				List<string> errors = ReconcileOneTable(UnboundedTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(UnboundedTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", UnboundedTableName));

				Schema.TableVarColumn id = ColumnByStorageName(tableVar, "id");
				Schema.TableVarColumn note = ColumnByStorageName(tableVar, "note");
				Assert.That
				(
					D4.MetaData.GetTag(note.MetaData, "Storage.Length", null),
					Is.EqualTo("-1"),
					"a column the server declared with no length bound did not reconcile with the length that says so."
				);

				string insert =
					String.Format
					(
						"SetLibrary('{0}');\r\ninsert table {{ row {{ 1 {1}, 'a' {2} }} }} into {3};\r\n",
						DeviceLibraryName,
						id.Name,
						note.Name,
						tableVar.Name
					);
				try
				{
					_instance.ExecuteScript(insert);
				}
				catch (Exception exception)
				{
					// The engine's own refusal is what this case is about, so its message is the result rather than a stack.
					Assert.Fail(FrontendFixture.FlattenMessages(exception));
				}
			}
			finally
			{
				DropTheUnboundedTable();
			}
		}

		/// <summary>
		/// Reconciles the one table of the given native name, and returns the errors Reconcile reported - one per object it
		/// could not reconcile. The two-argument form of the operator, which narrows the device's catalog query to that one
		/// table; see the case above for why the whole device is not reconciled.
		/// </summary>
		/// <remarks>
		/// No transaction of this pass's own, which is how a deployment reconciles and what MSSQLVersionMatrixTest does: the
		/// whole reconciliation runs while the cursor is opened, so it is the open call's own implicit transaction that
		/// carries the table variable into the catalog. Reconcile returns its failures rather than raising them, so a pass
		/// that only executed it would report a silent partial reconciliation as a success.
		/// </remarks>
		private List<string> ReconcileOneTable(string nativeTableName)
		{
			List<string> errors = new List<string>();
			IServerSession session = _instance.Server.Connect(new SessionInfo("Admin", String.Empty, DeviceLibraryName));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor =
						process.OpenCursor
						(
							String.Format("Reconcile('{0}.{1}', '{2}')", DeviceLibraryName, DeviceUnderTestName, nativeTableName),
							null
						);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								errors.Add(Convert.ToString(row["Error"]));
					}
					finally
					{
						process.CloseCursor(cursor);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_instance.Server.Disconnect(session);
			}
			return errors;
		}

		/// <summary>
		/// Takes the case's table away again - this fixture empties its database at the start of a run, not at the end. The
		/// D4 table variable where the reconciliation made one, which takes the server's table with it because this device's
		/// reconciliation mode includes command; the server's table directly where it did not, so that a reconciliation that
		/// failed does not leave the table behind for the next run to adopt.
		/// </summary>
		private void DropTheUnboundedTable()
		{
			Schema.BaseTableVar tableVar = FindReconciledTableVar(UnboundedTableName);
			_instance.ExecuteScript
			(
				tableVar == null
					? String.Format
						(
							"SetLibrary('{0}');\r\nSQLDevice.SQLExecute('{1}', 'drop table if exists {2}');\r\n",
							DeviceLibraryName,
							DeviceUnderTestName,
							UnboundedTableName
						)
					: String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, tableVar.Name)
			);
		}

		/// <summary>The table variable in the catalog whose Storage.Name tag is the given native table name, or null.</summary>
		private Schema.BaseTableVar FindReconciledTableVar(string nativeTableName)
		{
			foreach (Schema.Object objectValue in _instance.Server.Catalog)
				if (objectValue is Schema.BaseTableVar && D4.MetaData.GetTag(objectValue.MetaData, "Storage.Name", null) == nativeTableName)
					return (Schema.BaseTableVar)objectValue;
			return null;
		}

		/// <summary>The reconciled column whose Storage.Name tag is the given native column name.</summary>
		private static Schema.TableVarColumn ColumnByStorageName(Schema.BaseTableVar tableVar, string storageName)
		{
			foreach (Schema.TableVarColumn column in tableVar.Columns)
				if (D4.MetaData.GetTag(column.MetaData, "Storage.Name", column.Name) == storageName)
					return column;
			Assert.Fail(String.Format("{0} did not reconcile, so there is no column to read; {1} has {2}.", storageName, tableVar.Name, ColumnNames(tableVar)));
			return null;
		}

		/// <summary>Every column of a table variable, for the failure message above.</summary>
		private static string ColumnNames(Schema.BaseTableVar tableVar)
		{
			List<string> names = new List<string>();
			foreach (Schema.TableVarColumn column in tableVar.Columns)
				names.Add(column.Name);
			return names.Count == 0 ? "none" : String.Join(", ", names);
		}

		/// <summary>Runs the script and returns null, or its whole error text with the newlines the roll-up puts in it.</summary>
		private string RunTheScript()
		{
			// The session's default library is the corpus library: the script's objects are created in the current library,
			// and the corpus resolves its own tables and operators there.
			IServerSession session = _instance.Server.Connect(new SessionInfo("Admin", String.Empty, CorpusLibraryName));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript(String.Format("ExecuteScript('{0}', '{1}');", CorpusLibraryName, ScriptName));
					return null;
				}
				catch (Exception exception)
				{
					// Not CoverageScripts.ErrorText, which flattens the message onto one line: the roll-up this script raises
					// is one line per failed device case, and that shape is the reason to read it.
					return FrontendFixture.FlattenMessages(exception);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_instance.Server.Disconnect(session);
			}
		}

		/// <summary>One property of a started device, by reflection; see TheDeviceReadsTheServerVersion.</summary>
		private object DeviceProperty(string deviceName, string name)
		{
			string qualifiedName = DeviceLibraryName + "." + deviceName;
			int index = _instance.Server.Catalog.IndexOfName(qualifiedName);
			Assert.That(index, Is.GreaterThanOrEqualTo(0), String.Format("{0} is not in the catalog.", qualifiedName));
			object device = _instance.Server.Catalog[index];
			PropertyInfo property = device.GetType().GetProperty(name);
			Assert.That(property, Is.Not.Null, String.Format("{0} has no property {1}; it has been renamed, and this fixture has to follow it.", device.GetType().Name, name));
			return property.GetValue(device);
		}
	}
}
