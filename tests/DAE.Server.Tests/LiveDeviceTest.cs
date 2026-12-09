/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The second half of layer L3 (docs/modernization-plan.md, WS3): the SQL Server device executing against a real server,
	/// through the device-coverage corpus of TestFramework.Coverage.Devices. Ignored unless DATAPHOR_TEST_MSSQL names a server.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The oracle is the D4 script, not this file (decision D2). TestMSSQLDevice.d4 runs the corpus - one row of
	/// Coverage.Devices.DeviceCase per case, 1180 of them - against a device and raises an error naming every case that
	/// failed; all this fixture does is create the device the script needs, run the script and report what came back. There is
	/// deliberately no assertion here about what the device ought to do: a new expectation written in C# would be a second,
	/// unreviewed oracle beside the one the scripts already are.
	/// </para>
	/// <para>
	/// Two devices, because the library needs one before it can be registered at all and the script under test needs one of
	/// its own: registering TestFramework.Coverage.Devices runs its Register.d4, which sets TestingDevice as the library's
	/// default device and alters it to add three storage-length mappings, so that device has to exist first and the library's
	/// tables - DeviceCase and the rest, 1180 rows of corpus - are created on it. TestMSSQLDevice.d4 then drives TestDevice.
	/// Both used to be created by the library's own scripts against a hard-coded server and the database DataphorTests, which
	/// is why neither could run on another machine. Both now live in TestFramework.Coverage.Base: it is registered before
	/// Coverage.Devices and is one of its requisites, so an object the library creates may reference a device there, where an
	/// object in a library that does not require the device's library may not.
	/// </para>
	/// <para>
	/// Why this is a fixture of its own rather than a coverage-manifest entry: TestMSSQLDevice.d4 is in
	/// TestFramework.Coverage.Devices, not in TestFramework.Coverage.Scripts, so the coverage runner never sees it - and it
	/// should not move, because every script that runner finds becomes a case on a server that must need no database.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server, and two engines in one process share the engine's static state (see the note
	// on TestServerInstance).
	[TestFixture]
	public class LiveDeviceTest
	{
		/// <summary>The library holding the device-coverage corpus and the script that runs it.</summary>
		private const string CorpusLibraryName = "TestFramework.Coverage.Devices";

		/// <summary>The library the two devices are created in; see the fixture's remarks.</summary>
		private const string DeviceLibraryName = "TestFramework.Coverage.Base";

		/// <summary>The device the corpus library's own registration needs, as its descriptor's default device name.</summary>
		private const string LibraryDeviceName = "TestingDevice";

		/// <summary>The device TestMSSQLDevice.d4 drives.</summary>
		private const string DeviceUnderTestName = "TestDevice";

		/// <summary>The script that runs the corpus, in the corpus library's Documents folder.</summary>
		private const string ScriptName = "TestMSSQLDevice";

		/// <summary>The database this pass puts both devices' tables in, on the server DATAPHOR_TEST_MSSQL names.</summary>
		private const string DatabaseName = "DataphorDeviceCoverage";

		/// <summary>The ticket that owns the script's failure, and an ordinal substring the failure must contain.</summary>
		/// <remarks>
		/// <para>
		/// The same bargain a known-failure entry of the coverage manifest strikes, in C# because this script is not in that
		/// manifest: the script must fail, and fail with this text, or the run fails.
		/// </para>
		/// <para>
		/// What it fails on is the third statement of the script, which cannot succeed on any version: it raises an error
		/// naming every catalog object called TestFramework.Coverage.Devices.TestDevice-something, and the library's own
		/// Logic.d4 creates an operator TestDevice(Name, Integer) whose catalog name is exactly that. Its two neighbours are
		/// a commented-out check and a raise Error('WTF'), so it reads as a developer's scaffolding rather than an assertion;
		/// but whether a statement of a coverage script may be repaired is the owner's call, and test-pre-3-1-scripts-policy
		/// owns that question (it has a third arm for this script, with the evidence and the proposed change).
		/// </para>
		/// <para>
		/// A pattern rather than a substring, and it requires the object id: what the broken statement prints is a row of
		/// Objects.Name, which is the operator's name with its object id appended, and only the catalog spells an operator
		/// that way - an error raised anywhere inside the corpus names the operator by its signature or names a table. So a
		/// regression in the corpus cannot be mistaken for this known failure, where "contains TestDevice" could be.
		/// </para>
		/// <para>
		/// What this fixture therefore proves today, and it is not nothing: the three libraries register, both SQL Server
		/// devices are created from a device definition that names only a server and a database and connect to the configured
		/// server, the corpus library's tables and its 1180 rows are created on one of them through the device, and the script
		/// runs as far as its own broken statement. What it does not yet prove is the corpus itself. Disabling that one
		/// statement by hand runs the whole corpus in about 10 s. On 2026-11-25 against SQL Server 2016 LocalDB it failed 8 to
		/// 12 cases, and *which* of them failed changed between identical runs; that instability was an engine defect and is
		/// fixed (bug-a-memory-table-order-index-uses-a-random-key - the in-memory device broke a tie between two rows with a
		/// random value, so each ordering case whose data contains a tie was an independent coin toss). Re-measured on
		/// 2026-12-08 against the same server, three runs from a clean database: the same six cases every time, and the
		/// tie-bearing ordering cases all pass. One of the six has since gone. Re-measured the same day after
		/// bug-device-current-time-comes-from-the-database-clock landed - which stopped both SQL devices translating the three
		/// current-time operators to the database server's clock - System.DateTime/100 passes and five cases are left, by the
		/// corpus's own type and sequence: System.Guid/300 and /301, where D4 and SQL Server really do order a uniqueidentifier
		/// differently, and System.String/108 and /109, where the column's collation compares case-insensitively and D4's
		/// String does not - both on bug-mssql-device-text-columns-lose-characters; and System.Binary/200, the keyless table,
		/// which is now an arm of feat-let-a-sql-device-key-a-binary-column. That case was briefly refused when the table
		/// was created, with *the device does not support comparison for the type "System.Binary" of key column "Binary1"*;
		/// bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device took that away by inferring a keyless
		/// declaration's key over the columns the device can compare, so the table is created again with a key of no
		/// columns - which holds one row, and refuses the corpus's second distinct value with *Violation of insert
		/// transition for constraint "Key"*. That last message is the engine's own constraint and not a device's, and it
		/// was measured in the PostgreSQL sibling's roll-up (<see cref="LivePGSQLDeviceTest"/>, PostgreSQL 16.2,
		/// 2026-12-09) rather than here, because this fixture stops at the known failure above before the corpus runs.
		/// </para>
		/// </remarks>
		private const string KnownFailureTicket = "test-pre-3-1-scripts-policy";
		private static readonly Regex KnownFailureError =
			new Regex(@"TestFramework\.Coverage\.Devices\.TestDevice[0-9]+", RegexOptions.CultureInvariant);

		/// <summary>The library folders the server carries.</summary>
		private static readonly string[] Libraries =
		[
			"Frontend",
			"SimpleDevice",
			"Connection",
			"SQLDevice",
			"MSSQLDevice",
			"TestFramework",
			DeviceLibraryName,
			CorpusLibraryName
		];

		private TestServerInstance _instance;

		[OneTimeSetUp]
		public void BuildTheServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				return;

			// At the start of the run rather than at the end of it, so that a kept or crashed run leaves its database to be
			// looked at and this one still starts on an empty database.
			TestEnvironment.EmptyMSSQLDatabase(DatabaseName);

			_instance = new TestServerInstance("LiveDevice", Libraries);
			try
			{
				_instance.Server.Start();
				_instance.ExecuteScript(Registration());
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
		/// corpus library itself - registering it starts TestingDevice and creates its tables there - and then the device
		/// under test started.
		/// </summary>
		/// <remarks>
		/// <para>
		/// MSSQLDevice is registered by name although the corpus library requires it, because the two devices are created
		/// before that library is registered and the class alias MSSQLDevice.MSSQLDevice does not exist until the library that
		/// declares it has been registered.
		/// </para>
		/// </remarks>
		// The device under test is started here, in a statement of its own, rather than being left to the script's own
		// EnsureDeviceStarted. Measured 2026-11-25: started inside the script - which this fixture runs nested in one
		// statement, so one transaction - its operator maps are written but the script's next statement,
		// "if not exists (DeviceOperators where Device_Name = ObjectName('TestDevice')) then raise Error('WTF')", still
		// fires. That is the catalog read rule rather than a defect: a D4 query over a catalog table the store answers
		// (CatalogDeviceTable) opens a connection of its own and sees committed data only, never the calling transaction's
		// uncommitted store writes - docs/architecture/catalog-and-store.md, "Store transactions". Started here, in its own
		// statement and so its own transaction, the maps are committed before the script reads for them.
		private static string Registration()
		{
			return
				String.Format
				(
					"EnsureLibraryRegistered('Frontend');\r\n" +
						"EnsureLibraryRegistered('TestFramework');\r\n" +
						"EnsureLibraryRegistered('MSSQLDevice');\r\n" +
						"EnsureLibraryRegistered('{0}');\r\n" +
						"SetLibrary('{0}');\r\n" +
						"{1}\r\n" +
						"{2}\r\n" +
						"EnsureLibraryRegistered('{3}');\r\n" +
						"Diagnostics.EnsureDeviceStarted('{4}');\r\n",
					DeviceLibraryName,
					DeviceDefinition(LibraryDeviceName),
					DeviceDefinition(DeviceUnderTestName),
					CorpusLibraryName,
					DeviceUnderTestName
				);
		}

		/// <summary>
		/// One SQL Server device against the configured server, in the reconciliation mode the library's own scripts defined
		/// both of these in: the device is the master and data-definition commands reach it, which is what lets the corpus
		/// create and drop its tables there.
		/// </summary>
		private static string DeviceDefinition(string deviceName)
		{
			return TestEnvironment.MSSQLDeviceDefinition(deviceName, DatabaseName, "command");
		}

		/// <summary>
		/// The device-coverage corpus against a real SQL Server, checked against the failure recorded above. The script's own
		/// error is reported whole: it is the list of every device case that failed, and that list is the result of the run.
		/// </summary>
		[Test]
		public void TheDeviceCoverageCorpusRunsAgainstTheServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured(String.Format("run the device-coverage corpus ({0}) against a SQL Server", ScriptName)));

			string error = RunTheScript();
			if (error == null)
				Assert.Fail(String.Format("{0} now runs to the end. Its known failure ({1}) has gone: record what it does now here, which is what this fixture is for.", ScriptName, KnownFailureTicket));
			if (!KnownFailureError.IsMatch(error))
				Assert.Fail(String.Format("known-failure ({0}): expected the error to match \"{1}\", but {2} failed with: {3}", KnownFailureTicket, KnownFailureError, ScriptName, error));
			Assert.Warn(String.Format("known-failure ({0}): {1} failed with: {2}", KnownFailureTicket, ScriptName, error));
		}

		/// <summary>The value the byte-array case below writes and reads back, as D4 spells one - the base64 the MSSQLBinary selector takes.</summary>
		/// <remarks>
		/// Thirty bytes - 1 to 30 - because thirty is the default of the Storage.Length tag the device reads, so the column is
		/// <c>binary(30)</c> and a value of exactly that length round-trips byte for byte. A shorter value comes back zero-padded
		/// to the declared length, which SQL Server does to every fixed-length binary column, and the assertion would then be
		/// about that padding rather than about the device. Measured 2026-12-09 on SQL Server 2016 LocalDB with a four-byte
		/// write: it reads back as thirty bytes, and a restriction finds the row by the padded value and not by the value that
		/// was written - so the padding is consistent, the stored value being what both the database and the engine see, and
		/// there is nothing here for a second case to pin that SQL Server does not already guarantee.
		/// </remarks>
		private const string ByteArrayValue = "AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0e";

		/// <summary>The table the byte-array case creates, qualified: Evaluate runs on a session with no default library.</summary>
		private const string ByteArrayTableName = DeviceLibraryName + ".ByteArrayColumnTest";

		/// <summary>
		/// A column of the shared SQL-device scalar type <c>SQLDevice.MSSQLBinary</c> can be created on the device, written to
		/// and read back. Writing to one never worked: MSSQLMSSQLBinary cast the value straight to <c>byte[]</c>, and a D4 value
		/// of a type declared <c>like System.Binary</c> reaches a device stream-backed - as a StreamID - whatever its length, so
		/// every insert failed with an internal cast error before reaching the server.
		/// </summary>
		/// <remarks>
		/// A case in C# rather than one in the corpus because the corpus cannot reach it: the translation goldens pin a corpus
		/// shared by both SQL devices and so built from system scalar types only, and the device-coverage corpus's own
		/// MSSQLBinary cases do not insert a value selected in D4. The read-back compares the bytes in the engine rather than in
		/// D4, so that what is asserted is the device's own round trip and not the comparison of this type: the device maps that
		/// (SQLDevice.iEqual over SQLDevice.MSSQLBinary, in this device library's SystemCatalog.d4) and so evaluates it in the
		/// database, over the value the column holds rather than over the value that was written - and on a fixed-length column
		/// those differ for a short value, as ByteArrayValue's remarks record. The table is dropped again, because this
		/// fixture's database is emptied only at the start of a run. The sibling of
		/// <see cref="LivePGSQLDeviceTest.TheDeviceRoundTripsAByteArrayColumn"/>.
		/// </remarks>
		[Test]
		public void TheDeviceRoundTripsAByteArrayColumn()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("write and read an SQLDevice.MSSQLBinary column on a SQL Server device"));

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
		/// back up by it. The comparison is the shape an application writes and the device pushes down, so what answers it
		/// is whatever clock the device's operator map names; the error carries both tick counts, because the two being
		/// equal while the comparison says no is the whole of the defect this case covers.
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
		/// A value stored through the device as <c>DateTime()</c> is still found by a restriction on <c>DateTime()</c>. Both
		/// SQL devices used to map the three current-time operators to the database server's clock - here <c>GetDate()</c> -
		/// so a pushed-down comparison asked a different clock, read at a different moment and at a different resolution,
		/// and the row Dataphor had just stored did not come back. Measured on this machine before the fix: the stored value
		/// and the engine's <c>DateTime()</c> were the same tick count and the comparison was still false, because
		/// <c>GetDate()</c> carries the milliseconds that the engine's whole-second value does not.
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
		/// A case in C# although the corpus has one of its own (System.DateTime, sequence 100), because the corpus cannot
		/// reach it: the script stops at its third statement until test-pre-3-1-scripts-policy rules on that statement. With
		/// that statement disabled by hand the corpus case passes, which is the measurement recorded on the known failure
		/// above. What this case adds over the corpus's is the single transaction and the two tick counts in the error.
		/// The sibling of <see cref="LivePGSQLDeviceTest.TheDeviceFindsARowStoredWithTheCurrentTime"/>.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceFindsARowStoredWithTheCurrentTime()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("look a row stored with DateTime() back up by DateTime() through a SQL Server device"));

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

		/// <summary>Runs the script and returns null, or its whole error text with the newlines the roll-up puts in it.</summary>
		private string RunTheScript()
		{
			// The session's default library is the corpus library, as it was for the fixture this replaces: the script's
			// objects are created in the current library, and the corpus resolves its own tables and operators there.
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
	}
}
