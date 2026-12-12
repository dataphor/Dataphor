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
		/// Measured 2026-12-12 against SQL Server 2016 LocalDB (MSSQLLocalDB), on a database this fixture empties at the
		/// start of the run: <b>962 cases apply - 210 of kind Type and 752 of kind Operator - 899 pass and 63 fail (5 Type,
		/// 58 Operator)</b>, in 2 minutes. The 752 operator cases are new coverage: the applicability query matched no
		/// operator case on either SQL device until that ticket corrected it. The six that moved from failing to passing
		/// earlier the same day are bug-mssql-device-counts-bytes-where-d4-counts-characters': 614
		/// (Length), 718 to 721 (PadLeft and PadRight) and 198 (EndsWith).
		/// </para>
		/// <para>
		/// Four more cases moved later the same day, with bug-mssql-device-renders-values-as-text-the-engine-does-not, and
		/// they are why the total went up rather than down. 227 - Guid.ReadValue, which used to fail with <em>Unable to
		/// cast object of type 'System.Guid' to type 'System.String'</em> - passes. And 717 (NameFromGuid), 988
		/// (ToString(Boolean)) and 996 (ToString(Money)) started failing, each on its own recorded expectation rather than
		/// on the device: each of those three expectations is the text this device gave <em>before</em> that ticket, and
		/// each contradicts what the engine answers for the same call. They have families of their own below, owned by
		/// device-corpus-expectations-the-engine-contradicts; that one check 996 passes against a wrong device and fails
		/// against a right one is the clearest statement of why that ruling is wanted.
		/// </para>
		/// <para>
		/// bug-mssql-device-comparetext-does-not-ignore-case moved none of them, and that is the expected result rather than
		/// a sign nothing happened: the corpus's CompareText check is 101, and on the case-insensitive collation this
		/// database has it passed against the wrong map as well as against the right one. The same roll-up - 962 applicable,
		/// 899 passing, 63 failing - was measured before and after that fix.
		/// <see cref="TheDeviceComparesTextIgnoringCaseOnACaseSensitiveDatabase"/> is where that defect is caught, on a
		/// database of its own.
		/// </para>
		/// <para>
		/// <b>The cascade that made 198 of the previous run's 253 failures unreadable is gone</b>, and so is every test
		/// table that used to be left in the database. Until bug-a-failed-device-query-breaks-the-next-statement, a query
		/// the server refused left its cursor bound to the device session's connection and the statement after it died
		/// releasing that cursor: 113 checks recorded only "Unable to open cursor.", 12 recorded only "Object reference not
		/// set to an instance of an object.", and the 73 the leftover tables collided with recorded the engine's or the
		/// server's "already defined". That measurement was 709 passes and 253 failures on 2026-12-10; 186 of the 253 now
		/// pass.
		/// </para>
		/// <para>
		/// The 12 that did not are the last family below, and they are a defect of their own rather than this one coming
		/// back: SQL Server dooms a transaction on a conversion error and the device does not notice, so the corpus's own
		/// finally-drop finds the table it created already rolled back
		/// (tickets/backlog/bug-a-doomed-sql-server-transaction-goes-unnoticed).
		/// </para>
		/// <para>
		/// Of the 63, the families below match 43, and bug-mssql-device-operator-coverage-failures attributes the other 20
		/// check by check and owns the final tidy-up of this list. Most of those mirror families the PostgreSQL device
		/// has - a value outside a D4 type's range that the server accepts, bit shifts, outer joins, Guid - and what is left
		/// of this device's own is a datediff overflow and the case-sensitivity halves of StartsWith (751, 752) and EndsWith
		/// (199), which are the blocked pushdown question rather than work. Three read a
		/// date or a time of day as text, and what disagrees with the engine there is the corpus's own recorded expectation
		/// rather than the device: bug-mssql-device-time-renders-as-wrong-text corrected the device's rendering maps, and the
		/// family below says what each of the three expectations claims; the Guid 227 among them is gone, the map it
		/// recorded having been corrected. The sibling grouping for PostgreSQL was triaged by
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
				// 12 cases, every one of them a To<numeric>(String) check whose string cannot convert: SQL Server dooms the
				// transaction on the conversion error without saying so, the device reports no transaction failure, and the
				// corpus's own finally-drop then finds that the table it created has been rolled back under it. These are the
				// 12 that used to record "Object reference not set to an instance of an object." - the cursor defect's other
				// face - so this is what they say now that the cursor defect is fixed.
				"bug-a-doomed-sql-server-transaction-goes-unnoticed",
				new Regex(@"Cannot drop the table '[^']*TestTable', because it does not exist", RegexOptions.CultureInvariant)
			),
			(
				// 14 cases: a value outside a D4 type's range that SQL Server accepts where the engine refuses it. Matched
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
				// 6 cases where the column's collation answers a comparison the device pushed down, and D4's own answer
				// differs: System.String/108 and /109, the iEqual, iGreater and iGreater(Name,Name) cases, and the
				// case-sensitivity half of StartsWith.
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
			),
			(
				// Case 996. The corpus records "0.01" and "-1.00" for ToString(Money), which is a rendering with no
				// currency symbol, no grouping and a plain minus - the engine's node is decimal.ToString("C") and answers
				// "$0.01" and "($1.00)". So this check passed while the device was wrong and fails now that it agrees with
				// the engine; the three Money cases of the ReadAsString family are the same situation from the other side,
				// that accessor being the "F" rendering the corpus writes here. The sibling fixture carries the same three
				// patterns, 996 and 717 having reached that device first.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Money\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 988, of the same family: the corpus records "True" and "False" where the engine's
				// BooleanToStringNode answers the lower-case D4 keywords. The shared SQLDevice.SQLBooleanToString class now
				// renders them in lower case, so this check fails on both SQL devices rather than on neither.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Boolean\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 717, of the same family: the corpus expects the underscored Guid without the Object_ prefix
				// Schema.Object.NameFromGuid puts on every name it makes, so correcting the map to the engine's answer left
				// this check failing on its own expectation. The other Guid check that used to fail, 227, passes.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"NameFromGuid\(Guid\) failed", RegexOptions.CultureInvariant)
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
		/// The rows the rendering case writes, each value as the D4 selector that makes it. The first row carries the
		/// midnight hour in both its Time and its DateTime, which is the arm of
		/// bug-mssql-device-time-renders-as-wrong-text that nothing automated reached: the device's twelve-hour arms asked
		/// only whether the hour was past noon, so an hour of 0 fell through to the else and rendered as 0. The second row
		/// is noon, the other boundary of the same arm, and the third an afternoon with a two-digit month and day. The four
		/// amounts are what tells the two Money maps apart: a negative one, which the currency rendering parenthesises; one
		/// over a thousand, which it groups and the canonical rendering does not; one with three decimal places, which both
		/// have to round to two; and an ordinary one. Both truth values appear, which is all a Boolean has.
		/// No year below 1000 and no date before 1753, unlike the PostgreSQL sibling's rows: this device declares a D4 Date
		/// and DateTime as T-SQL datetime, whose range begins at 1753-01-01.
		/// </summary>
		private static readonly (int Id, string Calendar, string Clock, string Stamp, string Amount, string Flag)[] RenderingRows =
		[
			(1, "Date(2004, 2, 4)", "Time(0, 0, 45)", "DateTime(2026, 3, 4, 0, 0, 45)", "$98.60", "true"),
			(2, "Date(1978, 9, 15)", "Time(12, 0, 45)", "DateTime(1978, 9, 15, 12, 0, 45)", "-$1.00", "false"),
			(3, "Date(2004, 12, 25)", "Time(14, 30, 45)", "DateTime(2004, 2, 4, 23, 59, 59)", "$1000.50", "true"),
			(4, "Date(2026, 3, 4)", "Time(11, 1, 1)", "DateTime(2004, 2, 4, 11, 1, 1)", "$0.128", "false")
		];

		/// <summary>The two operators that render a value as text, as D4 names them: the AsString representation's read accessor and the String conversion.</summary>
		private static readonly string[] RenderingOperators = [ "ReadAsString", "ToString" ];

		/// <summary>Creates the rendering table, one column of each type that renders as text, and writes the rows.</summary>
		private static string RenderingTableCreation()
		{
			var rows = new string[RenderingRows.Length];
			for (int index = 0; index < RenderingRows.Length; index++)
			{
				var row = RenderingRows[index];
				rows[index] =
					String.Format
					(
						"row {{ {0} ID, {1} Calendar, {2} Clock, {3} Stamp, {4} Amount, {5} Flag }}",
						row.Id,
						row.Calendar,
						row.Clock,
						row.Stamp,
						row.Amount,
						row.Flag
					);
			}
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} " +
						"{{ ID : Integer, Calendar : Date, Clock : Time, Stamp : DateTime, Amount : Money, Flag : Boolean, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					DeviceLibraryName,
					RenderingTableName,
					DeviceUnderTestName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Every map that renders a date, a time of day, an amount or a truth value as text returns, from the server, the
		/// text the engine returns for the same value. Nine maps over five column types: the AsString representation's read
		/// accessor and the String conversion for each of Date, Time, DateTime and Money, and the String conversion alone
		/// for Boolean.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This asserts nothing of its own about what the text should be, so it is not a second oracle beside the corpus:
		/// each expectation is read from the engine at run time, by applying the same operator to the same value written as
		/// a literal. A literal holds no device table, so that side is the engine's own accessor or conversion node - which
		/// is where the specification for this lives (Date, Time and DateTime render with .NET's "d", "T" and "G" format
		/// strings in NativeAccessorNodes and DateTimeNodes, Money with "F" for the accessor and "C" for the conversion, and
		/// a Boolean as the lower-case D4 keyword either way) - while the extend over the device table is translated and
		/// answered by the server.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make that sound, and the pair is the guard rather than either half: the
		/// Query.Extend.Time case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device does push all
		/// nine of these maps into the server for these five column types, and this case pins that what it pushes says what
		/// the engine says. Without the golden, a device that quietly left a rendering to the engine would pass here against
		/// itself.
		/// </para>
		/// <para>
		/// Why in C# when the corpus has cases over these operators: several of the corpus's own recorded expectations over
		/// them disagree with the engine - the three ReadAsString checks over Date, Time and DateTime, which disagree with
		/// each other as well, and the ToString checks over Money and Boolean, which record the text this device gave
		/// before bug-mssql-device-renders-values-as-text-the-engine-does-not - and a recorded expectation may not be edited
		/// to settle that; device-corpus-expectations-the-engine-contradicts owns the ruling. Asking the engine for the
		/// expectation needs no ruling. Like every rendering check in this suite it reads the engine in the culture the
		/// process runs in, and the device's SQL spells the en-US ordering, the English AM and PM and the en-US currency
		/// format, so the two agree only while that is the culture; the maps carry a note saying so.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryRenderingMapReturnsTheTextTheEngineReturns()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("read a Date, a Time, a DateTime, a Money and a Boolean back as text through a SQL Server device"));

			_instance.ExecuteScript(RenderingTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in RenderingRows)
					// ReadAsString is asked of every column but Flag, and that omission is deliberate: this device has no
					// map for System.Boolean.ReadAsString - the line is commented out in its own SystemCatalog.d4 - so with
					// it here the device would refuse the whole extend, the engine would answer both sides of the
					// comparison, and the case would record a pass that says nothing about the device.
					foreach (var column in new[]
						{
							("Calendar", row.Calendar, RenderingOperators),
							("Clock", row.Clock, RenderingOperators),
							("Stamp", row.Stamp, RenderingOperators),
							("Amount", row.Amount, RenderingOperators),
							("Flag", row.Flag, new[] { "ToString" })
						})
						foreach (var rendering in column.Item3)
							DeviceMapComparison.CompareWithTheEngine
							(
								_instance,
								disagreements,
								String.Format("{0}({1})", rendering, column.Item2),
								String.Format
								(
									"({0}.{1} add {{ {2}({3}) Rendered }})[{4} by {{ ID }}].Rendered",
									DeviceLibraryName,
									RenderingTableName,
									rendering,
									column.Item1,
									row.Id
								),
								String.Format("{0}({1})", rendering, column.Item2)
							);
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

		/// <summary>
		/// Every map this device registers over a D4 <c>Guid</c> answers what the engine answers. Six maps: the three that
		/// render a Guid as text, compared with the text the engine renders for the same value, and the three that make a
		/// Guid out of text, each used where the value's own type has to be right - a restriction against the Guid column -
		/// and compared with what the engine answers for the same restriction over a table literal.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of the two Guid arms of bug-mssql-device-renders-values-as-text-the-engine-does-not. A Guid is
		/// a T-SQL <c>uniqueidentifier</c> on this device, and two of the three rendering maps were wrong:
		/// <c>ReadValue</c> was the shared uncast read accessor, so the driver handed the engine a <c>System.Guid</c> where
		/// the plan's column is a String and the read failed outright with <em>Unable to cast object of type 'System.Guid'
		/// to type 'System.String'</em>; and <c>NameFromGuid</c> omitted the <c>Object_</c> prefix that the engine's own
		/// Schema.Object.NameFromGuid puts on every name it makes. Both cast and lower the value now, which also settles
		/// the case T-SQL's upper-case rendering of a uniqueidentifier would otherwise have left wrong.
		/// </para>
		/// <para>
		/// The three maps that go the other way were not defects here and are asked anyway, because what makes them right
		/// on this device is a fact about T-SQL rather than about the maps: a character string converts to a
		/// uniqueidentifier implicitly, so the uncast shapes work. On the PostgreSQL device the same three were defects
		/// (bug-pgsql-device-guid-maps-treat-a-uuid-as-text), PostgreSQL casting neither way, and
		/// <see cref="LivePGSQLDeviceTest.EveryGuidMapAnswersWhatTheEngineAnswers"/> is this case's sibling there. So this
		/// case is also what would notice if a later change took the implicit conversion away.
		/// </para>
		/// <para>
		/// The values, the table and the probe itself are <see cref="DeviceGuidMapProbe"/>, shared with the sibling: a
		/// Guid is the same value on every server, so the two fixtures asked the same six maps of the same five values.
		/// That is also where the reason the expectations are read from the engine rather than written in C# is recorded.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, and the pair is the guard rather than either half: the
		/// Query.Extend.Guid case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device really does push
		/// all six of these into the server, and this case pins that what it pushes answers what the engine answers.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryGuidMapAnswersWhatTheEngineAnswers()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("read a Guid back as text, and make one from text, through a SQL Server device"));

			Assert.That
			(
				DeviceGuidMapProbe.Disagreements(_instance, DeviceLibraryName, DeviceUnderTestName),
				Is.Empty,
				"a Guid map did not answer what the engine answers for the same value"
			);
		}

		/// <summary>The table the character-counting case below writes, on the device under test.</summary>
		private const string CharacterCountTableName = "CharacterCountTest";

		/// <summary>The Unicode column of that table: a plain D4 String, which this device declares as an nvarchar.</summary>
		private const string UnicodeColumnName = "S";

		/// <summary>
		/// The second column, the same D4 String declared as a varchar - the per-column escape hatch a deployment that does
		/// not want Unicode storage uses (the Storage.NativeDomainName tag, read by SQLString.NativeDomainName). It is here
		/// because it is the reason these maps cannot simply halve a byte count: this column holds one byte per character
		/// where the other holds two.
		/// </summary>
		private const string SingleByteColumnName = "V";

		/// <summary>
		/// The values the character-counting case writes, each as the D4 String literal that selects it, with the second
		/// operand each operator gets for that value.
		/// </summary>
		/// <remarks>
		/// Each row is here for something a shorter list would not reach: a value padded wider than twice its own length
		/// (every row), the empty string (4), a value with a trailing blank and a pattern that is nothing but a blank (6), a
		/// value whose characters are two bytes each in the Unicode column and unrepresentable in the single-byte one (7), a
		/// value whose suffix also occurs at its start (8, which is what no arithmetic over a found position can answer,
		/// CharIndex reporting the first occurrence), a pattern that is the whole value plus a trailing blank (9, which
		/// T-SQL's blank-padded comparison makes equal to the value unless the comparison defeats it), a pattern that is a
		/// blank in the middle (10), and an empty pattern against a value that is not empty (11).
		/// </remarks>
		private static readonly (int Id, string Value, string Suffix, string Prefix, string Needle, bool NeedsUnicode)[] CharacterCountRows =
		[
			(1, "Alphora", "ora", "Alp", "pho", false),
			(2, "I am your father", "father", "I am", "your", false),
			(3, "A_B", "_B", "A_", "_", false),
			(4, "", "", "", "", false),
			(5, "Four", "Four", "Four", "Four", false),
			(6, "ab ", " ", "a", "b", false),
			(7, "\u4e2d\u6587 \u00e9", "\u00e9", "\u4e2d", "\u6587", true),
			(8, "abcabc", "abc", "abc", "bc", false),
			(9, "ab", "ab ", "ab ", "ab ", false),
			(10, "a b", " b", "a ", " ", false),
			(11, "xyz", "", "", "", false)
		];

		/// <summary>
		/// Every expression the character-counting case asks of one value, as a format string whose {0} is either the column
		/// name - which makes it the device's answer - or the value written as a literal, which makes it the engine's.
		/// </summary>
		/// <remarks>
		/// The two pad widths are deliberate: 10 is wider than every value here and so reaches the padding arm, and 2 is
		/// narrower than most and so reaches the arm that returns the value unchanged - the arm that compares the caller's
		/// width with the value's length, which is where a byte count was being compared with a character count.
		/// </remarks>
		private static IEnumerable<string> CharacterCountExpressions(string suffix, string prefix, string needle)
		{
			yield return "Length({0})";
			yield return "PadLeft({0}, 10)";
			yield return "PadRight({0}, 10)";
			yield return "PadLeft({0}, 10, \"x\")";
			yield return "PadRight({0}, 10, \"x\")";
			yield return "PadLeft({0}, 2)";
			yield return "PadRight({0}, 2)";
			yield return String.Format("EndsWith({{0}}, \"{0}\")", suffix);
			yield return String.Format("StartsWith({{0}}, \"{0}\")", prefix);
			yield return String.Format("LastIndexOf({{0}}, \"{0}\")", needle);
			yield return String.Format("LastPos(\"{0}\", {{0}})", needle);

			// IndexOf and Pos are left out where the pattern is empty, and only there: those two answer 0 on this device
			// and -1 in the engine, and which of the two is the specification is the ruling
			// tickets/blocked/device-corpus-expectations-the-engine-contradicts asks for - the engine's -1 is deliberate and
			// the corpus's check 722 records 0, so a case that asserted either one would decide it. The NOTE on MSSQLPos in
			// libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs carries the evidence.
			if (needle.Length > 0)
			{
				yield return String.Format("IndexOf({{0}}, \"{0}\")", needle);
				yield return String.Format("Pos(\"{0}\", {{0}})", needle);
			}
		}

		/// <summary>Creates the character-counting table, one Unicode column and one single-byte column, and writes the rows.</summary>
		private static string CharacterCountTableCreation()
		{
			var rows = new List<string>();
			foreach (var row in CharacterCountRows)
				rows.Add
				(
					String.Format
					(
						"row {{ {0} ID, \"{1}\" {2}, \"{3}\" {4} }}",
						row.Id,
						row.Value,
						UnicodeColumnName,
						// A value the single-byte column cannot hold goes in as the empty string rather than as itself: SQL
						// Server stores a question mark per character for it, so writing it would make this case compare the
						// engine's answer about the value with the device's answer about a different value. The row is asked
						// of the Unicode column only, so what is in this column for it is never read.
						row.NeedsUnicode ? String.Empty : row.Value,
						SingleByteColumnName
					)
				);
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, {3} : String, {4} : String tags {{ Storage.NativeDomainName = \"varchar(30)\" }}, key {{ ID }} }};\r\n" +
						"insert table {{ {5} }} into {1};\r\n",
					DeviceLibraryName,
					CharacterCountTableName,
					DeviceUnderTestName,
					UnicodeColumnName,
					SingleByteColumnName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Every map whose answer depends on counting the characters of a value returns, from the server, what the engine
		/// returns for the same value: Length, the four PadLeft and PadRight signatures, EndsWith, StartsWith, LastIndexOf,
		/// LastPos, IndexOf and Pos.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The defect this was added for is bug-mssql-device-counts-bytes-where-d4-counts-characters. A D4 String became an
		/// nvarchar column (bug-mssql-device-text-columns-lose-characters), two bytes per character, and these maps were
		/// written around T-SQL's DATALENGTH, which counts bytes: Length answered twice the characters, the pads compared
		/// the caller's width with a byte count and so padded to the wrong width, and EndsWith answered false for every
		/// value it was given.
		/// </para>
		/// <para>
		/// It asserts nothing of its own about what the answers should be, so it is not a second oracle beside the corpus:
		/// each expectation is read from the engine at run time by applying the same operator to the same value written as a
		/// literal, which a literal makes the engine evaluate. The corpus does cover six of these operators - checks 614,
		/// 718 to 721, 198 and 199 - but a recorded expectation may not be edited, three of the operators here have no check
		/// at all, and none of the checks reaches the single-byte column or the patterns rows 8 to 11 carry.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, and the pair is the guard rather than either half: the
		/// Query.Extend.OperatorTranslation case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device
		/// really does push all of these into the server except IndexOf and Pos, and this case pins that what it pushes says
		/// what the engine says. Without the golden, a device that quietly left one of them to the engine would pass here
		/// against itself. IndexOf and Pos are the two the golden cannot carry - that corpus is shared with the PostgreSQL
		/// device, which maps neither - and what stands in for it is that both of them disagreed with the engine before the
		/// fix and agree after it, which only a pushed-down expression can do.
		/// </para>
		/// <para>
		/// Both column types are asked, because the two differ in exactly the way the defect was about: a D4 String is an
		/// nvarchar column of two bytes per character unless the column carries Storage.NativeDomainName, which is how a
		/// deployment asks for a varchar of one byte per character. A map that halved a byte count would pass on one and
		/// fail on the other.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryCharacterCountingMapReturnsWhatTheEngineReturns()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("count the characters of a value through a SQL Server device"));

			_instance.ExecuteScript(CharacterCountTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in CharacterCountRows)
					foreach (string column in row.NeedsUnicode ? new[] { UnicodeColumnName } : new[] { UnicodeColumnName, SingleByteColumnName })
						foreach (string expression in CharacterCountExpressions(row.Suffix, row.Prefix, row.Needle))
						{
							object fromDevice =
								_instance.Evaluate
								(
									String.Format
									(
										"({0}.{1} add {{ {2} Computed }})[{3} by {{ ID }}].Computed",
										DeviceLibraryName,
										CharacterCountTableName,
										String.Format(expression, column),
										row.Id
									)
								);
							object fromEngine = _instance.Evaluate(String.Format(expression, "\"" + row.Value + "\""));
							if (!Equals(fromDevice, fromEngine))
								disagreements.Add
								(
									String.Format
									(
										"{0} over column {1} of row {2}: the device returned \"{3}\" where the engine returns \"{4}\".",
										String.Format(expression, "\"" + row.Value + "\""),
										column,
										row.Id,
										fromDevice,
										fromEngine
									)
								);
						}
				Assert.That
				(
					disagreements,
					Is.Empty,
					"a map that counts characters returned something the engine does not return for the same value"
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, CharacterCountTableName));
			}
		}

		/// <summary>
		/// The second database this pass puts a device's tables in: the same server, created with a case-sensitive collation.
		/// </summary>
		/// <remarks>
		/// A database of its own because a collation belongs to a database, and because DataphorDeviceCoverage must stay as
		/// it is: the corpus runs on it, and its recorded failure families are what a case-insensitive collation produces.
		/// </remarks>
		private const string CaseSensitiveDatabaseName = "DataphorDeviceCoverageCaseSensitive";

		/// <summary>The collation that database is created with - the case-sensitive sibling of a stock installation's default.</summary>
		/// <remarks>
		/// SQL_Latin1_General_CP1_CS_AS rather than a Windows collation, because it differs from the
		/// SQL_Latin1_General_CP1_CI_AS a stock SQL Server and every LocalDB instance default to in nothing but the CI/CS
		/// letters: so the pass below changes one property of the database and not two.
		/// </remarks>
		private const string CaseSensitiveCollation = "SQL_Latin1_General_CP1_CS_AS";

		/// <summary>The device the case-folding case creates, against <see cref="CaseSensitiveDatabaseName"/>.</summary>
		private const string CaseSensitiveDeviceName = "CaseSensitiveDevice";

		/// <summary>The table the case-folding case writes, on that device.</summary>
		private const string CompareTextTableName = "CompareTextTest";

		/// <summary>
		/// A <c>CompareText</c> this device evaluates says that two spellings differing only in case are the same text, which
		/// is what the engine says for the same pair - on a database whose collation says they are different text.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of bug-mssql-device-comparetext-does-not-ignore-case, and the sibling of
		/// <see cref="LivePGSQLDeviceTest.TheDeviceComparesTextIgnoringCase"/>. D4 has two text comparisons: iCompare and its
		/// relatives are ordinal and case-sensitive, and CompareText is ordinal <em>ignoring case</em> - Globalization.d4 in
		/// TestFramework.Coverage.Scripts states that rule and pins it on the engine. This device mapped CompareText onto
		/// SQLDevice.SQLCompare, the plain comparison the database answers with its own collation, so a CompareText the
		/// device evaluated answered -1 for "Alphora" against "ALPHORA" where the engine answers 0. The map folds both sides
		/// with T-SQL's Upper now.
		/// </para>
		/// <para>
		/// <b>Why this one case needs a database of its own.</b> On the collation a stock SQL Server and every LocalDB
		/// instance default to, SQL_Latin1_General_CP1_CI_AS, the plain comparison ignores case too - so the wrong map gave
		/// the right answer and a case on DataphorDeviceCoverage would have passed against it. Measured 2026-12-12 on SQL
		/// Server 2016 LocalDB, driving the engine over a copied library folder: CompareText over two columns of a table on
		/// this device answered 0 for that pair on a CI database both before and after the fix, and -1 before and 0 after on
		/// a database differing only in holding SQL_Latin1_General_CP1_CS_AS. So the collation is the one thing this case
		/// changes, and <see cref="TestEnvironment.MSSQLDatabaseComparesTextCaseSensitively"/> is asked rather than assumed:
		/// a case that silently ran on a case-insensitive database would be a case that proves nothing.
		/// </para>
		/// <para>
		/// One pair, because one behaviour is at stake: whether the comparison the device pushes folds case. What is
		/// deliberately not pinned here is the magnitude - the engine answers the difference between the first differing
		/// characters, so CompareText("Alphora", "ora") is -14 on the engine and -1 through a device that answers the sign - and
		/// the ordering, the folded values being ordered by the database's collation rather than by character code, which is
		/// why CompareText("A_B", "ab") is 29 on the engine and -1 here. Both measured the same day, both unchanged by this
		/// fix, and both belong to device-pushdown-comparison-and-order-semantics - which carries the measurement that the
		/// shipped reference page, docs/reference/system-library/operators/System.CompareText.md, documents the result as
		/// -1, 0 or 1, so the engine is the outlier on the magnitude rather than the device. A pair differing only in case is
		/// the one comparison where no collation and no sign convention can excuse a difference.
		/// </para>
		/// <para>
		/// The golden Query.Restrict.CompareText of <see cref="MSSQLDeviceTranslationGoldenTests"/> is the other half of the
		/// guard and needs no server at all: it pins that the device really pushes the folded comparison down. Without it, a
		/// device that quietly left CompareText to the engine would pass here against itself.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceComparesTextIgnoringCaseOnACaseSensitiveDatabase()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("compare text ignoring case through a SQL Server device"));

			TestEnvironment.EmptyMSSQLDatabase(CaseSensitiveDatabaseName, CaseSensitiveCollation);
			Assert.That
			(
				TestEnvironment.MSSQLDatabaseComparesTextCaseSensitively(CaseSensitiveDatabaseName),
				Is.True,
				String.Format
				(
					"the database {0} does not compare text case sensitively, so this case cannot see the defect it is for - drop it and let this pass create it with {1}",
					CaseSensitiveDatabaseName,
					CaseSensitiveCollation
				)
			);

			// Three scripts rather than one, for the reason the fixture's own Registration gives: a device is started in a
			// statement of its own so that its operator maps are committed before anything reads the catalog for them.
			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n{1}\r\n",
					DeviceLibraryName,
					TestEnvironment.MSSQLDeviceDefinition(CaseSensitiveDeviceName, CaseSensitiveDatabaseName, "command")
				)
			);
			_instance.ExecuteScript(String.Format("Diagnostics.EnsureDeviceStarted('{0}');\r\n", CaseSensitiveDeviceName));
			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, S1 : String, S2 : String, key {{ ID }} }};\r\n" +
						"insert table {{ row {{ 1 ID, \"Alphora\" S1, \"ALPHORA\" S2 }} }} into {1};\r\n",
					DeviceLibraryName,
					CompareTextTableName,
					CaseSensitiveDeviceName
				)
			);
			try
			{
				var disagreements = new List<string>();
				DeviceMapComparison.CompareWithTheEngine
				(
					_instance,
					disagreements,
					"CompareText(\"Alphora\", \"ALPHORA\")",
					String.Format("({0}.{1} add {{ CompareText(S1, S2) R }})[1 by {{ ID }}].R", DeviceLibraryName, CompareTextTableName),
					"CompareText(\"Alphora\", \"ALPHORA\")"
				);
				Assert.That(disagreements, Is.Empty, "the device did not compare text the way the engine compares it");
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, CompareTextTableName));
			}
		}

		/// <summary>The unqualified name of the table the refused-query case creates, which is also the name the device gives it on the server.</summary>
		private const string RefusedQueryTableShortName = "RefusedQueryTest";

		/// <summary>The same table qualified: a script run here is run on a session with no default library.</summary>
		private const string RefusedQueryTableName = DeviceLibraryName + "." + RefusedQueryTableShortName;

		/// <summary>Creates that table on the device under test and writes the one row the statements below read.</summary>
		private static readonly string RefusedQueryTableCreation =
			String.Format
			(
				"SetLibrary('{0}');\r\n" +
					"create table {1} in {2} {{ ID : Integer, N : Integer, key {{ ID }} }};\r\n" +
					"insert table {{ row {{ 1 ID, 0 N }} }} into {1};\r\n",
				DeviceLibraryName,
				RefusedQueryTableShortName,
				DeviceUnderTestName
			);

		/// <summary>
		/// A query this server refuses: the row carries a zero and the device pushes the division into the server, so what
		/// comes back is SQL Server's own "Divide by zero error encountered." rather than the engine's own arithmetic error.
		/// </summary>
		private static readonly string RefusedQuery =
			String.Format("ScriptData('{0} add {{ 1 div N Q }}');\r\n", RefusedQueryTableName);

		/// <summary>The statement after it, with nothing wrong with it: the row that was written, read back through the device.</summary>
		private static readonly string BlamelessRead =
			String.Format
			(
				"if Count({0}) <> 1 then raise Error('the read after the refused query did not find the row that was written.');\r\n",
				RefusedQueryTableName
			);

		/// <summary>The drop the corpus runs in a finally, and the statement whose failure is what leaves a table on the server.</summary>
		private static readonly string RefusedQueryTableDrop =
			String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, RefusedQueryTableShortName);

		/// <summary>How many tables the database holds under the case's own name: "0" once the drop has reached the server.</summary>
		private static string TablesNamedAfterTheCase()
		{
			return
				TestEnvironment.QueryMSSQL
				(
					TestEnvironment.MSSQLConnectionStringFor(DatabaseName),
					String.Format("select count(*) from sys.tables where name = '{0}'", RefusedQueryTableShortName)
				);
		}

		/// <summary>
		/// A query the server refuses does not break the statement after it, and the drop that follows still reaches the
		/// server. The reproduction of bug-a-failed-device-query-breaks-the-next-statement: a refused fetch used to leave its
		/// cursor bound to the only connection in the device session's execute pool, and the next statement's cursor switch
		/// then failed trying to close it - with "Unable to open cursor." and nothing under it - before reaching the server at
		/// all. Exactly one statement was destroyed per refused query, and where that statement was the <c>drop table</c> of a
		/// finally, the table was left in the database while the D4 catalog forgot it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Three things about the shape, each of which the defect needs. <b>One session</b>, because the connection pool that
		/// holds the failed cursor is the device session's, which is the engine session's. <b>One process.</b> And <b>one
		/// transaction</b> around all three statements: with none, each statement is its own, and the device session disposes
		/// its execute-pool connection at the end of each one - so the statement after a refused query opens a connection with
		/// nothing wrong with it and the defect cannot show (measured 2026-12-12: the same three statements with no
		/// transaction pass on the shipped code). The corpus meets it in exactly this shape, its CheckDeviceItemFromTable
		/// running a whole check and the drop of its finally in one statement.
		/// </para>
		/// <para>
		/// The first assertion is that the refused query reports the server's error rather than the opaque one: 125 of the
		/// corpus's recorded failures were the poisoned statement's "Unable to open cursor." or "Object reference not set to an
		/// instance of an object.", so an error naming no cause is the defect's other face and not merely unhelpful text. The
		/// sibling is <see cref="LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable"/>, which passes with or without the
		/// fix: the change is in the shared SQLDevice, so the PostgreSQL device has to be held to it rather than assumed safe.
		/// </para>
		/// <para>
		/// This is a live case rather than a coverage script because no script the coverage runner finds may need a database
		/// server, and the defect needs one: it is a server-side cursor's own teardown that fails.
		/// </para>
		/// </remarks>
		[Test]
		public void ARefusedQueryDoesNotBreakTheNextStatement()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("refuse a query on a SQL Server device and run the statement after it"));

			_instance.ExecuteScript(RefusedQueryTableCreation);
			try
			{
				IServerSession session = _instance.Connect();
				try
				{
					IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
					try
					{
						process.BeginTransaction(IsolationLevel.CursorStability);
						try
						{
							string refused = FrontendFixture.FlattenMessages(Assert.Catch(() => process.ExecuteScript(RefusedQuery)));
							Assert.That
							(
								refused,
								Does.Contain("Divide by zero"),
								"the refused query did not report the server's own error. It raised: " + refused
							);

							Exception poisoned = null;
							try
							{
								process.ExecuteScript(BlamelessRead);
							}
							catch (Exception exception)
							{
								poisoned = exception;
							}
							Assert.That
							(
								poisoned,
								Is.Null,
								poisoned == null
									? String.Empty
									: "the statement after the refused query failed, carrying: " + FrontendFixture.FlattenMessages(poisoned)
							);

							process.ExecuteScript(RefusedQueryTableDrop);
							process.CommitTransaction();
						}
						finally
						{
							if (process.InTransaction)
								process.RollbackTransaction();
						}

						Assert.That
						(
							TablesNamedAfterTheCase(),
							Is.EqualTo("0"),
							"the table is still in the database although the drop after the refused query reported success."
						);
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
			finally
			{
				// Only for a run that failed before the drop above, which is itself part of what this case asserts; the
				// fixture empties its database at the start of a run rather than at the end.
				try
				{
					_instance.ExecuteScript(RefusedQueryTableDrop);
				}
				catch
				{
					// The table is already gone, which is the ordinary case.
				}
			}
		}

	}
}
