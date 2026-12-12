/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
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
	/// The oracle is the corpus, not this file (decision D2): one row of Coverage.Devices.DeviceCase per case, each carrying
	/// the D4 to run and the answer it must give. This fixture creates the device the corpus needs and then drives it through
	/// <see cref="DeviceCoverageCorpus"/>, one case per statement, and reports the roll-up that comes back. There is
	/// deliberately no assertion here about what the device ought to do: a new expectation written in C# would be a second,
	/// unreviewed oracle beside the one the corpus already is.
	/// </para>
	/// <para>
	/// The library's own TestMSSQLDevice.d4 is no longer what runs, and that is why this fixture reaches the corpus at all:
	/// its third statement cannot succeed on any version (see the known failures below), so until now this pass stopped
	/// before the corpus began. Driving TestDevice directly skips that statement - and puts each case in a statement of its
	/// own, which is what keeps every case's result when one of them fails on the server. The script stays in the library for
	/// Dataphoria and for a run by hand, with a comment at its top saying so; <see cref="DeviceCoverageCorpus"/> records the
	/// whole of why.
	/// </para>
	/// <para>
	/// Two devices, because the library needs one before it can be registered at all and the device under test needs one of
	/// its own: registering TestFramework.Coverage.Devices runs its Register.d4, which sets TestingDevice as the library's
	/// default device and alters it to add three storage-length mappings, so that device has to exist first and the library's
	/// tables - DeviceCase and the rest, 1,184 rows of corpus - are created on it. The corpus is then driven against
	/// TestDevice.
	/// Both used to be created by the library's own scripts against a hard-coded server and the database DataphorTests, which
	/// is why neither could run on another machine. Both now live in TestFramework.Coverage.Base: it is registered before
	/// Coverage.Devices and is one of its requisites, so an object the library creates may reference a device there, where an
	/// object in a library that does not require the device's library may not.
	/// </para>
	/// <para>
	/// Why this is a fixture of its own rather than a coverage-manifest entry: the corpus lives in
	/// TestFramework.Coverage.Devices, not in TestFramework.Coverage.Scripts, so the coverage runner never sees it - and it
	/// should not move, because every script that runner finds becomes a case on a server that must need no database.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server, and two engines in one process share the engine's static state (see the note
	// on TestServerInstance).
	[TestFixture]
	public class LiveDeviceTest
	{
		/// <summary>The library holding the device-coverage corpus, named where the driver that runs it names it.</summary>
		private const string CorpusLibraryName = DeviceCoverageCorpus.LibraryName;

		/// <summary>The library the two devices are created in; see the fixture's remarks.</summary>
		private const string DeviceLibraryName = "TestFramework.Coverage.Base";

		/// <summary>The device the corpus library's own registration needs, as its descriptor's default device name.</summary>
		private const string LibraryDeviceName = "TestingDevice";

		/// <summary>The device the corpus is driven against.</summary>
		private const string DeviceUnderTestName = "TestDevice";

		/// <summary>The database this pass puts both devices' tables in, on the server DATAPHOR_TEST_MSSQL names.</summary>
		private const string DatabaseName = "DataphorDeviceCoverage";

		/// <summary>
		/// The families of device-case failure this corpus has against a real SQL Server, each with the ticket that owns it
		/// and a pattern the roll-up must contain. The same bargain a known-failure entry of the coverage manifest strikes,
		/// in C# because the corpus is not in that manifest: the corpus must fail, and fail in these ways, or the run fails -
		/// so a family that is fixed, or a new one that appears in place of a recorded one, is reported rather than absorbed.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <b>This is the first time the corpus has run against a SQL Server at all.</b> Until
		/// debt-the-device-corpus-loses-the-results-before-its-first-failure this fixture ran TestMSSQLDevice.d4, whose
		/// third statement cannot succeed on any version - it raises an error naming every catalog object called
		/// TestFramework.Coverage.Devices.TestDevice-something, and the library's own Logic.d4 creates an operator
		/// TestDevice(Name, Integer) whose catalog name is exactly that. So the run stopped there, the corpus untouched, and
		/// that one statement was this fixture's whole known failure. Driving TestDevice directly never runs it;
		/// test-pre-3-1-scripts-policy still owns whether the script itself may be repaired, and its third arm is where
		/// that question lives.
		/// </para>
		/// <para>
		/// Measured 2026-12-10 against SQL Server 2016 LocalDB (MSSQLLocalDB), on a database this fixture empties at the
		/// start of the run: <b>962 cases apply - 210 of kind Type and 752 of kind Operator - 709 pass and 253 fail (5
		/// Type, 248 Operator)</b>, in 2 minutes. The 752 operator cases are new coverage: the applicability query matched
		/// no operator case on either SQL device until that ticket corrected it.
		/// </para>
		/// <para>
		/// <b>172 of the 253 failures are one cascade, and it has to be resolved before the rest can be read.</b> Twenty
		/// of the corpus's own test tables are left behind on the server: the first case to use such a table fails with
		/// SQL Server's own "There is already an object named 'X' in the database" - the server has the table and the D4
		/// catalog does not - and every later case that creates the same table then fails with the engine's "An object
		/// named ... is already defined". A further 29 cases record only "Unable to open cursor.", which may be more of
		/// the same. None of those 201 cases reports a verdict on anything. It shows up now and not before because each
		/// case is its own statement and so commits: under one statement for the whole corpus the final rollback took
		/// every leftover with it. bug-mssql-device-operator-coverage-failures owns the cascade and the triage of
		/// everything below it, and the PostgreSQL device shows no cascade at all (every server error there is a
		/// transaction failure, so the create is rolled back with the case), which is a lead on where to look.
		/// </para>
		/// <para>
		/// Of the remaining 52, about half mirror families the PostgreSQL device has - a value outside a D4 type's range
		/// that the server accepts, an amount rendered as the wrong text, bit shifts, outer joins, Guid - and the rest are
		/// this device's own: EndsWith and StartsWith, PadLeft and PadRight, Length, a datediff overflow, and two cases that
		/// record "Object reference not set to an instance of an object". Three of them read a date or a time of day as
		/// text, and what disagrees with the engine there is now the corpus's own recorded expectation rather than the
		/// device: bug-mssql-device-time-renders-as-wrong-text corrected the device's rendering maps, and the family below
		/// says what each of the three expectations claims. The sibling grouping for PostgreSQL was triaged by
		/// bug-pgsql-device-operator-coverage-failures, whose conclusions now sit in the two blocked tickets
		/// device-corpus-expectations-the-engine-contradicts and device-pushdown-comparison-and-order-semantics;
		/// <see cref="LivePGSQLDeviceTest"/> carries the families that run asserts.
		/// </para>
		/// <para>
		/// The failure count and the full attribution of every failure to a family are deliberately not asserted: the set
		/// is collation- and version-dependent, and a count pinned to one server would fail on the next. The roll-up
		/// carries the counts and every failure line and is reported whole as a warning, so what a run found reaches the
		/// TRX whether or not a pattern here names it.
		/// </para>
		/// <para>
		/// What this fixture proved before it reached the corpus, and still proves: the three libraries register, both SQL
		/// Server devices are created from a device definition that names only a server and a database and connect to the
		/// configured server, and the corpus library's tables and its 1,184 rows are created on one of them through the
		/// device.
		/// </para>
		/// </remarks>
		private static readonly (string Ticket, Regex Pattern)[] KnownFailureFamilies =
		[
			(
				// 20 cases: the server has the corpus's test table and the catalog does not, so the case's own create fails
				// in SQL Server. The first failure for each of the twenty tables left behind.
				"bug-mssql-device-operator-coverage-failures",
				new Regex(@"There is already an object named '[^']*TestTable' in the database", RegexOptions.CultureInvariant)
			),
			(
				// 152 cases: every later case that creates one of those twenty tables, refused by the engine's own catalog.
				"bug-mssql-device-operator-coverage-failures",
				new Regex(@"An object named ""[^""]*TestTable"" is already defined", RegexOptions.CultureInvariant)
			),
			(
				// 29 cases whose whole recorded error is this, with no cause under it.
				"bug-mssql-device-operator-coverage-failures",
				new Regex(@"Unable to open cursor\.", RegexOptions.CultureInvariant)
			),
			(
				// 10 cases: a value outside a D4 type's range that SQL Server accepts where the engine refuses it. Matched
				// without regard to case because the corpus writes both "out of range" and "Negative Overflow".
				"bug-mssql-device-operator-coverage-failures",
				new Regex(@"failed to throw on ", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
			),
			(
				// 3 cases: System.DateTime (twice) and System.Time read as text. The device is no longer what is wrong here.
				// bug-mssql-device-time-renders-as-wrong-text corrected the five rendering maps that disagreed with the
				// engine, and the System.Date case this family used to match a fourth time now passes; what these three
				// record is the corpus's own expectation disagreeing with the engine, which is the coverage ticket's to
				// settle and not a defect in the translation. The Time check expects a twenty-four-hour "11:01:00" for
				// Time(11,1,1), which does not match its own input; the DateTime check's two sequences expect two different
				// forms for the one operator ("2/4/2004 11:01:01" and "2004-2-4 11:01:01"), so no device can pass both.
				// There is no reference runtime to re-derive a corpus expectation from, so none of the three was edited.
				"bug-mssql-device-operator-coverage-failures",
				new Regex(@"\.ReadAsString\([A-Za-z]+\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 5 cases where the column's collation answers a comparison the device pushed down, and D4's own answer
				// differs: System.String/108 and /109, and the iEqual, iGreater and iGreater(Name,Name) cases.
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"compared insensitively|Did not compare case sensitively", RegexOptions.CultureInvariant)
			),
			(
				// 2 cases, the ordering half of the same blocked ticket: SQL Server orders a uniqueidentifier differently.
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"Next\(\) returned an unexpected row", RegexOptions.CultureInvariant)
			),
			(
				// Case 70, the keyless table of Binary, measured in the PostgreSQL sibling's roll-up first and now here
				// too: a keyless declaration infers its key over the columns the device can compare, this device compares
				// no Binary column, so the key has no columns and the table holds one row - and the corpus's second,
				// distinct value is what that key refuses.
				"feat-let-a-sql-device-key-a-binary-column",
				new Regex(@"Violation of insert transition for constraint ""Key"" defined on table ""[^""]*ListBinaryTestTable""", RegexOptions.CultureInvariant)
			),
			(
				// 2 cases whose own text names System.GroupName(String), an operator the engine does not have - the same
				// "live intent, broken text" category as the script this fixture no longer runs.
				"test-pre-3-1-scripts-policy",
				new Regex(@"Unable to resolve operator reference ""GroupName""", RegexOptions.CultureInvariant)
			)
		];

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
		/// The device-coverage corpus against a real SQL Server, checked against the failure families recorded above. The
		/// roll-up is reported whole: it is the counts of what ran and one line per device case that failed, and that is the
		/// result of the run.
		/// </summary>
		/// <remarks>
		/// Three assertions come before the families - that every applicable case recorded something, and that both kinds of
		/// case apply - and <see cref="DeviceCoverageCorpus.AssertTheRecordedFailureFamilies"/> carries them, and why, for
		/// every fixture that drives the corpus.
		/// </remarks>
		[Test]
		public void TheDeviceCoverageCorpusRunsAgainstTheServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("run the device-coverage corpus against a SQL Server"));

			DeviceCoverageCorpus.AssertTheRecordedFailureFamilies
			(
				DeviceCoverageCorpus.Run(_instance, DeviceUnderTestName),
				"SQL Server",
				KnownFailureFamilies
			);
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

		/// <summary>The table the rendering case below writes, on the device under test.</summary>
		private const string RenderingTableName = "RenderingColumnTest";

		/// <summary>
		/// The three rows the rendering case writes, each value as the D4 selector that makes it. The first row carries the
		/// midnight hour in both its Time and its DateTime, which is the arm of
		/// bug-mssql-device-time-renders-as-wrong-text that nothing automated reached: the device's twelve-hour arms asked
		/// only whether the hour was past noon, so an hour of 0 fell through to the else and rendered as 0. The second row
		/// is noon, the other boundary of the same arm, and the third an afternoon with a two-digit month and day.
		/// </summary>
		private static readonly (int Id, string Calendar, string Clock, string Stamp)[] RenderingRows =
		[
			(1, "Date(2004, 2, 4)", "Time(0, 0, 45)", "DateTime(2026, 3, 4, 0, 0, 45)"),
			(2, "Date(1978, 9, 15)", "Time(12, 0, 45)", "DateTime(1978, 9, 15, 12, 0, 45)"),
			(3, "Date(2004, 12, 25)", "Time(14, 30, 45)", "DateTime(2004, 2, 4, 23, 59, 59)")
		];

		/// <summary>The two operators that render a value as text, as D4 names them; each of the three types has one map for each.</summary>
		private static readonly string[] RenderingOperators = [ "ReadAsString", "ToString" ];

		/// <summary>Creates the rendering table, one column of each type that renders as text, and writes the three rows.</summary>
		private static string RenderingTableCreation()
		{
			var rows = new string[RenderingRows.Length];
			for (int index = 0; index < RenderingRows.Length; index++)
			{
				var row = RenderingRows[index];
				rows[index] =
					String.Format
					(
						"row {{ {0} ID, {1} Calendar, {2} Clock, {3} Stamp }}",
						row.Id,
						row.Calendar,
						row.Clock,
						row.Stamp
					);
			}
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, Calendar : Date, Clock : Time, Stamp : DateTime, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					DeviceLibraryName,
					RenderingTableName,
					DeviceUnderTestName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Every map that renders a date or a time of day as text returns, from the server, the text the engine returns for
		/// the same value. Six maps over three column types: the AsString representation's read accessor and the String
		/// conversion, for each of Date, Time and DateTime.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This asserts nothing of its own about what the text should be, so it is not a second oracle beside the corpus:
		/// each expectation is read from the engine at run time, by applying the same operator to the same value written as
		/// a literal. A literal holds no device table, so that side is the engine's own accessor - which is where the
		/// specification for this lives (Date, Time and DateTime render with .NET's "d", "T" and "G" format strings, in
		/// NativeAccessorNodes and DateTimeNodes) - while the extend over the device table is translated and answered by the
		/// server.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make that sound, and the pair is the guard rather than either half: the
		/// Query.Extend.Time case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device does push all six
		/// of these maps into the server for these three column types, and this case pins that what it pushes says what the
		/// engine says. Without the golden, a device that quietly left a rendering to the engine would pass here against
		/// itself.
		/// </para>
		/// <para>
		/// Why in C# when the corpus has cases over these operators: the corpus's three ReadAsString expectations over Date,
		/// Time and DateTime disagree with the engine and with each other (the family above says how), and a recorded
		/// expectation may not be edited to settle that - bug-mssql-device-operator-coverage-failures owns it. Asking the
		/// engine for the expectation needs no ruling. Like every rendering check in this suite it reads the engine in the
		/// culture the process runs in, and the device's SQL spells the en-US ordering and the English AM and PM, so the two
		/// agree only while that is the culture; the maps carry a note saying so.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryRenderingMapReturnsTheTextTheEngineReturns()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("read a Date, a Time and a DateTime back as text through a SQL Server device"));

			_instance.ExecuteScript(RenderingTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in RenderingRows)
					foreach (var column in new[] { ("Calendar", row.Calendar), ("Clock", row.Clock), ("Stamp", row.Stamp) })
						foreach (var rendering in RenderingOperators)
						{
							var fromDevice =
								_instance.Evaluate
								(
									String.Format
									(
										"({0}.{1} add {{ {2}({3}) Rendered }})[{4} by {{ ID }}].Rendered",
										DeviceLibraryName,
										RenderingTableName,
										rendering,
										column.Item1,
										row.Id
									)
								);
							var fromEngine = _instance.Evaluate(String.Format("{0}({1})", rendering, column.Item2));
							if (!Equals(fromDevice, fromEngine))
								disagreements.Add
								(
									String.Format
									(
										"{0}({1}): the device returned \"{2}\" where the engine returns \"{3}\".",
										rendering,
										column.Item2,
										fromDevice,
										fromEngine
									)
								);
						}
				Assert.That
				(
					disagreements,
					Is.Empty,
					"a rendering map returned text the engine does not return for the same value"
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, RenderingTableName));
			}
		}

	}
}
