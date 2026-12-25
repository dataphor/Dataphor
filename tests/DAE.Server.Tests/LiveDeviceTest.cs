/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
		/// so a family that is fixed is reported rather than quietly matching nothing.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured 2026-12-12 and again, case for case the same, on 2026-12-24, against SQL Server 2016 LocalDB
		/// (MSSQLLocalDB), on a database this fixture empties at the start of the run: <b>962 cases apply - 210 of kind Type and 752 of kind Operator - 899 pass and 63 fail (5 Type,
		/// 58 Operator)</b>, in 1 minute 39 seconds, and afterwards the database holds only the corpus library's own five
		/// tables and not one of the test tables the checks create. The 752 operator cases are coverage nothing had before
		/// December 2026: the corpus's applicability query joined on the engine's generated operator name, which carries an
		/// object id, so it matched no operator case on either SQL device until
		/// debt-the-device-corpus-loses-the-results-before-its-first-failure corrected it. The first measurement after that,
		/// on 2026-12-10, was 709 passing and 253 failing, and 198 of the 253 were one cascade: a query the server refused
		/// left its cursor bound to the device session's connection and destroyed the statement after it - which also left
		/// the test table of a destroyed finally-drop in the database for every later check needing that table to collide
		/// with. bug-a-failed-device-query-breaks-the-next-statement ended both, and
		/// <see cref="ARefusedQueryDoesNotBreakTheNextStatement"/> is what holds the device to it now.
		/// </para>
		/// <para>
		/// <b>Every one of the 63 is attributed below, and not one of them is a wrong translation any longer.</b> That is
		/// the result of the five tickets the SQL Server operator arm was split into, and the arithmetic from the 253 is
		/// worth having in one place. Of the 253, 198 were the cursor defect: 186 of those pass now and the other 12 turned
		/// out to be the doomed-transaction defect, the first family below - which
		/// bug-a-doomed-sql-server-transaction-goes-unnoticed has since fixed without making those twelve pass, for the
		/// reason that family's own comment gives. Of the 55 that were not, eight were the device's: six
		/// character-counting maps (bug-mssql-device-counts-bytes-where-d4-counts-characters - checks 614, 718 to 721 and
		/// 198), the Guid read accessor (227, bug-mssql-device-renders-values-as-text-the-engine-does-not) and the
		/// subtraction of two far-apart DateTimes (590, the last map corrected, held by
		/// <see cref="TheDeviceSubtractsTwoFarApartDateTimes"/>). Four checks started failing in exchange, each on its own
		/// recorded expectation rather than on the device - 717, 988, 992 and 996, which a paragraph below names - which is
		/// how 253 less 186 less 8 plus 4 comes to 63.
		/// </para>
		/// <para>
		/// The CompareText defect (bug-mssql-device-comparetext-does-not-ignore-case) moved none of them, and that is the
		/// expected result rather than a sign nothing happened: the corpus's CompareText check is 101, and on the
		/// case-insensitive collation this database has it passed against the wrong map as well as against the right one.
		/// <see cref="TheDeviceComparesTextIgnoringCaseOnACaseSensitiveDatabase"/> is where that defect is caught, on a
		/// database of its own.
		/// </para>
		/// <para>
		/// So what is left is almost all ruling. <b>Sixty-two of the 63 wait on a ruling, not on code.</b> Fifty-two are
		/// device-corpus-expectations-the-engine-contradicts', in three arms: twenty-eight where the device
		/// and the engine agree and the recorded expectation disagrees with both, twelve whose own text cannot compile or
		/// names a table or an operator that is not there, and twelve whose cleanup a doomed transaction destroys - the arm
		/// that ticket gained on 2026-12-12, when bug-a-doomed-sql-server-transaction-goes-unnoticed fixed the device half of
		/// it and left the corpus half. Ten are device-pushdown-comparison-and-order-semantics', where what a
		/// comparison or an ordering pushed into a database ought to answer is itself the open question. <b>The one that is
		/// work rather than ruling</b> is feat-let-a-sql-device-key-a-binary-column, a keyless table of Binary whose inferred
		/// key has no columns because this device compares no Binary column.
		/// </para>
		/// <para>
		/// Four of the twenty-eight are the clearest statement of why that ruling is wanted, because correcting the device
		/// is what made them fail: 717 (NameFromGuid), 988 (ToString(Boolean)), 992 (ToString(Decimal)) and 996
		/// (ToString(Money)) each record the text this device gave <em>before</em> the ticket that corrected its map -
		/// bug-mssql-device-renders-values-as-text-the-engine-does-not for three of them and
		/// bug-sql-devices-render-a-decimal-with-trailing-zeros for 992 - and each of those four texts contradicts what the
		/// engine answers for the same call.
		/// </para>
		/// <para>
		/// Two things the SQL Server set is not. It is not the PostgreSQL set with the server's name changed: Avg(Integer)
		/// (checks 57, 58 and 250) is an expectations failure there and <b>passes</b> here, the expectation question being
		/// the same and the symptom not. And it is not the same partition <see cref="LivePGSQLDeviceTest"/> records - that
		/// fixture's families are a coarser grouping over a larger set, so the two fixtures' counts do not add to the same
		/// totals.
		/// </para>
		/// <para>
		/// What is asserted and what is not. Each pattern below must match the roll-up, so a family that stops happening
		/// fails the run instead of standing as a stale claim. <b>The failure count is deliberately not asserted, and
		/// neither is the attribution being complete</b>: the set is collation- and version-dependent - the ten pushdown
		/// failures turn mostly on this database's collation, the prefix-and-suffix pair among them having been measured to
		/// agree with the engine on a case-sensitive one - and a count pinned to one server would fail on the next, which is
		/// one CI runs against (at most SQL Server 2019, below the supported minimum). So a <em>new</em> failure arrives as
		/// a line in the reported roll-up rather than as a failed assertion. The roll-up carries the counts and every
		/// failure line and is reported whole as a warning, so what a run found reaches the TRX whether or not a pattern
		/// here names it; reading it is how a new family is noticed.
		/// </para>
		/// <para>
		/// <b>This fixture used not to reach the corpus at all.</b> Until
		/// debt-the-device-corpus-loses-the-results-before-its-first-failure it ran the library's own TestMSSQLDevice.d4,
		/// whose third statement cannot succeed on any version - it raises an error naming every catalog object called
		/// TestFramework.Coverage.Devices.TestDevice-something, and the library's own Logic.d4 creates an operator
		/// TestDevice(Name, Integer) whose catalog name is exactly that. So the run stopped there, the corpus untouched, and
		/// that one statement was this fixture's whole known failure. Driving TestDevice directly never runs it;
		/// test-pre-3-1-scripts-policy still owns whether the script itself may be repaired, and its third arm is where that
		/// question lives.
		/// </para>
		/// <para>
		/// What this fixture proved before it reached the corpus, and still proves: the three libraries register, both SQL
		/// Server devices are created from a device definition that names only a server and a database and connect to the
		/// configured server, and the corpus library's tables and its 1,184 rows are created on one of them through the
		/// device.
		/// </para>
		/// </remarks>
		// Ordered by owning ticket, and within an owner by the arm of it the family belongs to, so that the list reads as
		// the partition the remarks above describe - with one exception kept deliberately: the doomed-transaction family
		// below is its owner's third arm and stays at the head of that owner's families, where it has been since it was
		// recorded, rather than moving to the end of a long list. Each pattern is written against the message the roll-up
		// prints for the check rather than against the check's id: the ids the corpus assigns are generator-assigned and
		// drift, so a pattern over an id would go stale silently where one over a message does not.
		private static readonly (string Ticket, Regex Pattern)[] KnownFailureFamilies =
		[
			(
				// 12 cases, every one of them a To<numeric>(String) check whose string cannot convert - 893, 894, 915, 916, 936,
				// 937, 953, 954, 959, 960, 978 and 979 - and the one family here that is nobody's defect. SQL Server throws the
				// whole transaction away when the conversion fails, and CheckDeviceItemFromTable runs a whole check in one statement
				// and so in one transaction, the create of its table and the drop included. Everything the check does after that is
				// refused, recording its result too, and DeviceCoverageCorpus takes the verdict from the error the statement raises.
				// No savepoint helps: SQL Server refuses to go back to one in a transaction it has doomed. What would have to change is
				// the shape of the check, which is the third arm of the corpus ruling. The server words the failure in three ways, by
				// the type converted to: tinyint, smallint and int (893, 894, 936, 937, 978, 979), numeric and bigint (915, 916, 953,
				// 954), and money (959, 960).
				"device-corpus-expectations-the-engine-contradicts",
				new Regex
				(
					@"Conversion failed when converting the nvarchar value|Error converting data type nvarchar to|Cannot convert a char value to money",
					RegexOptions.CultureInvariant
				)
			),
			(
				// 14 cases, and the first of the eight families of device-corpus-expectations-the-engine-contradicts'
				// first arm - twenty-seven checks where the device and the engine agree and the recorded expectation
				// disagrees with both. These fourteen are an index or a length at the very end of a value, and a
				// fractional value converted to a whole number, where the corpus records a refusal and both the device
				// and the engine answer a value: SubString, Insert and Remove (509, 724, 725, 770, 772, 773), and
				// ToInteger and ToLong over a Decimal and a Money (922, 923, 931, 932, 945, 946, 949, 950). Matched
				// without regard to case because the corpus writes both "out of range" and "Negative Overflow". That
				// ticket's own table names the ToInteger pair of those eight; the ToLong pair is the same semantic and
				// was measured on this device.
				// Case 509 - Insert with an index out of range - fits that description only since
				// bug-a-device-text-position-outside-the-value-answers-wrongly. Before it the device answered nil there,
				// T-SQL's STUFF refusing a start one past the last character, the engine answered a string and the corpus
				// asked for a refusal, so all three disagreed rather than two of the three agreeing. The map clamps the
				// position and concatenates now, so the device answers the engine's string, and the check still fails here
				// for the one reason the other thirteen do: the refusal the corpus records is one nobody raises.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"failed to throw on ", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
			),
			(
				// 3 cases: System.DateTime read as text twice (146, 148) and System.Time once (798). The device is not what is
				// wrong here - bug-mssql-device-time-renders-as-wrong-text corrected the rendering maps that disagreed with the
				// engine, and the System.Date case this family used to match a fourth time now passes. What these three record
				// is the corpus disagreeing with the engine and, in two of them, with itself: the Time check expects a
				// twenty-four-hour "11:01:00" for Time(11,1,1), which does not match its own input, and the two DateTime
				// sequences expect two different forms for the one operator ("2/4/2004 11:01:01" and "2004-2-4 11:01:01"), so
				// no device can pass both. There is no reference runtime to re-derive a recorded expectation from, so none of
				// the three was edited.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"\.ReadAsString\([A-Za-z]+\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 170, of the same arm: the corpus numbers Sunday 1 and the engine numbers it 0, so every DayOfWeek
				// answer is one more than the engine's.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"System\.DayOfWeek\(DateTime\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Cases 431 and 552, of the same arm: the device's outer join is row for row the engine's own, and the literal
				// table the check expects is equal to neither.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Specified i(?:Left|Right)Join\(table,table\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Cases 558 to 561, of the same arm: the corpus expects 32 for 255 shifted right by 3 over each of Byte,
				// Short, Integer and Long, where the device and the engine both answer 31.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"iShiftRight\([A-Za-z]+,Integer\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 996, of the same arm. The corpus records "0.01" and "-1.00" for ToString(Money), which is a rendering
				// with no currency symbol, no grouping and a plain minus - the engine's node is decimal.ToString("C") and
				// answers "$0.01" and "($1.00)". So this check passed while the device was wrong and fails now that it agrees
				// with the engine; the Money cases of the ReadAsString family above are the same situation from the other
				// side, that accessor being the "F" rendering the corpus writes there.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Money\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 992, of the same arm, and the fourth check of this shape. The corpus records "0.00000000", "1.00000000" and
				// "128.00000000" for ToString(Decimal) - a decimal(28, 8) column's full stored scale - where the engine's
				// DecimalToStringNode answers "0", "1" and "128", that node being
				// decimal.ToString("0.#############################"). So this check passed while the device rendered the column's
				// scale and fails now that the map answers what the engine answers
				// (bug-sql-devices-render-a-decimal-with-trailing-zeros). What 717, 988, 996 and this one have in common is the
				// reason: the corpus was recorded against a device, so wherever a device disagreed with the engine about an
				// operator, the corpus agrees with the device rather than with the engine.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Decimal\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 988, of the same arm: the corpus records "True" and "False" where the engine's BooleanToStringNode
				// answers the lower-case D4 keywords. The shared SQLDevice.SQLBooleanToString class renders them in lower case
				// now, so this check fails on both SQL devices rather than on neither.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Boolean\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 717, of the same arm: the corpus expects the underscored Guid without the Object_ prefix
				// Schema.Object.NameFromGuid puts on every name it makes, so correcting the map to the engine's answer left
				// this check failing on its own expectation. The other Guid check that used to fail, 227, passes.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"NameFromGuid\(Guid\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Cases 366 and 371, and the first of the eight families of that ticket's second arm - twelve checks whose own
				// text cannot compile or names something that is not there, none of which has ever run: operator checks were
				// unreachable on either SQL device until December 2026. These two call System.GroupName(String) in their insert
				// statements, an operator the engine does not have. The device corpus is a different corpus from the engine's
				// coverage scripts, so test-pre-3-1-scripts-policy - which this family used to name - does not cover it.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Unable to resolve operator reference ""GroupName""", RegexOptions.CultureInvariant)
			),
			(
				// Cases 71 and 1182, of the same arm: each names a table nothing creates. 71's text says
				// ListBinaryBinaryBinaryTestTable, and 1182's says ListStringIntegerBooleanTestTable where the table it creates
				// is ListStringBooleanTestTable.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Unknown identifier ""List[A-Za-z]*TestTable""", RegexOptions.CultureInvariant)
			),
			(
				// Case 100, of the same arm: its insert statement carries the literal "4.", which a trailing point with no
				// digit after it makes Invalid numeric value to the lexer, by design.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Invalid numeric value", RegexOptions.CultureInvariant)
			),
			(
				// Case 568, of the same arm: its insert names a column Boolean3 where the table it creates has Boolean2.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Target row type does not have a column named ""Boolean3""", RegexOptions.CultureInvariant)
			),
			(
				// Cases 611 and 612, of the same arm: their text reads {"String", "String", "Integer} - a string constant with
				// no closing quote.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Unterminated string constant", RegexOptions.CultureInvariant)
			),
			(
				// Case 918, of the same arm: its NegativeTest( call is missing the opening quote of its first argument, so the
				// check does not parse. Its data is valid Guids, which a ToGuid is not expected to refuse anyway.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@""","" or ""\)"" expected", RegexOptions.CultureInvariant)
			),
			(
				// Case 955, of the same arm: its insert writes a row of a Decimal and a Money into a table selector whose
				// heading is the other way round.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Row expression cannot be converted to the row type for this table selector", RegexOptions.CultureInvariant)
			),
			(
				// Cases 1001 and 1003, of the same arm: their data includes the comma-separated forms "23,12,56" and "1,2,14",
				// which the engine refuses as well as the server does. They lose their transaction like the first family above, and the
				// pattern is written so that neither stands in for the other: these two are a time and a varchar.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Conversion failed when converting (?:date and/or time|the varchar value)", RegexOptions.CultureInvariant)
			),
			(
				// 6 cases where the column's collation answers a comparison the device pushed down and D4's own answer
				// differs: System.String/108 and /109 (761, 762), iEqual(String,String) (368), iGreater(Name,Name) (388),
				// iGreater(String,String) (391), and the case-sensitivity half of StartsWith (752).
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"compared insensitively|Did not compare case sensitively", RegexOptions.CultureInvariant)
			),
			(
				// 2 cases, the ordering half of the same blocked ticket: SQL Server orders a uniqueidentifier differently
				// (224, 225).
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"Next\(\) returned an unexpected row", RegexOptions.CultureInvariant)
			),
			(
				// 2 cases, the prefix-and-suffix half of it: EndsWith (199) and StartsWith (751), whose own wording differs
				// from the collation family's above. Measured 2026-12-11 on a second database collated
				// SQL_Latin1_General_CP1_CS_AS: both operators agree with the engine on every case-differing pair there and
				// disagree on this database, so for these two there is nothing wrong but the collation.
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"Not comparing Case Sensitively|Not working regardless of string case", RegexOptions.CultureInvariant)
			),
			(
				// Case 70, the keyless table of Binary, measured in the PostgreSQL sibling's roll-up first and now here
				// too: a keyless declaration infers its key over the columns the device can compare, this device compares
				// no Binary column, so the key has no columns and the table holds one row - and the corpus's second,
				// distinct value is what that key refuses.
				"feat-let-a-sql-device-key-a-binary-column",
				new Regex(@"Violation of insert transition for constraint ""Key"" defined on table ""[^""]*ListBinaryTestTable""", RegexOptions.CultureInvariant)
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

		/// <summary>geography::Point(47.62, -122.35, 4326) as SQL Server serializes it, in the base64 a D4 Binary selector takes.</summary>
		private const string GeographyPointValue = "5hAAAAEMj8L1KFzPR0BmZmZmZpZewA==";

		/// <summary>geometry::Point(1, 2, 0) as SQL Server serializes it.</summary>
		private const string GeometryPointValue = "AAAAAAEMAAAAAAAA8D8AAAAAAAAAQA==";

		/// <summary>The table the shape-column case creates, unqualified, as it is named on the server and in D4 scripts that set the library.</summary>
		private const string ShapeTableShortName = "ShapeColumnTest";

		/// <summary>The same table qualified: Evaluate runs on a session with no default library.</summary>
		private const string ShapeTableName = DeviceLibraryName + "." + ShapeTableShortName;

		/// <summary>
		/// SQLBinary.CStreamAllocationThreshold: a value read at or above this many bytes is handed to the engine stream-backed.
		/// Written as the number because this project does not reference the SQLDevice library.
		/// </summary>
		private const int StreamAllocationThreshold = 32767;

		/// <summary>
		/// A line string of 3,000 points, as the well-known text geography::STGeomFromText takes: long enough that its
		/// serialization (16 bytes a point, 48,032 in all) is past <see cref="StreamAllocationThreshold"/>.
		/// </summary>
		private static string LongLineString()
		{
			StringBuilder text = new StringBuilder("LINESTRING(");
			for (int index = 0; index < 3000; index++)
			{
				if (index > 0)
					text.Append(", ");
				decimal offset = index * 0.0001m;
				text.Append((-122m + offset).ToString(CultureInfo.InvariantCulture));
				text.Append(' ');
				text.Append((47m + offset).ToString(CultureInfo.InvariantCulture));
			}
			return text.Append(')').ToString();
		}

		/// <summary>One value SQL Server computes over the shape table, through the raw connection rather than the device.</summary>
		private static string QueryTheShapeTable(string expression)
		{
			return TestEnvironment.QueryMSSQL(TestEnvironment.MSSQLConnectionStringFor(DatabaseName), expression);
		}

		/// <summary>
		/// A geography and a geometry column, typed SQLDevice.MSSQLGeography and SQLDevice.MSSQLGeometry, round-trip through the
		/// device: what Dataphor writes, SQL Server reads as the shape that was meant, and what SQL Server stores, Dataphor reads
		/// back byte for byte - including a null and a value past the size at which the engine holds it as a stream.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The round trip feat-sql-server-spatial-types and mssql-cursor-reads-shape-columns-as-bytes exist for. Both cursor
		/// locations are crossed: MSSQLCommand sends a statement beginning with select through a server-side cursor and
		/// everything else client-side, so the D4 reads go server-side and the inserts client-side. What SQL Server makes of
		/// the stored values is asked of SQL Server itself, through the raw connection, so that a value the device wrote
		/// wrong but read back the same wrong way cannot pass.
		/// </para>
		/// <para>
		/// Row 3 is written by SQL Server directly and is 48,032 bytes, so the read hands the engine a stream-backed value;
		/// row 4 is a copy of it made in D4 through a variable, so that the value crosses the engine and the device is given a
		/// stream-backed value to write rather than a statement it could push down whole. The comparison of row 4 with row 3
		/// is made in SQL Server, by STEquals, because the device maps no comparison for these types - SQL Server has none.
		/// Last, row 2's two nils are replaced by an update, once from a selector over a literal and once from a variable,
		/// because an update binds its values through a statement of its own rather than the insert's.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceRoundTripsShapeColumns()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("write and read geography and geometry columns on a SQL Server device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, Shape : SQLDevice.MSSQLGeography {{ nil }}, Outline : SQLDevice.MSSQLGeometry {{ nil }}, key {{ ID }} }};\r\n" +
						"insert table\r\n" +
						"{{\r\n" +
						"\trow {{ 1 ID, SQLDevice.MSSQLGeography(\"{3}\") Shape, SQLDevice.MSSQLGeometry(\"{4}\") Outline }},\r\n" +
						"\trow {{ 2 ID, nil as SQLDevice.MSSQLGeography Shape, nil as SQLDevice.MSSQLGeometry Outline }}\r\n" +
						"}} into {1};\r\n",
					DeviceLibraryName,
					ShapeTableShortName,
					DeviceUnderTestName,
					GeographyPointValue,
					GeometryPointValue
				)
			);
			try
			{
				TestEnvironment.ExecuteOnMSSQL
				(
					TestEnvironment.MSSQLConnectionStringFor(DatabaseName),
					String.Format("insert into {0} (ID, Shape, Outline) values (3, geography::STGeomFromText('{1}', 4326), null)", ShapeTableShortName, LongLineString())
				);

				Assert.That(_instance.Evaluate(String.Format("{0}[1 by {{ ID }}].Shape", ShapeTableName)), Is.EqualTo(Convert.FromBase64String(GeographyPointValue)), "the geography value read back is not the bytes that were written.");
				Assert.That(_instance.Evaluate(String.Format("{0}[1 by {{ ID }}].Outline", ShapeTableName)), Is.EqualTo(Convert.FromBase64String(GeometryPointValue)), "the geometry value read back is not the bytes that were written.");
				Assert.That(_instance.Evaluate(String.Format("IsNil({0}[2 by {{ ID }}].Shape) and IsNil({0}[2 by {{ ID }}].Outline)", ShapeTableName)), Is.True, "a nil written to the two shape columns did not read back as nil.");

				long longLength = (long)_instance.Evaluate(String.Format("Length({0}[3 by {{ ID }}].Shape.AsBinary)", ShapeTableName));
				Assert.That(longLength, Is.GreaterThan(StreamAllocationThreshold), "the long line string is not long enough to be read stream-backed, so this case does not cover that path.");
				Assert.That(longLength.ToString(CultureInfo.InvariantCulture), Is.EqualTo(QueryTheShapeTable(String.Format("select datalength(Shape) from {0} where ID = 3", ShapeTableShortName))), "the long value read through the device is not the length SQL Server stores.");

				_instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}');\r\n" +
							"begin\r\n" +
							"\tvar LShape : SQLDevice.MSSQLGeography := {1}[3 by {{ ID }}].Shape;\r\n" +
							"\tinsert table {{ row {{ 4 ID, LShape Shape, nil as SQLDevice.MSSQLGeometry Outline }} }} into {1};\r\n" +
							"end;\r\n",
						DeviceLibraryName,
						ShapeTableShortName
					)
				);

				Assert.That(QueryTheShapeTable(String.Format("select Shape.STAsText() from {0} where ID = 1", ShapeTableShortName)), Is.EqualTo("POINT (-122.35 47.62)"), "SQL Server does not read the geography Dataphor wrote as the point it was.");
				Assert.That(QueryTheShapeTable(String.Format("select Shape.STSrid from {0} where ID = 1", ShapeTableShortName)), Is.EqualTo("4326"), "the geography Dataphor wrote lost its coordinate system.");
				Assert.That(QueryTheShapeTable(String.Format("select Outline.STAsText() from {0} where ID = 1", ShapeTableShortName)), Is.EqualTo("POINT (1 2)"), "SQL Server does not read the geometry Dataphor wrote as the point it was.");
				Assert.That(QueryTheShapeTable(String.Format("select case when Shape is null and Outline is null then 1 else 0 end from {0} where ID = 2", ShapeTableShortName)), Is.EqualTo("1"), "a nil Dataphor wrote did not reach SQL Server as null.");
				Assert.That
				(
					QueryTheShapeTable
					(
						String.Format
						(
							"select case when copied.Shape.STEquals(original.Shape) = 1 and cast(copied.Shape as varbinary(max)) = cast(original.Shape as varbinary(max)) then 1 else 0 end" +
								" from {0} copied, {0} original where copied.ID = 4 and original.ID = 3",
							ShapeTableShortName
						)
					),
					Is.EqualTo("1"),
					"the long line string Dataphor copied is not, byte for byte, the shape it was copied from."
				);

				_instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}');\r\n" +
							"update {1} where ID = 2 set {{ Outline := SQLDevice.MSSQLGeometry(\"{2}\") }};\r\n" +
							"begin\r\n" +
							"\tvar LShape : SQLDevice.MSSQLGeography := {1}[1 by {{ ID }}].Shape;\r\n" +
							"\tupdate {1} where ID = 2 set {{ Shape := LShape }};\r\n" +
							"end;\r\n",
						DeviceLibraryName,
						ShapeTableShortName,
						GeometryPointValue
					)
				);
				Assert.That(QueryTheShapeTable(String.Format("select Outline.STAsText() from {0} where ID = 2", ShapeTableShortName)), Is.EqualTo("POINT (1 2)"), "SQL Server does not read the geometry a D4 update wrote as the point it was.");
				Assert.That(QueryTheShapeTable(String.Format("select Shape.STAsText() from {0} where ID = 2", ShapeTableShortName)), Is.EqualTo("POINT (-122.35 47.62)"), "SQL Server does not read the geography a D4 update wrote from a variable as the point it was.");
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, ShapeTableShortName));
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
		/// have to round to two; and an ordinary one. Both truth values appear, which is all a Boolean has. The four
		/// quantities are the cases the Decimal maps have, one row carrying three of them for want of more rows: a whole
		/// number (1); a negative value over a thousand with fewer decimal places than the column holds (-1000.5, which is
		/// all three of those cases, and the thousands are what would catch a format string that grouped the digits, this
		/// device's rendering going through a culture-aware FORMAT); zero; and a value at the column's full scale
		/// (0.00000001), which is also the value under one that would catch a format string without the leading zero.
		/// Each quantity is written as a literal carrying the column's own eight decimal places on purpose: ReadAsString
		/// renders the scale of the value it is handed, so a literal written 1.0 would make the engine answer "1.0" where
		/// the column answers "1.00000000", and the case would report a disagreement that is not one.
		/// No year below 1000 and no date before 1753, unlike the PostgreSQL sibling's rows: this device declares a D4 Date
		/// and DateTime as T-SQL datetime, whose range begins at 1753-01-01.
		/// </summary>
		private static readonly (int Id, string Calendar, string Clock, string Stamp, string Amount, string Quantity, string Flag)[] RenderingRows =
		[
			(1, "Date(2004, 2, 4)", "Time(0, 0, 45)", "DateTime(2026, 3, 4, 0, 0, 45)", "$98.60", "1.00000000", "true"),
			(2, "Date(1978, 9, 15)", "Time(12, 0, 45)", "DateTime(1978, 9, 15, 12, 0, 45)", "-$1.00", "-1000.50000000", "false"),
			(3, "Date(2004, 12, 25)", "Time(14, 30, 45)", "DateTime(2004, 2, 4, 23, 59, 59)", "$1000.50", "0.00000000", "true"),
			(4, "Date(2026, 3, 4)", "Time(11, 1, 1)", "DateTime(2004, 2, 4, 11, 1, 1)", "$0.128", "0.00000001", "false")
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
						"row {{ {0} ID, {1} Calendar, {2} Clock, {3} Stamp, {4} Amount, {5} Quantity, {6} Flag }}",
						row.Id,
						row.Calendar,
						row.Clock,
						row.Stamp,
						row.Amount,
						row.Quantity,
						row.Flag
					);
			}
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} " +
						"{{ ID : Integer, Calendar : Date, Clock : Time, Stamp : DateTime, Amount : Money, Quantity : Decimal, Flag : Boolean, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					DeviceLibraryName,
					RenderingTableName,
					DeviceUnderTestName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Every map that renders a date, a time of day, an amount, a decimal number or a truth value as text returns, from
		/// the server, the text the engine returns for the same value. Eleven maps over six column types: the AsString
		/// representation's read accessor and the String conversion for each of Date, Time, DateTime, Money and Decimal, and
		/// the String conversion alone for Boolean.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This asserts nothing of its own about what the text should be, so it is not a second oracle beside the corpus:
		/// each expectation is read from the engine at run time, by applying the same operator to the same value written as
		/// a literal. A literal holds no device table, so that side is the engine's own accessor or conversion node - which
		/// is where the specification for this lives (Date, Time and DateTime render with .NET's "d", "T" and "G" format
		/// strings in NativeAccessorNodes and DateTimeNodes, Money with "F" for the accessor and "C" for the conversion, a
		/// Boolean as the lower-case D4 keyword either way, and a Decimal with decimal.ToString() for the accessor and
		/// decimal.ToString("0.#############################") for the conversion, which is why the two renderings of one
		/// Decimal differ) - while the extend over the device table is translated and answered by the server.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make that sound, and the pair is the guard rather than either half: the
		/// Query.Extend.Time case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device does push all
		/// eleven of these maps into the server for these six column types, and this case pins that what it pushes says
		/// what the engine says. Without the golden, a device that quietly left a rendering to the engine would pass here against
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
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("read a Date, a Time, a DateTime, a Money, a Decimal and a Boolean back as text through a SQL Server device"));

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
							("Quantity", row.Quantity, RenderingOperators),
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
		/// blank in the middle (10), an empty pattern against a value that is not empty (11), and the absent value (12,
		/// whose own remark at the row says what it reaches).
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
			(11, "xyz", "", "", "", false),
			// Row 12 is the absent value, and the one row whose Value is null rather than a piece of text: it writes
			// nothing at all into both columns (see CharacterCountValueLiteral) and asks every expression of them, so each
			// map is read over an argument the engine answers nil for. It is the operator half of
			// bug-a-device-boolean-map-answers-false-over-a-nil-value: all seven of this device's maps that answer 1 or 0 of
			// their own used to answer D4 false here, because an unknown SQL condition falls to the else of the
			// `case when ... then 1 else 0 end` each of them is written as. Of the expressions below, EndsWith and
			// StartsWith are the two in that set; the rest ride along because an absent argument is a thing every map
			// should answer nothing for, and reading them all over one row is free. NeedsUnicode is false because nothing
			// is written: both columns hold the absent value as well as each other. Its pattern arguments are row 1's, so
			// that IndexOf, Pos, LastIndexOf and LastPos are asked as well.
			(12, null, "ora", "Alp", "pho", false)
		];

		/// <summary>
		/// Every expression the character-counting case asks of one value, as a format string whose {0} is either the column
		/// name - which makes it the device's answer - or the value written as a literal, which makes it the engine's.
		/// </summary>
		/// <remarks>
		/// Not every expression here counts characters - the list is the maps whose translation does arithmetic over a
		/// value's length, which is the shape that has gone wrong twice. The two pad widths are deliberate: 10 is wider than
		/// every value here and so reaches the padding arm, and 2 is narrower than most and so reaches the arm that returns
		/// the value unchanged - the arm that compares the caller's width with the value's length, which is where a byte
		/// count was being compared with a character count. The three substring and removal expressions are there for the
		/// opposite defect: those maps computed a length by subtracting the caller's position, which went negative and made
		/// T-SQL refuse the query where the engine answers the empty string. Each reaches it on a different row - SubString
		/// at 1 and Remove on row 4, the empty value, and SubString at 3 on row 9 over the single-byte column, where "ab"
		/// is two bytes rather than four.
		/// The four expressions after them are a third defect, and the one the position clamp was added for
		/// (bug-a-device-text-position-outside-the-value-answers-wrongly): the engine pulls the position a caller gives a
		/// string operator back inside the value before using it, so a position below zero means the start and one past the
		/// end means the end, and these maps handed it to T-SQL, which has neither rule. The appending
		/// <c>Insert({0}, Length({0}), "XY")</c> is the one worth the most: it is how D4 says "put this on the end" and it
		/// needs no unusual input, and T-SQL's STUFF answered null for every row, that position plus one being one past the
		/// last character. No row was added for the four - row 1 reaches all of them, and row 4, the empty value, reaches
		/// the appending Insert by a second path.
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
			yield return "SubString({0}, 1)";
			yield return "SubString({0}, 3)";
			yield return "Remove({0}, 0, 1)";
			yield return "SubString({0}, -1, 3)";
			yield return "Insert({0}, Length({0}), \"XY\")";
			yield return "Insert({0}, -1, \"XY\")";
			yield return "Remove({0}, -1, 1)";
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

		/// <summary>
		/// The D4 that selects a character-counting row's value: the text written as a literal, or <c>nil as String</c>
		/// for the row whose value is absent.
		/// </summary>
		/// <remarks>
		/// One place, because the same literal has to go into the insert and into the expression the engine is asked -
		/// if those two ever differed the case would be comparing the device's answer about one value with the engine's
		/// answer about another.
		/// </remarks>
		private static string CharacterCountValueLiteral(string value)
		{
			return value == null ? "nil as String" : "\"" + value + "\"";
		}

		/// <summary>Creates the character-counting table, one Unicode column and one single-byte column, both nilable, and writes the rows.</summary>
		private static string CharacterCountTableCreation()
		{
			var rows = new List<string>();
			foreach (var row in CharacterCountRows)
				rows.Add
				(
					String.Format
					(
						"row {{ {0} ID, {1} {2}, {3} {4} }}",
						row.Id,
						CharacterCountValueLiteral(row.Value),
						UnicodeColumnName,
						// A value the single-byte column cannot hold goes in as the empty string rather than as itself: SQL
						// Server stores a question mark per character for it, so writing it would make this case compare the
						// engine's answer about the value with the device's answer about a different value. The row is asked
						// of the Unicode column only, so what is in this column for it is never read.
						CharacterCountValueLiteral(row.NeedsUnicode ? String.Empty : row.Value),
						SingleByteColumnName
					)
				);
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, {3} : String {{ nil }}, {4} : String {{ nil }} tags {{ Storage.NativeDomainName = \"varchar(30)\" }}, key {{ ID }} }};\r\n" +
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
									),
									// Row 12's value is absent, so every one of these answers nil on both sides.
									allowNil: true
								);
							object fromEngine = _instance.Evaluate(String.Format(expression, CharacterCountValueLiteral(row.Value)), allowNil: true);
							if (!Equals(fromDevice, fromEngine))
								disagreements.Add
								(
									String.Format
									(
										"{0} over column {1} of row {2}: the device returned \"{3}\" where the engine returns \"{4}\".",
										String.Format(expression, CharacterCountValueLiteral(row.Value)),
										column,
										row.Id,
										fromDevice ?? "nil",
										fromEngine ?? "nil"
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

		/// <summary>The table the nilable-Boolean case below writes, on the device under test.</summary>
		private const string NilBooleanTableName = "NilBooleanTest";

		/// <summary>The three rows that table holds, as the D4 row selectors that write them.</summary>
		/// <remarks>
		/// One row per answer a D4 Boolean has, absent included, so that the two restrictions below are each asked of a
		/// table where the rows they must not find are present. The same text is written into the device's table and
		/// into the table literal the engine is asked about, which is what makes the comparison one question asked of two
		/// holders rather than two questions.
		/// </remarks>
		private const string NilBooleanRows =
			"row { 1 ID, true Flag }, row { 2 ID, false Flag }, row { 3 ID, nil as Boolean Flag }";

		/// <summary>
		/// Asking the device for the rows whose nilable Boolean column holds nothing, and then for the rows where it holds
		/// something, finds what the engine finds when it is asked the same two questions about the same three rows.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The restriction half of bug-a-device-boolean-map-answers-false-over-a-nil-value, and the arm of it that cost
		/// the most: a query asking for the rows whose Boolean column is absent found <em>none</em> of them, where the
		/// engine finds all of them, with nothing in the D4 to suggest it. SQL wants a value rather than a test wherever a
		/// Boolean-typed expression stands in a value position, and the conversion that reads a condition as a value used
		/// to answer 0 for a condition that is neither true nor false - so the restriction reached the server as
		/// <c>case when (col = 1) then 1 else 0 end is null</c>, which is <c>0 is null</c> and never true.
		/// </para>
		/// <para>
		/// Both directions are asked because either one alone passes for the wrong reason: a conversion that answered nil
		/// for every row would satisfy the first and fail the second. Neither asserts a count of its own - each is read
		/// from the engine at run time over the same three rows written as a table literal, which a literal makes the
		/// engine evaluate - so this is not a second oracle beside the device-coverage corpus (decision D2).
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, as it does for the cases above: the Query.Restrict.Nil.Boolean
		/// case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that the restriction really is pushed into the
		/// server, and this case pins that what is pushed finds what the engine finds. Without the golden, a device that
		/// quietly left the restriction to the engine would pass here against itself.
		/// </para>
		/// </remarks>
		[Test]
		public void ARestrictionOverANilableBooleanColumnFindsWhatTheEngineFinds()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("restrict on a nilable Boolean column through a SQL Server device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, Flag : Boolean {{ nil }}, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					DeviceLibraryName,
					NilBooleanTableName,
					DeviceUnderTestName,
					NilBooleanRows
				)
			);
			try
			{
				var disagreements = new List<string>();
				foreach (var restriction in new[] { "IsNil(Flag)", "not(IsNil(Flag))" })
				{
					DeviceMapComparison.CompareWithTheEngine
					(
						_instance,
						disagreements,
						String.Format("the rows where {0}", restriction),
						// Projected onto the key before counting: Count does not resolve over a heading with a nilable column, which
						// the Flag column is and has to be.
						String.Format("Count(({0}.{1} where {2}) over {{ ID }})", DeviceLibraryName, NilBooleanTableName, restriction),
						String.Format("Count(((table {{ {0} }}) where {1}) over {{ ID }})", NilBooleanRows, restriction)
					);
				}
				Assert.That
				(
					disagreements,
					Is.Empty,
					"a restriction over a nilable Boolean column did not find the rows the engine finds"
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, NilBooleanTableName));
			}
		}

		/// <summary>The SQL Server device's shipped catalog script, repository-relative: where the maps the case below derives its own set from are written.</summary>
		private const string CatalogScriptPath = "libraries/MSSQLDevice/Source/SystemCatalog.d4";

		/// <summary>
		/// Every operator this device answers with a piece of SQL computing 1 or 0 answers, about a value the server holds
		/// as null, what the engine answers about the same absent value - asked of every such map the device's own catalog
		/// script carries, in each of its operand positions.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The net itself is <see cref="DeviceNilTruthMapProbe"/>, shared with the sibling case in
		/// <see cref="LivePGSQLDeviceTest"/>; that is where the derivation is described, and where the reasons are kept -
		/// why the set is read out of the shipped script rather than listed in C#, why the declared result type and not
		/// the shape of the SQL decides what is truth-valued, and why Diagnostics.IsSupported is what makes two nils
		/// agreement rather than the engine quietly answering both sides.
		/// </para>
		/// <para>
		/// Two of this device's maps were defects when the net was first run, and they are the reason it exists.
		/// System.Compatible(System.VersionNumber, System.VersionNumber) answered D4 <em>false</em> about an absent
		/// version, its comparison being wrapped in a <c>then 1 else 0 end</c> with no null arm - the same hole
		/// bug-a-device-boolean-map-answers-false-over-a-nil-value closed in twenty-one other maps, in a VersionNumber
		/// operator two hundred lines away from the string ones. System.ToBoolean(System.String) did not answer wrongly
		/// but <em>failed the query</em>: its last arm casts 'Not a valid Boolean Value' to an integer on purpose, to make
		/// an invalid string fail, and a null string reached that arm. Both carry a null arm in front of the existing text
		/// now and nothing else about either was touched - the version comparison's wildcard handling and ToBoolean's
		/// invalid-value arm are D4 operator semantics, so neither moves without a ticket of its own.
		/// </para>
		/// <para>
		/// So this is the reproduction of those two fixes as well as the net under the twenty-one already guarded, of
		/// which only StartsWith and EndsWith were asked about an absent value by anything before - row 12 of
		/// <see cref="EveryCharacterCountingMapReturnsWhatTheEngineReturns"/> above, the device-coverage corpus asking
		/// none of them over a nil.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryTruthValuedMapAnswersWhatTheEngineAnswersAboutAnAbsentValue()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("ask every map that answers true or false about an absent value, through a SQL Server device"));

			Assert.That
			(
				DeviceNilTruthMapProbe.Disagreements(_instance, DeviceLibraryName, DeviceUnderTestName, CatalogScriptPath),
				Is.Empty,
				"a map that answers true or false did not answer what the engine answers about an absent value"
			);
		}

		/// <summary>The table the text-search case below writes, on the device under test.</summary>
		private const string TextSearchTableName = "TextSearchTest";

		/// <summary>
		/// Its unbounded text column - a D4 SQLDevice.SQLText, which this device declares as an ntext. The type matters to
		/// the case: the two operators asked below are mapped over SQLDevice.SQLText and not over String, so a String
		/// column would reach different maps entirely.
		/// </summary>
		private const string TextSearchColumnName = "Note";

		/// <summary>The name the case gives the computed column it reads back.</summary>
		private const string TextSearchResultColumnName = "R";

		/// <summary>The values the text-search case searches in, each with the patterns asked of it.</summary>
		/// <remarks>
		/// <para>
		/// Row 1 is the reproduction: its patterns are the three characters PATINDEX reads as wildcards - an underscore
		/// inside a word and alone, a bare percent sign, and a bracketed character class - beside a plain word that was
		/// always found correctly and a single blank. The blank is what tells a DataLength test from an = '' test: T-SQL
		/// compares character strings blank-padded, so a pattern of nothing but blanks compares equal to '', and an
		/// empty-pattern arm written that way would answer 0 for it instead of finding the blank.
		/// </para>
		/// <para>
		/// Row 2 is the long value, and it is here for the cast to nvarchar(max) in both maps: CharIndex accepts an ntext
		/// argument but SQL Server silently converts it to nvarchar(4000) first, so over an uncast column the needle at
		/// character 5,001 of this value is not found at all.
		/// </para>
		/// <para>
		/// Row 3 is nil, and it is the one row whose patterns include the empty one. Both maps answer an empty pattern
		/// from an arm of their own rather than from CharIndex, and an arm that fires on the pattern alone answers 0 over
		/// a nil value, where CharIndex, the engine's own StringPosNode behind these two signatures and the PostgreSQL
		/// device's position() all answer nil - so this row is what holds that arm to nil propagation. Its other pattern
		/// is an ordinary word, which reaches CharIndex and asks the same of the path that has no arm.
		/// </para>
		/// <para>
		/// The empty pattern is deliberately absent from every row that is not nil. These two answer 0 for it on this
		/// device and -1 in the engine, and which of the two is the specification is the ruling
		/// tickets/blocked/device-corpus-expectations-the-engine-contradicts asks for - the engine's -1 is deliberate and
		/// the corpus's check 722 records 0 - so a case comparing the two over a value would decide it. Over a nil value
		/// it decides nothing: both answers are nil whichever way that ruling goes, because the arm either keeps its nil
		/// guard or stops existing. The same omission, with the same boundary, is in
		/// <see cref="CharacterCountExpressions"/> above.
		/// </para>
		/// </remarks>
		private static readonly (int Id, string Value, string[] Patterns)[] TextSearchRows =
		[
			(1, "orderXid here", ["order_id", "_", "%", "[o]rder", "here", " "]),
			(2, new String('a', 5000) + "needle", ["needle"]),
			(3, null, ["", "needle"])
		];

		/// <summary>
		/// The two expressions the text-search case asks of one value and pattern, as format strings whose {0} is either the
		/// column name - which makes the answer the device's - or the value written as a literal, which makes it the
		/// engine's.
		/// </summary>
		/// <remarks>
		/// Both names are library-qualified, and that is what makes this case reach the maps it is about. Unqualified, in a
		/// session whose current library does not require SQLDevice, Pos and IndexOf resolve to the System signatures over
		/// String and the compiler inserts the narrowing conversion - the plan reads .System.Pos('..',
		/// .SQLDevice.SQLText.ReadValue(.Note)) - so the device translates the String maps over the read accessor instead,
		/// and those were never wrong. Measured 2026-12-13 with ShowPlan over this very table. SQLDevice.Pos(String,
		/// SQLText) and SQLDevice.IndexOf(SQLText, String) are the signatures the device maps and the ones the golden
		/// corpus records, its own library requiring SQLDevice; naming them here asks for the same two.
		/// </remarks>
		private static IEnumerable<string> TextSearchExpressions(string pattern)
		{
			yield return String.Format("SQLDevice.Pos(\"{0}\", {{0}})", pattern);
			yield return String.Format("SQLDevice.IndexOf({{0}}, \"{0}\")", pattern);
		}

		/// <summary>
		/// One of <see cref="TextSearchRows"/>' values as a D4 literal of the column's own type, which is the spelling
		/// both the insert and the engine's side of the comparison need. A nil value is written as a typed nil, the form
		/// the device-coverage corpus uses, because an untyped one resolves neither operator's unbounded-text argument.
		/// </summary>
		private static string TextSearchValueLiteral(string value)
		{
			return value == null ? "nil as SQLDevice.SQLText" : String.Format("SQLDevice.SQLText(\"{0}\")", value);
		}

		/// <summary>Creates the text-search table, one unbounded text column that admits nil, and writes its rows.</summary>
		private static string TextSearchTableCreation()
		{
			var rows = new List<string>();
			foreach (var row in TextSearchRows)
				rows.Add(String.Format("row {{ {0} ID, {1} {2} }}", row.Id, TextSearchValueLiteral(row.Value), TextSearchColumnName));
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, {3} : SQLDevice.SQLText {{ nil }}, key {{ ID }} }};\r\n" +
						"insert table {{ {4} }} into {1};\r\n",
					DeviceLibraryName,
					TextSearchTableName,
					DeviceUnderTestName,
					TextSearchColumnName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Asking where one piece of text occurs inside an unbounded text column returns, from the server, what the engine
		/// returns for the same pattern and the same value: both Pos and IndexOf over a SQLDevice.SQLText column.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of bug-mssql-device-text-search-matches-wildcards. These two maps were written around T-SQL's
		/// PATINDEX, which takes a pattern rather than a piece of text, and the caller's text went into that pattern
		/// unescaped: a search for anything containing %, _ or [ searched for something else and reported a match at
		/// position 0 where the engine's plain substring search answers -1. They use CharIndex over a cast to
		/// nvarchar(max) now - the same cast SQLDevice.SQLText.ReadValue and SQLDevice.Length carry, and for the same
		/// reason, which row 2 of <see cref="TextSearchRows"/> is here to show.
		/// </para>
		/// <para>
		/// It asserts nothing of its own about what the answers should be, so it is not a second oracle beside the corpus:
		/// each expectation is read from the engine at run time by applying the same operator to the same value written as
		/// a literal, which a literal makes the engine evaluate. The corpus has no check over either of these two
		/// signatures - its Pos and IndexOf checks are over String and IString - so no recorded expectation is at stake.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, and the pair is the guard rather than either half, as for
		/// Query.Extend.Guid and Query.Extend.Time: the Query.Extend.TextSearch case of
		/// <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that the device really does push both operators into the
		/// server, without which a device that quietly left one to the engine would pass this case against itself.
		/// </para>
		/// <para>
		/// The projection in the shape is load-bearing, not tidiness: a row extractor over a table that still carries the
		/// SQLDevice.SQLText column makes the device refuse the plan outright - it supports no equality comparison for
		/// that type - and the plan then splits, with the restriction left to the engine, which is a case that would prove
		/// nothing about the device. Projecting onto the key and the computed column drops the text column before the row
		/// is picked, so what the device is asked for is a plan it supports.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryTextSearchOverAnUnboundedColumnReturnsWhatTheEngineReturns()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("search inside an unbounded text column through a SQL Server device"));

			_instance.ExecuteScript(TextSearchTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in TextSearchRows)
					foreach (string pattern in row.Patterns)
						foreach (string expression in TextSearchExpressions(pattern))
						{
							object fromDevice =
								_instance.Evaluate
								(
									String.Format
									(
										"({1}.{2} add {{ {4} {0} }} over {{ ID, {0} }})[{3} by {{ ID }}].{0}",
										TextSearchResultColumnName,
										DeviceLibraryName,
										TextSearchTableName,
										row.Id,
										String.Format(expression, TextSearchColumnName)
									),
									allowNil: true
								);
							object fromEngine = _instance.Evaluate(String.Format(expression, TextSearchValueLiteral(row.Value)), allowNil: true);
							if (!Equals(fromDevice, fromEngine))
								disagreements.Add
								(
									String.Format
									(
										"{0} over row {1}: the device returned \"{2}\" where the engine returns \"{3}\".",
										String.Format(expression, TextSearchColumnName),
										row.Id,
										fromDevice ?? "nil",
										fromEngine ?? "nil"
									)
								);
						}
				Assert.That
				(
					disagreements,
					Is.Empty,
					"a search inside an unbounded text column returned something the engine does not return for the same pattern"
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, TextSearchTableName));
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
		/// sibling is <see cref="LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable"/>, the same three
		/// statements over the PostgreSQL device, which shares the code that was wrong.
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

		/// <summary>The unqualified name of the table the doomed-transaction case creates, which is also its name on the server.</summary>
		private const string DoomedTransactionTableShortName = "DoomedTransactionTest";

		/// <summary>The same table qualified: a script run here is run on a session with no default library.</summary>
		private const string DoomedTransactionTableName = DeviceLibraryName + "." + DoomedTransactionTableShortName;

		/// <summary>Creates that table on the device under test and writes the one row that is there before the doomed statement runs.</summary>
		private static readonly string DoomedTransactionTableCreation =
			String.Format
			(
				"SetLibrary('{0}');\r\n" +
					"create table {1} in {2} {{ ID : Integer, S : String, key {{ ID }} }};\r\n" +
					"insert table {{ row {{ 1 ID, 'abc' S }} }} into {1};\r\n",
				DeviceLibraryName,
				DoomedTransactionTableShortName,
				DeviceUnderTestName
			);

		/// <summary>
		/// One statement, and so one transaction: it writes a row, asks the device for a conversion this server cannot make -
		/// which is what dooms the transaction - and catches that error, the way defensive D4 is written.
		/// </summary>
		private static readonly string DoomedTransaction =
			String.Format
			(
				"SetLibrary('{0}');\r\n" +
					"begin\r\n" +
					"\tinsert table {{ row {{ 2 ID, 'def' S }} }} into {1};\r\n" +
					"\ttry\r\n" +
					"\t\tvar LBad : String := ScriptData('{2} add {{ ToInteger(S) Q }}');\r\n" +
					"\texcept on LError : Error do\r\n" +
					"\t\tvar LSwallowed : Boolean := true;\r\n" +
					"\tend;\r\n" +
					"end;\r\n",
				DeviceLibraryName,
				DoomedTransactionTableShortName,
				DoomedTransactionTableName
			);

		/// <summary>
		/// A statement whose transaction the server has thrown away does not report success. The reproduction of
		/// bug-a-doomed-sql-server-transaction-goes-unnoticed: SQL Server dooms a transaction when one statement in it fails in
		/// certain ways - a string that will not convert to a number is one - and then keeps answering, so nothing says what has
		/// happened unless the client asks. The SQL Server connection class did not ask at the point of failure, so the engine
		/// went on believing it had a transaction, the application carried on, and the statement was reported as successful with
		/// its work discarded.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Two things about the shape. <b>One statement</b>, because the engine gives each statement a transaction of its own and
		/// the write has to be in the same transaction the conversion dooms. And <b>the error is caught in D4</b>, which is what
		/// makes the defect ordinary rather than contrived: a try block around a device call is how defensive D4 is written, it is
		/// what TestFramework.Coverage.Base's own NegativeTest operator is built out of, and any operator with an error handler in
		/// it has the same effect.
		/// </para>
		/// <para>
		/// <b>Why this asserts from C# on the statement and not on a D4 variable inside the handler.</b> The handler catches the
		/// error either way - measured 2026-12-12 on both builds, with a handler that set a flag and a trailing raise that
		/// reported it, and the flag was set on both. What the fix changes is that the device reports a transaction failure, so
		/// Device.WrapException sets the process's stop error and ServerProcess.EndTransactionalCall rolls every transaction level
		/// back and fails the statement as a whole. A case written in D4 around a D4 variable would see no difference between the
		/// two builds, which is the trap worth recording here.
		/// </para>
		/// <para>
		/// What it asserts is the two things an application sees: the statement <em>raises</em> rather than reporting success, and
		/// the error is the device's transaction failure (DeviceException 114112, which is also what tells the engine to roll
		/// back) rather than the server's own conversion error; and the row the statement wrote is not in the table while the row
		/// that was there before it still is. The server's error is under the transaction failure. It used to be error 127125, from
		/// the commit finding that the server had already discarded the transaction, because the fetch did not notice.
		/// </para>
		/// <para>
		/// A live case rather than a coverage script because no script the coverage runner finds may need a database server, and
		/// this needs one: it is a real SQL Server's own doomed-transaction behaviour that is being caught. The corpus meets that
		/// same behaviour twelve times over, in the To&lt;numeric&gt;(String) checks whose string cannot convert, and what it costs
		/// them there is their own cleanup rather than a report of success - which is why the first failure family above changed
		/// owner with this fix while keeping every one of its twelve cases.
		/// </para>
		/// </remarks>
		[Test]
		public void ADoomedTransactionIsNotReportedAsSuccessful()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("doom a transaction on a SQL Server device and see what the statement reports"));

			AssertReportsADoomedTransactionAndStoresNothing(DoomedTransaction);
		}

		private void AssertReportsADoomedTransactionAndStoresNothing(string script)
		{
			WithTheDoomedTransactionTable
			(
				() =>
				{
					string reported = FrontendFixture.FlattenMessages(Assert.Catch(() => _instance.ExecuteScript(script)));
					Assert.That
					(
						reported,
						Does.Contain("Transaction failure on device").And.Contain("Conversion failed"),
						"the statement whose transaction the server discarded did not report a transaction failure and the server's error behind it. It raised: " + reported
					);
					Assert.That
					(
						DoomedTransactionRowCount(),
						Is.EqualTo(1),
						"the table does not hold exactly the row that was there before the doomed statement: either a row that statement wrote survived, or the one before it did not."
					);
				}
			);
		}

		private object DoomedTransactionRowCount()
		{
			return _instance.Evaluate(String.Format("Count({0})", DoomedTransactionTableName));
		}

		private void WithTheDoomedTransactionTable(Action body)
		{
			_instance.ExecuteScript(DoomedTransactionTableCreation);
			try
			{
				body();
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, DoomedTransactionTableShortName));
			}
		}

		/// <summary>One statement that dooms its transaction, handles the error and then runs something else.</summary>
		private static string DoomThen(string doom, bool inACallOfItsOwn, string work)
		{
			return
				String.Format
				(
					"SetLibrary('{0}');\r\nbegin\r\n\ttry\r\n\t\t{1}\r\n\texcept on LError : Error do\r\n\t\tvar LSwallowed : Boolean := true;\r\n\tend;\r\n\t{2}\r\nend;\r\n",
					DeviceLibraryName,
					inACallOfItsOwn ? String.Format("Execute(\"SetLibrary('{0}'); {1}\");", DeviceLibraryName, doom) : doom,
					work
				);
		}

		private static readonly string DoomWithARead =
			String.Format("if Count({0} where ToInteger(S) > 0) < 0 then raise Error('unreachable');", DoomedTransactionTableShortName);

		private static readonly string DoomWithADirectQuery =
			String.Format
			(
				"if Count(SQLDevice.SQLQuery(Name('{0}.{1}'), 'select cast(S as int) as Q from {2}')) < 0 then raise Error('unreachable');",
				DeviceLibraryName,
				DeviceUnderTestName,
				DoomedTransactionTableShortName
			);

		private static readonly string WriteAfterTheLoss =
			String.Format("insert table {{ row {{ 2 ID, 'def' S }} }} into {0};", DoomedTransactionTableShortName);

		private static readonly string DirectWriteAfterTheLoss =
			String.Format
			(
				"SQLDevice.SQLExecute('{0}.{1}', \"insert into {2} (ID, S) values (2, 'def')\");",
				DeviceLibraryName,
				DeviceUnderTestName,
				DoomedTransactionTableShortName
			);

		/// <summary>
		/// What a program writes after the server has thrown its transaction away is refused. The server runs a statement sent then
		/// outside any transaction, so the row used to be stored by a statement that reported everything rolled back.
		/// </summary>
		/// <remarks>
		/// The conversion fails in a fetch, where the client learns that the transaction is gone only as the reader is closed. A
		/// conversion that fails in a statement executed without a reader is known at once, and is not what this is about.
		/// </remarks>
		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void AWriteAfterADoomedTransactionIsRefused(bool lostInACallOfItsOwn, bool writtenDirectly)
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("write to a SQL Server device after it has lost its transaction"));

			AssertReportsADoomedTransactionAndStoresNothing(DoomThen(DoomWithARead, lostInACallOfItsOwn, writtenDirectly ? DirectWriteAfterTheLoss : WriteAfterTheLoss));
		}

		/// <summary>
		/// A query the application wrote itself loses the transaction the same way, and says why. The device was never told of the loss,
		/// and the server's error was replaced by one about a nil value.
		/// </summary>
		[TestCase(false)]
		[TestCase(true)]
		public void ADirectQueryThatDoomsItsTransactionReportsTheServersError(bool lostInACallOfItsOwn)
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("lose a transaction to a query sent through SQLQuery"));

			AssertReportsADoomedTransactionAndStoresNothing(DoomThen(DoomWithADirectQuery, lostInACallOfItsOwn, WriteAfterTheLoss));
		}

		private static readonly string DoomABrowseCursor =
			String.Format
			(
				"var LCursor := cursor({0} where ToInteger(S) > 0 isolation browse); try LCursor.Next(); finally LCursor.Close(); end;",
				DoomedTransactionTableShortName
			);

		/// <summary>A browse cursor reads on a connection of its own, so the transaction the server throws away over it is not the program's.</summary>
		[Test]
		public void ADoomedBrowseCursorDoesNotCostTheProgramItsTransaction()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("doom the transaction of a browse cursor on a SQL Server device"));

			WithTheDoomedTransactionTable
			(
				() =>
				{
					_instance.ExecuteScript(DoomThen(DoomABrowseCursor, false, WriteAfterTheLoss));
					Assert.That(DoomedTransactionRowCount(), Is.EqualTo(2), "the row written after the browse cursor failed is not in the table.");
				}
			);
		}

		[Test]
		public void AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("roll back an inner transaction on a SQL Server device"));

			NestedDeviceLevelCases.AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow(_instance, DeviceLibraryName, DeviceUnderTestName);
		}

		[Test]
		public void AnOuterCursorReadsOnAfterAnInnerTransactionEnds()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("end a transaction inside one that is reading a SQL Server table"));

			NestedDeviceLevelCases.AnOuterCursorReadsOnAfterAnInnerTransactionEnds(_instance, DeviceLibraryName, DeviceUnderTestName);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ARolledBackDropIsGivenBackWithItsRows(bool insideAnother)
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("roll back a dropped table on a SQL Server device"));

			NestedDeviceLevelCases.ARolledBackDropIsGivenBackWithItsRows(_instance, DeviceLibraryName, DeviceUnderTestName, insideAnother);
		}

		/// <summary>The table the DateTime-subtraction case below writes, on the device under test.</summary>
		private const string SubtractionTableName = "DateTimeSubtractionTest";

		/// <summary>
		/// The pairs the subtraction case asks of, each value as the D4 selector that makes it. The two far-apart pairs are
		/// the corpus's own rows of device-coverage check 590 - 72,319 days and 34,237 days - and each is past the roughly
		/// 68 years that is as many seconds as a T-SQL int holds, which is what the old map overflowed on. The other three
		/// are what a day-and-remainder map can get wrong where a plain second count cannot: one whole day, a negative span
		/// whose two times of day straddle a date boundary (so the whole-day part and the remainder have opposite signs),
		/// and two equal values.
		/// No date before 1753 and none after 9999: this device declares a D4 DateTime as a T-SQL datetime, whose range is
		/// that, and the widest span inside it is about 2.6e18 ticks against a bigint's 9.2e18.
		/// </summary>
		private static readonly (int Id, string Left, string Right)[] SubtractionRows =
		[
			(1, "DateTime(2003, 10, 31)", "DateTime(2003, 10, 30)"),
			(2, "DateTime(2099, 10, 3)", "DateTime(1901, 10, 3)"),
			(3, "DateTime(2063, 4, 4)", "DateTime(1969, 7, 9)"),
			(4, "DateTime(2003, 10, 30, 23, 0, 0)", "DateTime(2003, 10, 31, 1, 0, 0)"),
			(5, "DateTime(2004, 2, 4, 11, 1, 1)", "DateTime(2004, 2, 4, 11, 1, 1)")
		];

		/// <summary>Creates the subtraction table, two DateTime columns, and writes the pairs.</summary>
		private static string SubtractionTableCreation()
		{
			var rows = new string[SubtractionRows.Length];
			for (int index = 0; index < SubtractionRows.Length; index++)
			{
				var row = SubtractionRows[index];
				rows[index] = String.Format("row {{ {0} ID, {1} A, {2} B }}", row.Id, row.Left, row.Right);
			}
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, A : DateTime, B : DateTime, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					DeviceLibraryName,
					SubtractionTableName,
					DeviceUnderTestName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Subtracting one DateTime from another over a device table answers what the engine answers for the same two
		/// values, for a span of nearly two centuries as well as for one of a day.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of the first arm of bug-mssql-device-operator-coverage-failures, which is device-coverage check
		/// 590's two far-apart rows: the map was <c>cast(DateDiff(s, {1}, {0}) as bigint) * 10000000</c>, and the cast
		/// reached DateDiff's result rather than its arithmetic, so a span over about 68 years is more seconds than the int
		/// DateDiff returns can hold and the server answered <em>The datediff function resulted in an overflow</em> instead
		/// of a value. Measured 2026-12-12 on SQL Server 2016 LocalDB, before the fix: row 2 and row 3 raised where the
		/// engine answers 62483616000000000 and 29580768000000000 ticks, and the other three rows already agreed.
		/// </para>
		/// <para>
		/// The expectation is read from the engine at run time rather than written here, the way
		/// <see cref="EveryRenderingMapReturnsTheTextTheEngineReturns"/> reads its own: the same subtraction over two
		/// literals holds no device table, so that side is the engine's own node and this case needs no ruling on the
		/// corpus's recorded expectation for check 590. The corpus's own row is kept whole either way - there is no
		/// reference runtime to re-derive a recorded expectation from, so none was edited.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, and the pair is the guard rather than either half: the DS column
		/// of the Query.Extend.Time case of <see cref="MSSQLDeviceTranslationGoldenTests"/> pins that this device really
		/// does push the subtraction into the server, and this case pins that what it pushes answers what the engine
		/// answers. Without the golden, a device that quietly left the subtraction to the engine would pass here against
		/// itself.
		/// </para>
		/// <para>
		/// There is no PostgreSQL sibling: that device maps the same operator to
		/// <c>CAST(extract(epoch from ({0}) - ({1})) AS bigint) * 10000000</c>, which never had an int to overflow, and
		/// check 590 passes there.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceSubtractsTwoFarApartDateTimes()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("subtract two DateTimes nearly two centuries apart through a SQL Server device"));

			_instance.ExecuteScript(SubtractionTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in SubtractionRows)
					DeviceMapComparison.CompareWithTheEngine
					(
						_instance,
						disagreements,
						String.Format("{0} - {1}", row.Left, row.Right),
						String.Format
						(
							"({0}.{1} add {{ (A - B) Elapsed }})[{2} by {{ ID }}].Elapsed",
							DeviceLibraryName,
							SubtractionTableName,
							row.Id
						),
						String.Format("{0} - {1}", row.Left, row.Right)
					);
				Assert.That
				(
					disagreements,
					Is.Empty,
					"subtracting two DateTimes on the device did not answer what the engine answers for the same two values"
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, SubtractionTableName));
			}
		}

	}
}
