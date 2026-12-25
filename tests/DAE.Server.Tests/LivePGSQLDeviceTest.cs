/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Connection.PGSQL;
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
	/// The oracle is the corpus, not this file (decision D2): one row of Coverage.Devices.DeviceCase per case, each
	/// carrying the D4 to run and the answer it must give. This fixture creates the device the corpus needs and then drives
	/// it through <see cref="DeviceCoverageCorpus"/>, one case per statement, and reports the roll-up that comes back.
	/// There is deliberately no assertion here about what PostgreSQL ought to do with a value: a new expectation written in
	/// C# would be a second, unreviewed oracle beside the one the corpus already is.
	/// </para>
	/// <para>
	/// The library's own TestPGSQLDevice.d4 is no longer what runs: it puts the whole corpus in one statement, and a case
	/// that fails on the server takes that statement's transaction - and result rows written inside it - with it. The
	/// script stays in the library for Dataphoria and for a run by hand, with a comment at its top saying so;
	/// <see cref="DeviceCoverageCorpus"/> records the whole of why.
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
		/// <summary>The library holding the device-coverage corpus, named where the driver that runs it names it.</summary>
		private const string CorpusLibraryName = DeviceCoverageCorpus.LibraryName;

		/// <summary>The library the two devices are created in; see the fixture's remarks.</summary>
		private const string DeviceLibraryName = "TestFramework.Coverage.Base";

		/// <summary>The device the corpus library's own registration needs, as its descriptor's default device name.</summary>
		private const string LibraryDeviceName = "TestingDevice";

		/// <summary>The device TestPGSQLDevice.d4 drives.</summary>
		private const string DeviceUnderTestName = "TestDevice";

		/// <summary>
		/// The database this pass puts both devices' tables in, on the server DATAPHOR_TEST_PGSQL names. Lower case because
		/// PostgreSQL folds an unquoted identifier to lower case, and a database named in mixed case has to be quoted
		/// everywhere afterwards.
		/// </summary>
		private const string DatabaseName = "dataphordevicecoverage";

		/// <summary>
		/// The library folders the server carries. MSSQLDevice is here although no SQL Server is involved: the corpus
		/// library's descriptor requires it, and registering a library registers its requisites, so its folder has to be
		/// present or the corpus library cannot be registered at all.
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

		// NOTE: the roll-up counts below are written out in three places that have to move together - this paragraph,
		// AGENTS.md's PGSQL bullet, and docs/users-guide/dataphor-service.md - one per audience, and the review of
		// bug-pgsql-device-operator-coverage-failures found the user's guide copy had drifted by three checks. Each copy
		// carries the date it was measured, which is the only thing keeping a stale one honest. If a fourth copy ever
		// wants writing, give the partition one owner and have the others point at it instead.
		/// <summary>
		/// The families of device-case failure this corpus still has against a PostgreSQL server, each with the ticket that
		/// owns it and a pattern the roll-up must contain. The same bargain a known-failure entry of the coverage manifest
		/// strikes: the corpus must fail, and fail in these ways, or the run fails - so a family that is fixed is reported
		/// rather than quietly matching nothing. A failure in a family nothing here records is not asserted; the last
		/// paragraph of the remarks says why.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured 2026-12-24 against PostgreSQL 16.2, on a trust-authentication cluster whose initdb locale is
		/// English_United States.1252: <b>936 cases apply - 210 of kind Type and 726 of kind Operator - 872 pass and 64
		/// fail (3 Type, 61 Operator)</b>, 41 of them with a pattern here and 23 without.
		/// </para>
		/// <para>
		/// It was 167 until bug-a-nested-transaction-is-not-reflected-at-the-database, and 104 of the 164 operator failures
		/// among them said nothing about their check. Each was a case whose BeforeScript calls the corpus's own NegativeTest
		/// helper, meaning "the server must refuse this statement". The server refused it, the whole transaction went with it,
		/// and the corpus's own enclosing commit then failed. A refused statement costs only itself now, so those checks report
		/// what they found: 103 of the 104 pass, and no check that passed before fails. The one left is 893,
		/// System.ToByte(System.String), whose text had never run to its end before: its drop statement drops a table the
		/// check has already dropped.
		/// </para>
		/// <para>
		/// <b>None of the 61 operator failures is a verdict on this device's translation.</b> Each was compared with what the
		/// engine answers for the expression rather than with the recorded expectation. <b>36 are on the corpus's own side</b>:
		/// 13 whose text cannot compile or names something that is not there, 893 among them, and 23 whose recorded
		/// expectation contradicts the engine. device-corpus-expectations-the-engine-contradicts owns the ruling on all 36.
		/// <b>22 are the question of whether a device owes the engine's answer</b>, which
		/// device-pushdown-comparison-and-order-semantics owns: 19 where a value outside a D4 type's range reaches PostgreSQL,
		/// which has no such range, and 3 where a comparison or an order is answered by the database's collation. The
		/// remaining 3 - 146, 148 and 717 - were device defects whose expectations are on the corpus's own side as well, so
		/// the tickets that corrected the device left the checks failing. That triage and this fixture's families are not the
		/// same partition and do not add to the same totals: a family here is one the run asserts a pattern for, and a failure
		/// without one reaches the reader through the roll-up instead.
		/// </para>
		/// <para>
		/// Nineteen of the checks that fail on the corpus's own side have a pattern below - fourteen of the first triage, the
		/// three whose device defect has been fixed and whose expectation is the corpus's as well, and 988 and 992, which
		/// joined them when the shared Boolean and Decimal renderings were corrected - every one of them
		/// pointed at device-corpus-expectations-the-engine-contradicts, which owns the ruling on them, rather than at a
		/// device ticket. Each was measured on 2026-12-11 with the device returning exactly what the engine returns for
		/// the same value, or with the check's own text failing to compile. Ten expect a refusal that neither the engine
		/// nor the device gives: SubString, Insert and Remove with an index or a length at the end of the string (509, 724, 725,
		/// 770, 772, 773) and ToInteger over a Decimal or a Money that has to be rounded (922, 923, 931, 932). Then 146
		/// and 148, two sequences of the same System.DateTime.ReadAsString operator with two different expectations, so
		/// no device can pass both; 798, which expects a twenty-four-hour 11:01:00 for Time(11,1,1); 996, which expects
		/// ToString(Money) to render -$1.00 as "-1.00" where the engine's own conversion is decimal.ToString("C") and
		/// gives "($1.00)"; 717, which expects NameFromGuid to give the underscored form of the Guid alone where the
		/// engine's own Schema.Object.NameFromGuid puts an Object_ prefix on every name it makes; 988, which expects
		/// ToString(Boolean) to render "True" and "False" where the engine's own BooleanToStringNode answers the
		/// lower-case D4 keywords; 992, which expects ToString(Decimal) to keep the eight decimal places its column stores
		/// where the engine drops the zeros; and 366 and 371, whose
		/// own insert statements call System.GroupName(String), an operator the engine does not have. Two device defects
		/// were in this group and have gone: bug-pgsql-device-renders-dates-and-amounts-as-wrong-text rewrote the five
		/// maps that rendered a date, a timestamp or an amount as text the engine does not render, and
		/// bug-pgsql-device-guid-maps-treat-a-uuid-as-text cast the six maps that crossed between a uuid and a character
		/// string with no cast at all. The third defect, System.CompareText, was not in this group - check 101's
		/// expectation agreed with the engine all along - and that check passes now.
		/// </para>
		/// <para>
		/// Of the 3 type failures, neither family is this device's translation: case 70 is a keyless table of Binary,
		/// which this device holds with a key of no columns and so with one row, so the engine refuses the corpus's second
		/// distinct value rather than the server refusing anything, and cases 1017 and 1018 are PostgreSQL comparing a
		/// character varying column by the database collation, which is case-sensitive, where the corpus expects D4's
		/// case-insensitive UserID.
		/// </para>
		/// <para>
		/// Two families that stood here have gone outright rather than being repointed, and nothing replaces their
		/// messages. The Time family was 8 type cases, 786 to 793, every one of them "operator does not exist: time
		/// without time zone &lt;&gt; timestamp without time zone": this device declared a D4 Time column as a PostgreSQL
		/// time and translated every operator over one against a timestamp on 1900-01-01, and
		/// bug-pgsql-device-time-is-timestamp rewrote those fifteen translations. The current-time family was two cases,
		/// "System.DateTime current time values were not retrieved properly" and its System.Date sibling, and
		/// bug-device-current-time-comes-from-the-database-clock stopped both SQL devices translating the three
		/// current-time operators to the database server's clock. Neither is in the roll-up above.
		/// </para>
		/// <para>
		/// Two cases an earlier measurement expected back did not come back: 706 and 707, "Next() returned an unexpected
		/// row", the ordering family of device-pushdown-comparison-and-order-semantics - the ticket that owns
		/// whether a comparison or an order pushed into a database server is promised to give the engine's answer. They
		/// pass on this cluster. They were measured against PostgreSQL 18.7 in a container, which is also where the UserID
		/// family below was first seen, so read the ordering family as server- or collation-dependent in the same way
		/// rather than as fixed.
		/// </para>
		/// <para>
		/// What is deliberately <em>not</em> asserted is the number of failures, or that every failure falls in a family
		/// here: 44 distinct messages were measured on 2026-12-11, several of them collation- or version-dependent, so a
		/// count pinned to one cluster would fail on the next server this matrix is measured against. The roll-up carries
		/// the counts and every failure line and is reported whole as a warning, so what a run found reaches the TRX
		/// whether or not a pattern here names it.
		/// </para>
		/// </remarks>
		private static readonly (string Ticket, Regex Pattern)[] KnownFailureFamilies =
		[
			(
				// Case 70, and the message is the engine's rather than the server's. The table is created now - a keyless
				// declaration infers its key over the columns the device can compare, and this device compares no Binary
				// column, so the key has no columns at all and the table holds exactly one row. The corpus's second,
				// distinct value is what that key then refuses. The table name is matched loosely because the library
				// qualifying it is the corpus library's, not this fixture's.
				"feat-let-a-sql-device-key-a-binary-column",
				new Regex(@"Violation of insert transition for constraint ""Key"" defined on table ""[^""]*ListBinaryTestTable""", RegexOptions.CultureInvariant)
			),
			(
				// Cases 1017 and 1018, and the mirror of the SQL Server half of the same ticket.
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"System\.UserID compared sensitively", RegexOptions.CultureInvariant)
			),
			(
				// 19 operator cases - 231, 462, 587 and the sixteen ToByte checks 866-869, 875-878, 888-891 and 895-898 -
				// where a value outside a D4 type's range reaches PostgreSQL, which has no such range: a D4 Byte is a
				// smallint there, so the cast or the arithmetic the device pushes answers 256 where the engine refuses it.
				// Matched without regard to case because the corpus writes both "failed to throw on positive overflow" and
				// "failed to throw on Negative Overflow".
				"device-pushdown-comparison-and-order-semantics",
				new Regex(@"failed to throw on (?:positive overflow|negative overflow|numbers outside of the range)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
			),
			(
				// 10 operator cases whose message is the same shape as the family above and whose owner is not: the corpus
				// expects a refusal that the engine does not give either, so the device is not the disagreement. They are
				// SubString, Insert and Remove with an index or a length at the end of the string (509, 724, 725, 770, 772,
				// 773) and ToInteger over a Decimal or a Money that has to be rounded (922, 923, 931, 932). Two entries
				// rather than one wider pattern, so that each half names the ticket that can actually resolve it.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"failed to throw on (?:index out of range|length out of range|Decimals unrepresentable|Moneys unrepresentable)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)
			),
			(
				// 3 operator cases - 146, 148 and 798 - whose recorded expectation is not what the engine renders; the
				// remarks above say what each expects and why the device may not be changed to match it.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"\.ReadAsString\([A-Za-z]+\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 996, of the same family and the one the pattern above cannot match - the corpus names a conversion
				// failure after the conversion rather than after an accessor.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Money\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 992, of the same family and newly failing here, as it is on the sibling fixture. The corpus records
				// "0.00000000", "1.00000000" and "128.00000000" for ToString(Decimal) - a decimal(28, 8) column's full stored
				// scale - where the engine's DecimalToStringNode answers "0", "1" and "128", that node being
				// decimal.ToString("0.#############################"). Both SQL devices rendered the column's scale until
				// bug-sql-devices-render-a-decimal-with-trailing-zeros, so this check used to pass against a device that did not
				// agree with the engine. That is what 717, 988, 996 and this one have in common: the corpus was recorded against a
				// device, so wherever a device disagreed with the engine about an operator, the corpus agrees with the device.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Decimal\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 988, of the same family and newly failing here: the corpus records "True" and "False" for
				// ToString(Boolean) where the engine's BooleanToStringNode answers the lower-case D4 keywords. The shared
				// SQLDevice.SQLBooleanToString class rendered the capitalised form on both SQL devices until
				// bug-mssql-device-renders-values-as-text-the-engine-does-not, so this check used to pass against a device
				// that did not agree with the engine. The sibling fixture carries the same pattern.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"ToString\(Boolean\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Case 717, of the same family: the corpus expects the underscored Guid without the Object_ prefix
				// Schema.Object.NameFromGuid puts on it, so correcting the map to the engine's answer
				// (bug-pgsql-device-guid-maps-treat-a-uuid-as-text) left this check failing on its own expectation. The
				// other two Guid checks that failed, 227 and 993, pass and have no pattern here.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"NameFromGuid\(Guid\) failed", RegexOptions.CultureInvariant)
			),
			(
				// Cases 366 and 371, of the same family: their own insert statements call System.GroupName(String), an
				// operator the engine does not have, so the checks cannot run at all. Pointed at the device corpus's own
				// ticket rather than at test-pre-3-1-scripts-policy, which ruled on the engine's coverage *scripts* and
				// says in as many words that the device corpus - rows of a table, not scripts - was not covered by it.
				"device-corpus-expectations-the-engine-contradicts",
				new Regex(@"Unable to resolve operator reference ""GroupName""", RegexOptions.CultureInvariant)
			)
		];

		/// <summary>
		/// The device-coverage corpus against a real PostgreSQL server, checked against the failure families recorded above.
		/// The roll-up is reported whole: it is the counts of what ran and one line per device case that failed, and that is
		/// the result of the run.
		/// </summary>
		/// <remarks>
		/// Three assertions come before the families - that every applicable case recorded something, and that both kinds
		/// of case apply - and <see cref="DeviceCoverageCorpus.AssertTheRecordedFailureFamilies"/> carries them, and why,
		/// for every fixture that drives the corpus.
		/// </remarks>
		[Test]
		public void TheDeviceCoverageCorpusRunsAgainstTheServer()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("run the device-coverage corpus against a PostgreSQL server"));

			DeviceCoverageCorpus.AssertTheRecordedFailureFamilies
			(
				DeviceCoverageCorpus.Run(_instance, DeviceUnderTestName),
				String.Format("PostgreSQL ({0})", _serverVersion),
				KnownFailureFamilies
			);
		}

		/// <summary>How many rows the corpus holds, how many of each kind are switched on, and what it is named after.</summary>
		/// <remarks>
		/// Checked in rather than counted, because InsertDeviceCase.d4 is the record of what the corpus asserts and a count
		/// that drifted silently would be a corpus someone had edited. 1,184 rows of which 1,062 are enabled; the 122
		/// disabled ones carry a leading Z in the source script's own naming and were switched off before this port.
		/// </remarks>
		private const int CorpusCaseCount = 1184;
		private const int EnabledTypeCaseCount = 252;
		private const int EnabledOperatorCaseCount = 810;

		/// <summary>
		/// An operator case of the corpus applies to this device exactly when the device maps that operator's own overload
		/// and the corpus's IdealDeviceOperators table marks it supported - no more and no fewer. This is the one piece of
		/// the harness no server can show is right: it decides what runs, so when it matches nothing it reports success
		/// over an empty set, which is what it did on every version until
		/// debt-the-device-corpus-loses-the-results-before-its-first-failure.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The corpus names an operator case after the operator's <em>unqualified-signature</em> form - OperatorName
		/// followed by Signature with each of "(", ")", ", " and "." turned into "_", so System.Time.ReadAsString(Time)
		/// is System.Time.ReadAsString_System_Time_ - and so does IdealDeviceOperators.Name. The engine's own
		/// Operators.Name is not that: it carries the operator's object id (System.Time.ReadAsString0000000256). The
		/// applicability query joined on that name and therefore matched no operator case at all, on any version, which
		/// cost both live device fixtures every operator case the corpus holds. It derives the corpus's spelling from
		/// Operators.OperatorName and Operators.Signature now.
		/// </para>
		/// <para>
		/// This case restates that rule in C# and compares the two sets, in both directions, rather than asserting a
		/// number. The number is a function of this device's operator maps and moves whenever the device maps one more
		/// operator; the rule does not. Asserted both ways deliberately: a query that matched nothing would fail the
		/// "every mapped operator has its case" half, and the looser join on Operators.OperatorName - which also produces
		/// a plausible-looking set - 758 cases against this device, 32 of them for overloads the device does not map, as
		/// measured while this fix was written - fails the "every applicable case is a mapped overload" half.
		/// </para>
		/// <para>
		/// In a live fixture rather than in a D4 script that needs no server, which would be cheaper and would run in CI:
		/// the corpus library cannot be registered without a SQL device. Registering it runs DataTypesMSSQL.d4, which
		/// alters the library's own default device to add three storage-length type maps, and a memory device answers that
		/// with "Unable to determine a default scalar type map for scalar type TestFramework.D4Expression" (measured
		/// 2026-12-10). So the corpus's own tables need a database server before any of it can be read, and this is where
		/// the server is. One fixture rather than both: the rule is the corpus's, not a device's.
		/// </para>
		/// </remarks>
		[Test]
		public void AnOperatorCaseAppliesWhereTheDeviceMapsThatOverload()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("read which device cases the corpus decides apply to a device"));

			// Its own statement, so that the rows are committed and this case does not depend on another having run.
			_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\nPrepareApplicableDeviceCases(ObjectName('{1}'));\r\n", CorpusLibraryName, DeviceUnderTestName));

			Dictionary<int, string> enabledOperatorCases = new Dictionary<int, string>();
			int cases = 0;
			int enabledTypeCases = 0;
			DeviceCoverageCorpus.ReadRows
			(
				_instance,
				"DeviceCase over { ID, Name, Type, Enabled }",
				row =>
				{
					cases++;
					if (!Convert.ToBoolean(row["Enabled"]))
						return;
					if (Convert.ToString(row["Type"]) == "Type")
						enabledTypeCases++;
					else if (Convert.ToString(row["Type"]) == "Operator")
						enabledOperatorCases.Add(Convert.ToInt32(row["ID"]), Convert.ToString(row["Name"]));
				}
			);
			Assert.That(cases, Is.EqualTo(CorpusCaseCount), "the corpus does not hold the number of cases it is recorded as holding.");
			Assert.That(enabledTypeCases, Is.EqualTo(EnabledTypeCaseCount), "the corpus does not hold the number of switched-on Type cases it is recorded as holding.");
			Assert.That(enabledOperatorCases.Count, Is.EqualTo(EnabledOperatorCaseCount), "the corpus does not hold the number of switched-on Operator cases it is recorded as holding.");

			HashSet<string> mapped = new HashSet<string>();
			DeviceCoverageCorpus.ReadRows
			(
				_instance,
				String.Format
				(
					"(DeviceOperators where Device_Name = ObjectName('{0}') over {{ Operator_Name }})"
						+ " join (Operators over {{ Name, OperatorName, Signature }} rename {{ Name Operator_Name }})"
						+ " over {{ OperatorName, Signature }}",
					DeviceUnderTestName
				),
				row => mapped.Add(CorpusOperatorName(Convert.ToString(row["OperatorName"]), Convert.ToString(row["Signature"])))
			);
			Assert.That(mapped, Is.Not.Empty, "this device maps no operator at all, so there is nothing for an operator case to apply to.");

			HashSet<string> idealSupported = new HashSet<string>();
			DeviceCoverageCorpus.ReadRows
			(
				_instance,
				"IdealDeviceOperators where IsSupported over { Name }",
				row => idealSupported.Add(Convert.ToString(row["Name"]))
			);

			List<int> expected = new List<int>();
			foreach (KeyValuePair<int, string> operatorCase in enabledOperatorCases)
				if (mapped.Contains(operatorCase.Value) && idealSupported.Contains(operatorCase.Value))
					expected.Add(operatorCase.Key);
			expected.Sort();

			// Before the comparison, because the two sides derive the corpus's spelling of an operator the same way - one in
			// D4 and one in CorpusOperatorName below - and a derivation wrong in both would leave both sets empty, which
			// compares equal. This is what says the rule has something to decide.
			Assert.That(expected, Is.Not.Empty, "no switched-on operator case of the corpus names an overload this device maps and the ideal table marks supported, so the comparison below would hold over two empty sets.");

			List<int> applicable = new List<int>();
			DeviceCoverageCorpus.ReadRows
			(
				_instance,
				String.Format("ApplicableDeviceCases where DeviceName = ObjectName('{0}') and Type = 'Operator' over {{ ID }}", DeviceUnderTestName),
				row => applicable.Add(Convert.ToInt32(row["ID"]))
			);
			applicable.Sort();

			TestContext.Out.WriteLine("{0} operator overloads mapped; {1} switched-on corpus cases name one of them and are supported by the ideal table.", mapped.Count, expected.Count);
			Assert.That
			(
				applicable, Is.EqualTo(expected),
				"the operator cases the corpus decided apply to this device are not the cases for the operator overloads it maps."
			);
		}

		/// <summary>
		/// The corpus's own spelling of an operator: its name followed by its signature with each of "(", ")", ", " and
		/// "." turned into "_". The same derivation the applicability query makes in D4, restated here so that the two can
		/// be compared - see the case above for why that is worth doing.
		/// </summary>
		private static string CorpusOperatorName(string operatorName, string signature)
		{
			return operatorName + signature.Replace("(", "_").Replace(")", "_").Replace(", ", "_").Replace(".", "_");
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
		/// asserted is the device's own round trip and not the comparison of this type: the device maps that (SQLDevice.iEqual
		/// over SQLDevice.MSSQLBinary, in this device library's SystemCatalog.d4) and so evaluates it in the database, over the
		/// value the column holds rather than over the value that was written - the same value here, this device's column
		/// being plain bytea and so not padded the way the SQL Server sibling's fixed-length column is. The table is dropped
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

		/// <summary>The value both inserts of the copied-key case write - the same row twice, which is the whole case.</summary>
		private const string CopiedKeyValue = "AAEC";

		/// <summary>The table the copied-key case creates by copying, qualified: Evaluate runs on a session with no default library.</summary>
		private const string CopiedKeyCopyTableName = DeviceLibraryName + ".CopiedKeyCopy";

		/// <summary>
		/// A table created by copying an expression is held to its key by the engine even where the database can hold no index
		/// for that key. A table of nothing but picture columns is identified by no columns at all in a SQL device - the device
		/// cannot compare the type - which makes it a table of exactly one row, and <c>SQLDevice.TranslateCreateTable</c> builds
		/// a unique index only for a key that has columns. The declared form of such a table was held to one row by a constraint
		/// the engine compiled; the copied form was held by nothing, so a second identical row went into the database and the
		/// table's own definition became false of its data (bug-a-copied-key-is-enforced-only-by-the-storage).
		/// </summary>
		/// <remarks>
		/// <para>
		/// Here rather than in the server-free corpus because the corpus cannot witness the storage half: the recorder answers a
		/// key check with a fixed answer, so <see cref="DeviceTranslationGoldenTests"/> can pin that the engine asks the question
		/// (its <c>DuplicateRowAgainstNarrowedKey</c> case) but not that a real database accepts the second row when it does not.
		/// Measured by hand against PostgreSQL 16 on 2026-12-12 before the fix, with exactly these statements: both inserts
		/// reported success, <c>Count</c> answered 2, and <c>pg_indexes</c> for the schema held no row - no index on either table.
		/// </para>
		/// <para>
		/// The error code rather than the message, because a key of no columns has no column to name and so gets no custom
		/// message: what it raises is the generic insert-transition violation, the same code
		/// <see cref="DeviceTranslationGoldenTests"/> pins for the same shape. The count afterwards is read back through the
		/// device, so it is the database's answer rather than the engine's bookkeeping. The tables are dropped again, because
		/// this fixture's database is emptied only at the start of a run.
		/// </para>
		/// </remarks>
		[Test]
		public void ACopiedKeyOfNoColumnsStillHoldsTheTableToOneRow()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("hold a table copied from a query to one row on a PostgreSQL device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table CopiedKeySource in {1} {{ P : Binary }};\r\n" +
						"create table CopiedKeyCopy in {1} from (CopiedKeySource);\r\n" +
						"insert row {{ Binary(\"{2}\") P }} into CopiedKeyCopy;\r\n",
					DeviceLibraryName,
					DeviceUnderTestName,
					CopiedKeyValue
				)
			);
			try
			{
				Exception refusal = null;
				try
				{
					_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ninsert row {{ Binary(\"{1}\") P }} into CopiedKeyCopy;\r\n", DeviceLibraryName, CopiedKeyValue));
				}
				catch (Exception exception)
				{
					refusal = exception;
				}

				Assert.That(refusal, Is.Not.Null, "a second identical row was accepted into a table that can hold only one.");
				Assert.That
				(
					InProcessTestFixture.FindError(refusal, (int)Runtime.RuntimeException.Codes.InsertConstraintViolation),
					Is.Not.Null,
					"the second row was not refused by the key constraint the engine compiles for the copied key: " + FrontendFixture.FlattenMessages(refusal)
				);
				Assert.That(_instance.Evaluate(String.Format("Count({0})", CopiedKeyCopyTableName)), Is.EqualTo(1), "the database does not hold exactly one row for the copied table.");
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table CopiedKeyCopy;\r\ndrop table CopiedKeySource;\r\n", DeviceLibraryName));
			}
		}

		/// <summary>The amount the Money case below writes: three decimal places, which PostgreSQL's money cannot hold.</summary>
		private const string MoneyValue = "0.128";

		/// <summary>The table the Money case creates, qualified: Evaluate runs on a session with no default library.</summary>
		private const string MoneyColumnTableName = DeviceLibraryName + ".MoneyColumnTest";

		/// <summary>
		/// A D4 <c>Money</c> value with more than two decimal places survives being stored on the device and read back. It
		/// did not: the device declared the column PostgreSQL's <c>money</c>, which holds exactly two decimal places, and
		/// bound the value as an <c>NpgsqlDbType.Money</c> parameter, which the driver rounds to two - so <c>$0.128</c> was
		/// stored as <c>$0.13</c> and the rounded amount was what every later read returned, with nothing reported
		/// (bug-pgsql-device-money-loses-precision). The column and the parameter are both <c>decimal(28, 8)</c> now.
		/// </summary>
		/// <remarks>
		/// A case in C# rather than one in the corpus because the corpus cannot see this loss. Its own System.Money case
		/// writes exactly this value into a table on the device and raises unless the value read back equals the same literal,
		/// and it passed at HEAD with $0.13 in the column: that comparison is pushed into the server, where both sides were
		/// the column's type, so the literal was rounded by the same cast that rounded the column and $0.13 = $0.13. Only
		/// pulling the value into the engine shows an asymmetric loss, which is what Evaluate does here - the route the
		/// byte-array case above takes for the same reason. The table is dropped again, because this fixture's database is
		/// emptied only at the start of a run.
		/// </remarks>
		[Test]
		public void TheDeviceRoundTripsAMoneyValueWithThreeDecimalPlaces()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("write and read a Money value with three decimal places on a PostgreSQL device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table MoneyColumnTest in {1} {{ ID : Integer, Amount : Money, key {{ ID }} }};\r\n" +
						"insert table {{ row {{ 1 ID, ${2} Amount }} }} into MoneyColumnTest;\r\n",
					DeviceLibraryName,
					DeviceUnderTestName,
					MoneyValue
				)
			);
			try
			{
				Assert.That
				(
					_instance.Evaluate(String.Format("{0}[1 by {{ ID }}].Amount", MoneyColumnTableName)),
					Is.EqualTo(Decimal.Parse(MoneyValue, CultureInfo.InvariantCulture)),
					"the amount read back from the Money column is not the one that was written."
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table MoneyColumnTest;\r\n", DeviceLibraryName));
			}
		}

		/// <summary>The table the rendering case below writes, on the device under test.</summary>
		private const string RenderingTableName = "RenderingColumnTest";

		/// <summary>
		/// The rows the rendering case writes, each value as the D4 selector that makes it. Between them they carry every
		/// boundary the eight maps have: the midnight and the noon hour in both a Time and a DateTime, where a twelve-hour
		/// clock has no hour 0 and where the SQL Server device's hand-built arms were wrong
		/// (bug-mssql-device-time-renders-as-wrong-text); a year below 1000, which .NET's "yyyy" pads to four digits; a
		/// two-digit month and day; an amount with three decimal places, which has to round to two; a negative amount; and
		/// an amount over a thousand, where the display conversion groups the digits and the canonical one does not. The
		/// five quantities are the five cases the Decimal maps have, one to a row: a whole number (1), a value with fewer
		/// decimal places than the column holds (1000.5), a negative value (-0.5), zero, and a value at the column's full
		/// scale (0.00000001). Each quantity is written as a literal carrying the column's own eight decimal places on
		/// purpose: ReadAsString renders the scale of the value it is handed, so a literal written 1.0 would make the engine
		/// answer "1.0" where the column answers "1.00000000", and the case would report a disagreement that is not one.
		/// </summary>
		private static readonly (int Id, string Calendar, string Clock, string Stamp, string Amount, string Quantity, string Flag)[] RenderingRows =
		[
			(1, "Date(2004, 2, 4)", "Time(11, 1, 1)", "DateTime(2004, 2, 4, 11, 1, 1)", "$98.60", "1.00000000", "true"),
			(2, "Date(2004, 12, 25)", "Time(0, 0, 45)", "DateTime(2026, 3, 4, 0, 0, 45)", "$0.01", "1000.50000000", "false"),
			(3, "Date(1978, 9, 15)", "Time(12, 0, 45)", "DateTime(1978, 9, 15, 12, 0, 45)", "-$1.00", "-0.50000000", "true"),
			(4, "Date(999, 1, 1)", "Time(23, 59, 59)", "DateTime(999, 1, 1, 0, 0, 0)", "$0.128", "0.00000000", "false"),
			(5, "Date(2026, 3, 4)", "Time(14, 30, 45)", "DateTime(2004, 2, 4, 23, 59, 59)", "$1000.50", "0.00000001", "true")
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
		/// Query.Extend.Time case of <see cref="PGSQLDeviceTranslationGoldenTests"/> pins that this device does push all
		/// eleven of these maps into the server for these six column types, and this case pins that what it pushes says
		/// what the engine says. Without the golden, a device that quietly left a rendering to the engine would pass here
		/// against itself.
		/// </para>
		/// <para>
		/// Why in C# when the corpus has cases over these operators: several of the corpus's own recorded expectations over
		/// them disagree with the engine, and two disagree with each other - checks 146 and 148 are the same
		/// System.DateTime.ReadAsString sequence with two different expectations, so no device can pass both - and a
		/// recorded expectation may not be edited to settle that; device-corpus-expectations-the-engine-contradicts owns
		/// the ruling. Asking the engine for the expectation needs no ruling. Like every rendering check in this suite it
		/// reads the engine in the culture the process runs in, and the device's SQL spells the en-US ordering and the
		/// English AM and PM, so the two agree only while that is the culture; the maps carry a note saying so. The sibling
		/// of <see cref="LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns"/>, which covers the same eleven
		/// maps over its own rows - that device holds a Date and a DateTime in a column whose range begins at 1753, so it has no
		/// row for a year below 1000.
		/// </para>
		/// </remarks>
		// NOTE: this case and its sibling in LiveDeviceTest are the same loop over different rows and column lists. The
		// probe itself is shared (DeviceMapComparison.CompareWithTheEngine); the loop around it is not, because the two
		// fixtures' rows and column lists differ in what each server accepts and each device maps, and a shared loop would
		// have to be handed both anyway. This was the duplication the Money arm of
		// bug-mssql-device-renders-values-as-text-the-engine-does-not was told to pay for, and that is what it paid.
		[Test]
		public void EveryRenderingMapReturnsTheTextTheEngineReturns()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("read a Date, a Time, a DateTime, a Money, a Decimal and a Boolean back as text through a PostgreSQL device"));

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
		/// The reproduction of bug-pgsql-device-guid-maps-treat-a-uuid-as-text. A Guid is a PostgreSQL <c>uuid</c> on this
		/// device, PostgreSQL casts neither way between a uuid and a character string, and all six maps were written for
		/// the shared SQLDevice type, which holds a Guid as <c>char(36)</c> and so has no such boundary. So the rendering
		/// maps handed the uuid where text was expected - <c>ReadValue</c> gave the engine a Guid for a plan column of
		/// String, and <c>ToString</c> and <c>NameFromGuid</c> asked the server for <c>lower(uuid)</c>, which is not a
		/// function - and the three selectors handed text where the uuid was expected, which the server refuses with
		/// <em>operator does not exist: uuid = character varying</em> the moment the value is compared. Each map casts now.
		/// </para>
		/// <para>
		/// The values, the table and the probe itself are <see cref="DeviceGuidMapProbe"/>, shared with the sibling in
		/// <see cref="LiveDeviceTest"/>; that is where the reason the expectations are read from the engine rather than
		/// written in C# is recorded, and why the selector half is probed through a restriction rather than a projection -
		/// an uncast character column survived being read back as a Guid, because PostgreSQLGuid.ToScalar converts a
		/// string, so those three maps were only wrong where the uuid type itself had to be used. Each probe is caught
		/// rather than left to raise, so one statement the server refuses still reports every other map;
		/// <see cref="TestServerInstance.Evaluate"/> gives each probe its own session and process, so a device transaction
		/// rolled back by one does not reach the next.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryGuidMapAnswersWhatTheEngineAnswers()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("read a Guid back as text, and make one from text, through a PostgreSQL device"));

			Assert.That
			(
				DeviceGuidMapProbe.Disagreements(_instance, DeviceLibraryName, DeviceUnderTestName),
				Is.Empty,
				"a Guid map did not answer what the engine answers for the same value"
			);
		}

		/// <summary>The table the character-counting case below writes, on the device under test.</summary>
		private const string CharacterCountTableName = "CharacterCountTest";

		/// <summary>
		/// Its one text column: a plain D4 String, which this device declares as a character varying of the default
		/// Storage.Length. One column and not two, which is where this case differs from its SQL Server sibling: PostgreSQL
		/// compares text and character varying without padding either side with blanks, so there is nothing for a second
		/// column type to tell apart here. The one column type that would behave differently is a char(n) asked for by name
		/// with Storage.NativeDomainName, and it is deliberately not here - char(n) is blank-padded, so a column of it
		/// cannot hold the trailing blank rows 6 and 9 are about, and the comparison below would be between the engine's
		/// answer about a value and the device's answer about a different one.
		/// </summary>
		private const string CharacterCountColumnName = "S";

		/// <summary>
		/// The values the character-counting case writes, each as the D4 String literal that selects it, with the second
		/// operand each operator gets for that value.
		/// </summary>
		/// <remarks>
		/// The eleven rows of <see cref="LiveDeviceTest.CharacterCountRows"/>, which the SQL Server sibling asks the same
		/// operators of, and a twelfth of this fixture's own; four of them are this case's reproductions and the other
		/// seven are the family's ordinary cases,
		/// which is what makes it a guard over Length, the pads, LastIndexOf and LastPos rather than a two-operator
		/// reproduction. Row 4 is the empty value with an empty pattern and row 11 an empty pattern against a value that is
		/// not empty - both answered false on this device where the engine answers true. Row 8's suffix also occurs at its
		/// start, which is what no arithmetic over a found position can answer, position reporting the first occurrence.
		/// Row 9's pattern is the value plus a trailing blank, and it is here for a different reason than in the sibling:
		/// there it is T-SQL's blank-padded comparison, which PostgreSQL does not do, and here it is a pattern one
		/// character longer than the value, which made the old EndsWith's right-hand side 0 and so made it answer true for
		/// any such pattern, found or not. The rest carry a value padded wider than its own length (every row), an
		/// underscore, which is a wildcard to a pattern match and not to these maps (3), a trailing blank and a pattern
		/// that is nothing but a blank (6), characters outside Latin-1 (7, which the UTF-8 database holds in the one column
		/// like any other value) and a blank in the middle (10).
		/// </remarks>
		// NOTE: the first eleven of these rows are, today, the same eleven values as LiveDeviceTest.CharacterCountRows -
		// as is the absent twelfth - so the NOTE on
		// EveryRenderingMapReturnsTheTextTheEngineReturns above - that two fixtures keep their own rows because the two
		// servers accept different values - does not yet argue for the duplication here. It is kept rather than shared
		// because the reasons each row is here differ per server: row 9 is a blank-padded comparison in the sibling and a
		// pattern one character longer than the value here.
		// bug-a-device-text-position-outside-the-value-answers-wrongly has landed, and it is what this NOTE used to expect
		// to grow the list: it added SubString, Insert and Remove to CharacterCountExpressions below and needed no row of
		// its own, row 1 reaching every out-of-range arm and row 4, the empty value, reaching the appending Insert by a
		// second path. So the condition this NOTE set is settled, and not by sharing: the two lists are the same eleven
		// values but not the same list, the sibling's rows carrying a sixth NeedsUnicode field for the single-byte column
		// that fixture holds and this one has no use for. Should a third copy ever be wanted, share the values rather than
		// the tuple.
		private static readonly (int Id, string Value, string Suffix, string Prefix, string Needle)[] CharacterCountRows =
		[
			(1, "Alphora", "ora", "Alp", "pho"),
			(2, "I am your father", "father", "I am", "your"),
			(3, "A_B", "_B", "A_", "_"),
			(4, "", "", "", ""),
			(5, "Four", "Four", "Four", "Four"),
			(6, "ab ", " ", "a", "b"),
			(7, "中文 é", "é", "中", "文"),
			(8, "abcabc", "abc", "abc", "bc"),
			(9, "ab", "ab ", "ab ", "ab "),
			(10, "a b", " b", "a ", " "),
			(11, "xyz", "", "", ""),
			// Row 12 is the absent value, and the one row whose Value is null rather than a piece of text: it writes
			// nothing at all into the column (see CharacterCountValueLiteral) and asks every expression of it, so each
			// map is read over an argument the engine answers nil for. It is the operator half of
			// bug-a-device-boolean-map-answers-false-over-a-nil-value: all eleven of this device's maps that answer 1 or 0
			// of their own used to answer D4 false here, because an unknown SQL condition falls to the else of the
			// `case when ... then 1 else 0 end` each of them is written as. Of the expressions below, EndsWith and
			// StartsWith are the two in that set; the rest ride along because an absent argument is a thing every map
			// should answer nothing for, and reading them all over one row is free. Its pattern arguments are row 1's, so
			// that LastIndexOf and LastPos are asked as well.
			(12, null, "ora", "Alp", "pho")
		];

		/// <summary>
		/// Every expression the character-counting case asks of one value, as a format string whose {0} is either the column
		/// name - which makes it the device's answer - or the value written as a literal, which makes it the engine's.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The maps whose translation measures a value rather than only the two this case was added for, and the set is
		/// exactly what the Query.Extend.OperatorTranslation golden of <see cref="PGSQLDeviceTranslationGoldenTests"/> pins
		/// as pushed into the server for this device. The two pad widths are deliberate: 10 is wider than every value here
		/// and so reaches the padding arm, and 2 is narrower than most and so reaches the arm that returns the value
		/// unchanged.
		/// </para>
		/// <para>
		/// LastIndexOf and LastPos are asked of every row but the two whose pattern is empty, which the comment in the
		/// body explains. IndexOf and Pos are not here at all: this device maps neither - both lines are commented out in its own
		/// SystemCatalog.d4 - so asking for one would make the engine answer both sides of the comparison and the case
		/// would record a pass that says nothing about the device.
		/// </para>
		/// <para>
		/// SubString, Insert and Remove were left out while they had a defect of their own - the engine pulls the position a
		/// caller gives a string operator back inside the value before using it, so a position below zero means the start and
		/// one past the end means the end, and these maps handed it to the server untouched. They are here now, that defect
		/// being fixed (bug-a-device-text-position-outside-the-value-answers-wrongly), in the four out-of-range shapes the
		/// sibling also asks: a negative position into each of the three, and the appending
		/// <c>Insert({0}, Length({0}), "XY")</c>, which is how D4 says "put this on the end" and which needs no unusual
		/// input. A negative position made this device's Insert and Remove ask substring() for a negative length, which
		/// PostgreSQL refuses outright and which reaches the engine as a transaction failure on the device, so two of the
		/// four failed the query rather than answering wrongly.
		/// </para>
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
			yield return "SubString({0}, -1, 3)";
			yield return "Insert({0}, Length({0}), \"XY\")";
			yield return "Insert({0}, -1, \"XY\")";
			yield return "Remove({0}, -1, 1)";

			// LastIndexOf and LastPos are left out where the pattern is empty, and only there, for the reason the sibling
			// leaves IndexOf and Pos out at the same point: the engine answers -1 for an empty pattern deliberately
			// (StringUtility in src/engine/DAE/Runtime.Instructions/StringNodes.cs guards every one of these operators with
			// searchFor == String.Empty ? -1), this device answers the position PostgreSQL's own position() implies - 0 over
			// an empty value and the value's length over a longer one, measured - and which of the two is the specification
			// is the ruling tickets/blocked/device-corpus-expectations-the-engine-contradicts asks for, the corpus having
			// recorded the device's answer for the same question about Pos in its check 722. This case reads every other
			// expectation from the engine at run time, so covering the empty pattern here would decide that ruling by
			// accident; the measurement is an appended arm of that ticket. The three defects this case was added for are
			// wrong whichever way it goes, and rows 4 and 11 still reach them through EndsWith and StartsWith above.
			if (needle.Length > 0)
			{
				yield return String.Format("LastIndexOf({{0}}, \"{0}\")", needle);
				yield return String.Format("LastPos(\"{0}\", {{0}})", needle);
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

		/// <summary>Creates the character-counting table, one nilable String column, and writes the rows.</summary>
		private static string CharacterCountTableCreation()
		{
			var rows = new List<string>();
			foreach (var row in CharacterCountRows)
				rows.Add(String.Format("row {{ {0} ID, {1} {2} }}", row.Id, CharacterCountValueLiteral(row.Value), CharacterCountColumnName));
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, {3} : String {{ nil }}, key {{ ID }} }};\r\n" +
						"insert table {{ {4} }} into {1};\r\n",
					DeviceLibraryName,
					CharacterCountTableName,
					DeviceUnderTestName,
					CharacterCountColumnName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Every map whose answer is measured off a value returns, from the server, what the engine returns for the same
		/// value: Length, the four PadLeft and PadRight signatures, EndsWith, StartsWith, LastIndexOf and LastPos.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of bug-pgsql-device-prefix-and-suffix-tests-answer-wrongly. Both of this device's prefix and
		/// suffix tests did arithmetic over the position at which the pattern was found, and that answered wrongly three
		/// ways: a guard on the pattern's length made an empty pattern false where every piece of text begins and ends with
		/// nothing (rows 4 and 11); position reports the *first* occurrence, so an EndsWith written that way said false for
		/// "abcabc" ending with "abc" (row 8); and position answers 0 for a pattern it does not find, which the old
		/// right-hand side also was exactly when the pattern was one character longer than the value, so EndsWith answered
		/// true for any such pattern, found or not (row 9). Each is a prefix or a suffix test now.
		/// </para>
		/// <para>
		/// It asserts nothing of its own about what the answers should be, so it is not a second oracle beside the
		/// device-coverage corpus (decision D2): each expectation is read from the engine at run time by applying the same
		/// operator to the same value written as a literal, which a literal makes the engine evaluate. The corpus does
		/// cover these two operators - checks 195 and 196 over EndsWith and 749 and 750 over StartsWith - but a recorded
		/// expectation may not be edited, and none of the four uses an empty pattern, a repeated pattern or a pattern one
		/// character longer than the value, so all four passed over the wrong maps.
		/// </para>
		/// <para>
		/// It takes the golden corpus to make this sound, and the pair is the guard rather than either half: the
		/// Query.Extend.OperatorTranslation case of <see cref="PGSQLDeviceTranslationGoldenTests"/> pins that this device
		/// really does push all of these into the server, and this case pins that what it pushes answers what the engine
		/// answers. Without the golden, a device that quietly left one of them to the engine would pass here against
		/// itself.
		/// </para>
		/// <para>
		/// One column rather than the two of <see cref="LiveDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns"/>,
		/// for the reason <see cref="CharacterCountColumnName"/> gives. The nil row (12) is here now: every
		/// boolean-returning map on both SQL devices used to answer D4 false where an argument is nil and the engine
		/// answers nil, which this case recorded as an exclusion while
		/// bug-a-device-boolean-map-answers-false-over-a-nil-value owned it, and which that ticket closed. Whether a
		/// comparison this device pushes into the server owes the engine's answer about *case* is a third question, and
		/// not this case's either: the three defects above are wrong under every collation, and the ruling is
		/// tickets/blocked/device-pushdown-comparison-and-order-semantics.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryCharacterCountingMapReturnsWhatTheEngineReturns()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("measure a value, and test what it starts and ends with, through a PostgreSQL device"));

			_instance.ExecuteScript(CharacterCountTableCreation());
			try
			{
				var disagreements = new List<string>();
				foreach (var row in CharacterCountRows)
					foreach (string expression in CharacterCountExpressions(row.Suffix, row.Prefix, row.Needle))
					{
						string throughTheEngine = String.Format(expression, CharacterCountValueLiteral(row.Value));
						DeviceMapComparison.CompareWithTheEngine
						(
							_instance,
							disagreements,
							String.Format("{0} over row {1}", throughTheEngine, row.Id),
							String.Format
							(
								"({0}.{1} add {{ {2} Computed }})[{3} by {{ ID }}].Computed",
								DeviceLibraryName,
								CharacterCountTableName,
								String.Format(expression, CharacterCountColumnName),
								row.Id
							),
							throughTheEngine,
							// Row 12's value is absent, so every one of these answers nil on both sides.
							allowNil: true
						);
					}
				Assert.That
				(
					disagreements,
					Is.Empty,
					"a map that measures a value returned something the engine does not return for the same value"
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
		/// case of <see cref="PGSQLDeviceTranslationGoldenTests"/> pins that the restriction really is pushed into the
		/// server, and this case pins that what is pushed finds what the engine finds. Without the golden, a device that
		/// quietly left the restriction to the engine would pass here against itself.
		/// </para>
		/// </remarks>
		[Test]
		public void ARestrictionOverANilableBooleanColumnFindsWhatTheEngineFinds()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("restrict on a nilable Boolean column through a PostgreSQL device"));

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

		/// <summary>The PostgreSQL device's shipped catalog script, repository-relative: where the maps the case below derives its own set from are written.</summary>
		private const string CatalogScriptPath = "libraries/PGSQLDevice/Source/SystemCatalog.d4";

		/// <summary>
		/// Every operator this device answers with a piece of SQL computing 1 or 0 answers, about a value the server holds
		/// as null, what the engine answers about the same absent value - asked of every such map the device's own catalog
		/// script carries, in each of its operand positions.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The net itself is <see cref="DeviceNilTruthMapProbe"/>, shared with the sibling case in
		/// <see cref="LiveDeviceTest"/>; that is where the derivation is described, and where the reasons are kept - why
		/// the set is read out of the shipped script rather than listed in C#, why the declared result type and not the
		/// shape of the SQL decides what is truth-valued, and why Diagnostics.IsSupported is what makes two nils agreement
		/// rather than the engine quietly answering both sides.
		/// </para>
		/// <para>
		/// One of this device's maps was a defect when the net was first run:
		/// System.Compatible(System.VersionNumber, System.VersionNumber) answered D4 <em>false</em> about an absent
		/// version, its comparison being wrapped in a <c>then 1 else 0 end</c> with no null arm - the same hole
		/// bug-a-device-boolean-map-answers-false-over-a-nil-value closed in eleven of this device's maps, in a
		/// VersionNumber operator two hundred lines away from the string ones. It carries a null arm in front of the
		/// existing text now and nothing else about it was touched: the version comparison's wildcard handling is D4
		/// operator semantics and does not move without a ticket of its own. This device's
		/// System.ToBoolean(System.String), which was the other defect on the SQL Server side, was already guarded here -
		/// which is why the two scripts' fixes are not symmetric.
		/// </para>
		/// <para>
		/// So this is the reproduction of that fix as well as the net under the eleven already guarded, of which only
		/// StartsWith and EndsWith were asked about an absent value by anything before - row 12 of
		/// <see cref="EveryCharacterCountingMapReturnsWhatTheEngineReturns"/> above, the device-coverage corpus asking
		/// none of them over a nil.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryTruthValuedMapAnswersWhatTheEngineAnswersAboutAnAbsentValue()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("ask every map that answers true or false about an absent value, through a PostgreSQL device"));

			Assert.That
			(
				DeviceNilTruthMapProbe.Disagreements(_instance, DeviceLibraryName, DeviceUnderTestName, CatalogScriptPath),
				Is.Empty,
				"a map that answers true or false did not answer what the engine answers about an absent value"
			);
		}

		/// <summary>The table the case-folding case below writes, on the device under test.</summary>
		private const string CompareTextTableName = "CompareTextTest";

		/// <summary>
		/// A <c>CompareText</c> this device evaluates says that two spellings differing only in case are the same text,
		/// which is what the engine says for the same pair.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of the <c>CompareText</c> half of bug-pgsql-device-operator-coverage-failures. D4 has two text
		/// comparisons: iCompare and its relatives are ordinal and case-sensitive, and CompareText is ordinal <em>ignoring
		/// case</em> - Globalization.d4 in TestFramework.Coverage.Scripts states that rule and pins it on the engine. This
		/// device mapped CompareText onto SQLDevice.SQLCompare, the plain comparison the database answers with its own
		/// collation, so a CompareText the device evaluated answered -1 for "Alphora" against "ALPHORA" where the engine
		/// answers 0. The map folds both sides with <c>lower()</c> now, which is also what flips the corpus's check 101.
		/// </para>
		/// <para>
		/// One pair, because one behaviour is at stake: whether the comparison the device pushes folds case. What is
		/// deliberately not pinned here is the magnitude - the engine returns the character difference, so
		/// CompareText("Dataphor", "Alphora") is 3 on the engine and 1 through a device that normalises the sign, and the
		/// corpus's check 101 records the sign - as does the shipped reference page for the operator,
		/// docs/reference/system-library/operators/System.CompareText.md, which documents the result as -1, 0 or 1, so the
		/// corpus is not the only witness against the engine here. Settling that is the engine's business, and
		/// device-pushdown-comparison-and-order-semantics owns whether a device owes the engine's answer at all. A pair
		/// differing only in case is the one comparison where no collation and no sign convention can excuse a difference.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceComparesTextIgnoringCase()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("compare text ignoring case through a PostgreSQL device"));

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, S1 : String, S2 : String, key {{ ID }} }};\r\n" +
						"insert table {{ row {{ 1 ID, \"Alphora\" S1, \"ALPHORA\" S2 }} }} into {1};\r\n",
					DeviceLibraryName,
					CompareTextTableName,
					DeviceUnderTestName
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

		/// <summary>The table the transaction-failure case below creates, qualified: Evaluate runs on a session with no default library.</summary>
		private const string TransactionFailureTableName = DeviceLibraryName + ".TransactionFailureTest";

		/// <summary>
		/// A statement the PostgreSQL server rejects, sent straight to the device under test. Deterministic, and it names
		/// nothing else's bug: the operator simply does not exist, so the server answers 42883 whatever version it is.
		/// </summary>
		private const string RejectedStatement =
			"SQLDevice.SQLExecute('" + DeviceLibraryName + "." + DeviceUnderTestName + "', 'select no_such_function()');";

		/// <summary>
		/// A statement a PostgreSQL server rejects inside a transaction undoes only itself: the application is given the server's own
		/// error, its process is still in the transaction, and what the transaction had written before is there once it commits.
		/// </summary>
		/// <remarks>
		/// PostgreSQL aborts the whole transaction on any failed statement, and answers a commit of an aborted transaction by rolling
		/// it back without an error. The savepoint the connection sets before each statement is what stands between that and the
		/// application (PostgreSQLConnection.RunStatement). The test project cannot name the driver's exception, which arrives with
		/// the library, so the SQLSTATE is looked for in the text.
		/// </remarks>
		[Test]
		public void ADeviceErrorInsideATransactionLeavesItUsable()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("fail a statement inside a transaction on a PostgreSQL device"));

			WithTheTransactionFailureTable
			(
				() =>
				{
					NestedDeviceLevelCases.OnAProcess
					(
						_instance,
						process =>
						{
							process.BeginTransaction(IsolationLevel.CursorStability);
							process.ExecuteScript(InsertIntoTheTransactionFailureTable(1));

							Exception failure = Assert.Catch(() => process.ExecuteScript(RejectedStatement));
							string chain = FrontendFixture.FlattenMessages(failure);
							Assert.That(chain, Does.Contain("42883"), "the server's SQLSTATE did not survive into the exception the engine raised.");
							Assert.That
							(
								InProcessTestFixture.FindError(failure, (int)Device.DeviceException.Codes.TransactionFailure),
								Is.Null,
								String.Format("the device reported the transaction as lost. It raised:\r\n{0}", chain)
							);
							Assert.That(process.InTransaction, Is.True, "the engine ended the application's transaction over a statement that undid only itself.");

							process.CommitTransaction();
						}
					);
					Assert.That(TransactionFailureRowCount(), Is.EqualTo(1), "the row written before the failed statement is not in the table.");
				}
			);
		}

		/// <summary>A program that handles a device error keeps what it did before and after it, however it ends its transaction.</summary>
		/// <remarks>
		/// The first form used to fail with <em>No transaction in progress</em>, and the second used to report success with only the
		/// second row stored. The third is the loss inside an inner transaction, whose rollback used to undo the outer one's row too.
		/// </remarks>
		[TestCase("try {0} try {2} except end; {1} commit;", 2, TestName = "AProgramThatHandlesADeviceErrorKeepsItsWork_TryCommit")]
		[TestCase("begin {0} try Execute('{3}'); except end; {1} end;", 2, TestName = "AProgramThatHandlesADeviceErrorKeepsItsWork_OneStatement")]
		[TestCase("begin {0} BeginTransaction(); try {1} {2} CommitTransaction(); except RollbackTransaction(); end; end;", 1, TestName = "AProgramThatHandlesADeviceErrorKeepsItsWork_InnerRollback")]
		public void AProgramThatHandlesADeviceErrorKeepsItsWork(string program, int expectedRows)
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("handle a device error inside a transaction on a PostgreSQL device"));

			WithTheTransactionFailureTable
			(
				() =>
				{
					_instance.ExecuteScript
					(
						String.Format
						(
							program,
							InsertIntoTheTransactionFailureTable(1),
							InsertIntoTheTransactionFailureTable(2),
							RejectedStatement,
							RejectedStatement.Replace("'", "''")
						)
					);
					Assert.That(TransactionFailureRowCount(), Is.EqualTo(expectedRows));
				}
			);
		}

		private static string InsertIntoTheTransactionFailureTable(int iD)
		{
			return String.Format("insert table {{ row {{ {1} ID }} }} into {0};", TransactionFailureTableName, iD);
		}

		private object TransactionFailureRowCount()
		{
			return _instance.Evaluate(String.Format("Count({0})", TransactionFailureTableName));
		}

		private void WithTheTransactionFailureTable(Action body)
		{
			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\ncreate table TransactionFailureTest in {1} {{ ID : Integer, key {{ ID }} }};\r\n",
					DeviceLibraryName,
					DeviceUnderTestName
				)
			);
			try
			{
				body();
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table TransactionFailureTest;\r\n", DeviceLibraryName));
			}
		}

		[Test]
		public void AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("roll back an inner transaction on a PostgreSQL device"));

			NestedDeviceLevelCases.AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow(_instance, DeviceLibraryName, DeviceUnderTestName);
		}

		[Test]
		public void AnOuterCursorReadsOnAfterAnInnerTransactionEnds()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("end a transaction inside one that is reading a PostgreSQL table"));

			NestedDeviceLevelCases.AnOuterCursorReadsOnAfterAnInnerTransactionEnds(_instance, DeviceLibraryName, DeviceUnderTestName);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ARolledBackDropIsGivenBackWithItsRows(bool insideAnother)
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("roll back a dropped table on a PostgreSQL device"));

			NestedDeviceLevelCases.ARolledBackDropIsGivenBackWithItsRows(_instance, DeviceLibraryName, DeviceUnderTestName, insideAnother);
		}

		/// <summary>
		/// A table the database has already committed is dropped again when a later participant's part of the same commit fails. The
		/// catalog's undo is skipped where the database undid the level itself, and this is the case where it did not.
		/// </summary>
		[Test]
		public void ACreateTheDatabaseCommittedIsUndoneWhenTheRestOfTheCommitFails()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("fail a commit part-way over a PostgreSQL device"));

			const string tableName = "partialcommittest";
			Schema.LoadedLibrary system = _instance.Server.Catalog.LoadedLibraries[Engine.SystemLibraryName];
			Schema.RegisteredAssembly assembly = new Schema.RegisteredAssembly(typeof(PartialCommitTest.FailingCommitDevice).Assembly, system);
			_instance.Server.Catalog.ClassLoader.Classes.Add
			(
				new Schema.RegisteredClass
				(
					PartialCommitTest.FailingCommitDevice.ClassName,
					system,
					assembly,
					typeof(PartialCommitTest.FailingCommitDevice).AssemblyQualifiedName
				)
			);
			_instance.ExecuteScript
			(
				String.Format
				(
					"create device FailingCommitDevice class \"{0}\"; create table FailingCommitTable in FailingCommitDevice {{ ID : Integer, key {{ ID }} }};",
					PartialCommitTest.FailingCommitDevice.ClassName
				)
			);

			NestedDeviceLevelCases.OnAProcess
			(
				_instance,
				process =>
				{
					// A rollback the database does undo comes first, so that the case after it cannot be right only for want of one
					process.BeginTransaction(IsolationLevel.CursorStability);
					process.ExecuteScript(AStatementOnTheDevice);
					process.RollbackTransaction();

					process.BeginTransaction(IsolationLevel.CursorStability);
					// The PostgreSQL device first: a commit asks the devices in the order the process connected them
					process.ExecuteScript(String.Format("SetLibrary('{0}'); create table {1} in {2} {{ ID : Integer, key {{ ID }} }};", DeviceLibraryName, tableName, DeviceUnderTestName));
					process.ExecuteScript("insert row { 1 ID } into FailingCommitTable;");
					((PartialCommitTest.FailingCommitDevice)_instance.Server.Catalog.Objects["FailingCommitDevice"]).FailNextCommit = true;

					Assert.That(FrontendFixture.FlattenMessages(Assert.Catch(() => process.CommitTransaction())), Does.Contain(PartialCommitTest.FailingCommitDeviceSession.FailureMessage));
					Assert.That(TablesOnTheServer(tableName), Is.EqualTo(1), "the database had not committed the table, so the commit did not fail part-way.");
					process.RollbackTransaction();
				}
			);
			Assert.That(TablesOnTheServer(tableName), Is.EqualTo(0), "the table is still in the database although the catalog no longer holds it.");
		}

		/// <summary>
		/// A connection lost inside an inner transaction takes the outer one with it. The session opens another connection for a statement
		/// that finds its own closed, and on that one the outer transaction would commit without the work done before the loss.
		/// </summary>
		[Test]
		public void AConnectionLostAtAnInnerRollbackCostsTheOuterTransaction()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("lose a connection inside a transaction on a PostgreSQL device"));

			WithTheTransactionFailureTable
			(
				() =>
				{
					NestedDeviceLevelCases.OnAProcess
					(
						_instance,
						process =>
						{
							process.BeginTransaction(IsolationLevel.CursorStability);
							process.ExecuteScript(InsertIntoTheTransactionFailureTable(1));
							process.BeginTransaction(IsolationLevel.CursorStability);
							process.ExecuteScript(InsertIntoTheTransactionFailureTable(2));

							EndTheDevicesConnections();
							Assert.Catch(() => process.RollbackTransaction());

							Exception failure = Assert.Catch
							(
								() =>
								{
									process.ExecuteScript(InsertIntoTheTransactionFailureTable(3));
									process.CommitTransaction();
								},
								"the outer transaction was committed although the work it had done was lost with the connection."
							);
							Assert.That
							(
								InProcessTestFixture.FindError(failure, (int)Device.DeviceException.Codes.TransactionFailure),
								Is.Not.Null,
								FrontendFixture.FlattenMessages(failure)
							);
						}
					);
					Assert.That(TransactionFailureRowCount(), Is.EqualTo(0), "part of a transaction whose connection was lost is in the table.");
				}
			);
		}

		/// <summary>
		/// A browse cursor reads on a connection of its own, so losing that connection does not cost the program its transaction. The
		/// device used to report the loss as the session's, and the engine rolled back everything the program had done.
		/// </summary>
		/// <remarks>The rows are wide and many, so that the server is still sending them when its side of the connection is ended.</remarks>
		[Test]
		public void ALostBrowseConnectionDoesNotCostTheProgramItsTransaction()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("lose the connection of a browse cursor on a PostgreSQL device"));

			const string EndTheBrowseConnection =
				"select pg_terminate_backend(pid, 5000) from pg_stat_activity where datname = current_database() and state = ''active'' and pid <> pg_backend_pid()";

			_instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}');\r\ncreate table WideTest in {1} {{ ID : Integer, S : SQLDevice.SQLText, key {{ ID }} }};\r\nSQLDevice.SQLExecute('{0}.{1}', 'insert into \"WideTest\" select G, repeat(''x'', 2000) from generate_series(1, 10000) G');\r\n",
					DeviceLibraryName,
					DeviceUnderTestName
				)
			);
			try
			{
				WithTheTransactionFailureTable
				(
					() =>
					{
						_instance.ExecuteScript
						(
							String.Format
							(
								"SetLibrary('{0}');\r\nbegin\r\n\t{2}\r\n\tvar LLost : Boolean := false;\r\n\tvar LCursor := cursor(WideTest isolation browse);\r\n\ttry\r\n\t\tLCursor.Next();\r\n\t\tSQLDevice.SQLExecute('{0}.{1}', '{4}');\r\n\t\ttry while LCursor.Next() do; except LLost := true; end;\r\n\tfinally\r\n\t\tLCursor.Close();\r\n\tend;\r\n\tif not LLost then raise Error('the browse cursor read to its end');\r\n\t{3}\r\nend;\r\n",
								DeviceLibraryName,
								DeviceUnderTestName,
								InsertIntoTheTransactionFailureTable(1),
								InsertIntoTheTransactionFailureTable(2),
								EndTheBrowseConnection
							)
						);
						Assert.That(TransactionFailureRowCount(), Is.EqualTo(2));
					}
				);
			}
			finally
			{
				_instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table WideTest;\r\n", DeviceLibraryName));
			}
		}

		private static void EndTheDevicesConnections()
		{
			using (PostgreSQLConnection connection = new PostgreSQLConnection(TestEnvironment.PGSQLConnectionStringFor("postgres")))
				connection.Execute(String.Format("select pg_terminate_backend(pid, 5000) from pg_stat_activity where datname = '{0}'", DatabaseName));
		}

		private static readonly string AStatementOnTheDevice = String.Format("SQLDevice.SQLExecute('{0}.{1}', 'select 1');", DeviceLibraryName, DeviceUnderTestName);

		private static long TablesOnTheServer(string nativeTableName)
		{
			using (PostgreSQLConnection connection = new PostgreSQLConnection(TestEnvironment.PGSQLConnectionStringFor(DatabaseName)))
			using (SQLCommand command = connection.CreateCommand(false))
			{
				command.Statement = String.Format("select count(*) from pg_tables where tablename = '{0}'", nativeTableName);
				return Convert.ToInt64(command.Evaluate());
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
		/// The table the unbounded-column case below adopts, in lower case because the create statement below does not
		/// quote the name and PostgreSQL folds an unquoted identifier to lower case.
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
		/// rather than by a name spelled here, because the D4 name a reconciliation produces is the native name as
		/// PostgreSQL holds it, qualified by the schema it is in - library.public.table for a table in the public schema -
		/// which is a detail of the device's naming rather than anything this case is about.
		/// </para>
		/// <para>
		/// Measured 2026-12-08 against PostgreSQL 16.2, on the first run of this case with DATAPHOR_TEST_PGSQL set: the
		/// column reconciles with a Storage.Length of -1 and takes the insert. Until then the arm of the fix it covers had
		/// been read out of the code rather than measured, the machine that wrote it having had no PostgreSQL to point at.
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
				DropTheTable(UnboundedTableName);
			}
		}

		/// <summary>
		/// The table the mixed-case case below adopts, created with its name quoted so that PostgreSQL keeps the capital
		/// letters - which is what the device does to every table it creates itself, its emitter quoting every identifier.
		/// </summary>
		private const string MixedCaseTableName = "MixedCaseTest";

		/// <summary>
		/// That table, created on the server rather than through the device: a quoted mixed-case name, a quoted mixed-case
		/// primary-key column and a second column, so that an imposed key over every column is distinguishable from the
		/// table's own key.
		/// </summary>
		private static readonly string CreateTheMixedCaseTable =
			String.Format
			(
				"SetLibrary('{0}');\r\nSQLDevice.SQLExecute('{1}', 'create table \"{2}\" (\"ID\" integer not null primary key, \"Note\" varchar(20))');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				MixedCaseTableName
			);

		/// <summary>
		/// A table whose name has capital letters in it reconciles, with the primary key the table declares. All three of the
		/// device's per-table reconciliation queries used to match the D4 name folded to lower case, so a reconciliation of
		/// such a table matched nothing in any of them: Reconcile reported no error and created no table variable, and a
		/// caller who had spelled the native name exactly right was told nothing had gone wrong. PostgreSQL preserves a
		/// quoted identifier's case and this device quotes every identifier it writes, so the tables affected include every
		/// table the device created itself from a mixed-case D4 name.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The key is the assertion, because it covers both halves of the fix in one: the tables query has to match for a
		/// table variable to exist at all, and the indexes query has to match for the key to be the table's own rather than
		/// the key the engine imposes over every column of a table it found no index for. The columns are asserted first so
		/// that a failure says which half went wrong.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the case above records: this fixture
		/// shares one database with the device-coverage corpus. The foreign-keys query is corrected with the other two and
		/// is deliberately not covered here - SQLDevice.GetDeviceForeignKeys builds a reference only where both its source
		/// and its target table are in the device catalog, and a per-table reconciliation puts one table there, so no
		/// foreign key but a self-reference can reconcile on this path whatever the case of the name.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceReconcilesATableWhoseNameHasCapitalLetters()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table whose name has capital letters in it"));

			_instance.ExecuteScript(CreateTheMixedCaseTable);
			try
			{
				List<string> errors = ReconcileOneTable(MixedCaseTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(MixedCaseTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", MixedCaseTableName));

				Schema.TableVarColumn id = ColumnByStorageName(tableVar, "ID");
				ColumnByStorageName(tableVar, "Note");

				Assert.That(tableVar.Keys.Count, Is.EqualTo(1), String.Format("{0} reconciled with {1} keys.", tableVar.Name, tableVar.Keys.Count));
				Schema.Key key = tableVar.Keys[0];
				Assert.That
				(
					D4.MetaData.GetTag(key.MetaData, "Storage.IsImposedKey", "false"),
					Is.EqualTo("false"),
					String.Format("the table's primary key did not reconcile, so the engine imposed {0} instead.", key.Name)
				);
				Assert.That(key.Columns.Count, Is.EqualTo(1), String.Format("the reconciled key is {0}.", key.Name));
				Assert.That(key.Columns[0].Name, Is.EqualTo(id.Name), String.Format("the reconciled key is {0}.", key.Name));
			}
			finally
			{
				DropTheTable(MixedCaseTableName);
			}
		}

		/// <summary>
		/// The table the boolean-column case below adopts, in lower case because the create statement does not quote the
		/// name and PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string BooleanColumnTableName = "booleancolumntest";

		/// <summary>The boolean column of that table, which is the one column that must not reach the table variable.</summary>
		private const string BooleanColumnName = "ok";

		/// <summary>
		/// That table, created on the server rather than through the device: a PostgreSQL <c>boolean</c> column beside an
		/// integer key and a text column. The device never writes such a column itself - it creates a D4 <c>Boolean</c>
		/// column <c>integer</c> - so only a schema written for PostgreSQL rather than for Dataphor holds one.
		/// </summary>
		private static readonly string CreateTheBooleanTable =
			String.Format
			(
				"SetLibrary('{0}');\r\nSQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null primary key, {3} boolean not null, note varchar(10))');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				BooleanColumnTableName,
				BooleanColumnName
			);

		/// <summary>
		/// A PostgreSQL <c>boolean</c> column is left out of the table variable the device builds from an existing schema,
		/// and named as left out, while the rest of the table adopts. The device used to take the column and map it to a D4
		/// <c>Boolean</c>, which it then wrote and compared as an integer - <c>System.Boolean</c> on this device is
		/// <c>SQLDevice.SQLBoolean</c>, whose native type is <c>integer</c>, and the shared SQL layer writes a D4
		/// <c>Boolean</c> as the integer 0 or 1, a truth value becoming <c>&lt;column&gt; = 1</c>. PostgreSQL converts
		/// between <c>boolean</c> and <c>integer</c> in neither direction, so the adopted column supported two of twelve
		/// operations: it could be read and ordered by, and restriction, join, <c>Any</c>, <c>All</c>, <c>ToString</c>,
		/// insert and update all failed on the server.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The tag's content is the assertion and not just its presence: a column that is simply missing is a trap, and the
		/// <c>Storage.ExcludedColumns</c> tag naming the column and its PostgreSQL type is the whole of what tells a
		/// deployment which column went missing and why. The two other columns are asserted first so that a failure
		/// distinguishes a table variable that lost everything from one that kept the boolean column.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the two cases above record: this
		/// fixture shares one database with the device-coverage corpus.
		/// </para>
		/// <para>
		/// The column stays out by decision rather than for want of a mapping - the <c>integer</c> column the device
		/// creates for a D4 <c>Boolean</c> is a compatibility surface and stays one, so there is nothing a server's
		/// <c>boolean</c> column can be mapped to that the device can write - and taking it needs a device seam in the
		/// shared SQL layer, which is feat-pgsql-device-native-boolean-columns.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceLeavesABooleanColumnOutAndSaysSo()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table holding a boolean column"));

			_instance.ExecuteScript(CreateTheBooleanTable);
			try
			{
				List<string> errors = ReconcileOneTable(BooleanColumnTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(BooleanColumnTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", BooleanColumnTableName));

				ColumnByStorageName(tableVar, "id");
				ColumnByStorageName(tableVar, "note");

				Assert.That
				(
					FindColumnByStorageName(tableVar, BooleanColumnName),
					Is.Null,
					String.Format("the device adopted the boolean column; {0} has {1}.", tableVar.Name, ColumnNames(tableVar))
				);
				Assert.That
				(
					D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedColumns", null),
					Is.EqualTo(BooleanColumnName + " boolean"),
					"nothing on the table variable says which column the device left out of it, or it names the wrong one."
				);
			}
			finally
			{
				DropTheTable(BooleanColumnTableName);
			}
		}

		/// <summary>
		/// The table the case below refuses, in lower case because the create statement does not quote the name and
		/// PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string KeyedBooleanTableName = "boolinkeytest";

		/// <summary>
		/// That table's primary key, which PostgreSQL names after the table. It is the index the device has to report as
		/// dropped, and the name the refusal has to carry.
		/// </summary>
		private const string KeyedBooleanIndexName = KeyedBooleanTableName + "_pkey";

		/// <summary>
		/// That table and its three rows, created on the server rather than through the device: the <c>boolean</c> column
		/// of the case above, this time inside the table's primary key, so that leaving the column out costs the table its
		/// only unique index. Two of the three rows agree on <c>(id, note)</c> and differ only in the excluded column,
		/// which is the shape the invented key the device used to put over the remaining columns de-duplicated away.
		/// </summary>
		private static readonly string CreateTheKeyedBooleanTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null, {3} boolean not null, note varchar(10), primary key (id, {3}))');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, false, ''a''), (1, true, ''a''), (2, false, ''b'')');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				KeyedBooleanTableName,
				BooleanColumnName
			);

		/// <summary>
		/// A table whose only unique index names a column the device leaves out is not adopted at all, and <c>Reconcile</c>
		/// reports which index and which column cost it. Such a table used to adopt with a key the reconciliation invented
		/// over the columns that remained, tagged <c>Storage.IsImposedKey</c> - which makes the shared SQL layer emit
		/// <c>select distinct</c>, because an imposed key is true of what the engine reads only where it covers every
		/// column. Over what is left of such a table it is a key over a projection instead, so the <c>distinct</c> hid rows
		/// that were genuinely different: measured against PostgreSQL 16.2 over this table with a fourth row, the table
		/// variable read three of the four and an insert failed outright with <c>0A000: FOR UPDATE is not allowed with
		/// DISTINCT clause</c>, and nothing anywhere said the primary key had been dropped.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The error row is the assertion rather than the log warning or the <c>Storage.ExcludedKeys</c> tag. Those are the
		/// same decision written for a reader, and the tag cannot reach the catalog for a refused table at all, there being
		/// no table variable to carry it; the error row is what a deployment's reconciliation sees.
		/// </para>
		/// <para>
		/// The refusal is per table, which is the point of asserting the error count: it reaches
		/// <c>Device.Reconcile</c>'s per-object try/catch, so every other table on the device adopts as before.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture
		/// shares one database with the device-coverage corpus.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceRefusesATableWhoseOnlyKeyNamesAnExcludedColumn()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table whose primary key holds a boolean column"));

			_instance.ExecuteScript(CreateTheKeyedBooleanTable);
			try
			{
				List<string> errors = ReconcileOneTable(KeyedBooleanTableName);
				TestContext.Progress.WriteLine("Reconcile: {0}", errors.Count == 0 ? "(no errors)" : String.Join(" | ", errors));

				Assert.That
				(
					errors.Count,
					Is.EqualTo(1),
					String.Format("Reconcile reported {0} errors where it should have reported the one refused table.", errors.Count)
				);
				Assert.That(errors[0], Does.Contain(KeyedBooleanIndexName), "the error does not name the index whose loss cost the table its key.");
				Assert.That(errors[0], Does.Contain(BooleanColumnName), "the error does not name the excluded column that cost the table its index.");

				Assert.That
				(
					FindReconciledTableVar(KeyedBooleanTableName),
					Is.Null,
					String.Format("the device adopted {0} anyway, so it has a declared key that is not the table's own.", KeyedBooleanTableName)
				);
			}
			finally
			{
				DropTheTable(KeyedBooleanTableName);
			}
		}

		/// <summary>
		/// The table the expression-index case below adopts, in lower case because the create statement does not quote the
		/// name and PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string ExpressionIndexTableName = "exprkeytest";

		/// <summary>That table's unique index, which is over an expression rather than over any column of the table.</summary>
		private const string ExpressionIndexName = ExpressionIndexTableName + "_lower";

		/// <summary>
		/// That table, its unique index and its two rows, created on the server rather than through the device: a table whose
		/// only unique index is over an expression rather than over columns, and every column of which the device maps.
		/// PostgreSQL reports such an index to the device's catalog query as naming a column called after the expression's
		/// function - <c>lower</c> here, measured against PostgreSQL 16.2 - so the device cannot carry the index and drops it,
		/// exactly as it drops one naming a column it left out.
		/// </summary>
		private static readonly string CreateTheExpressionIndexTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null, note varchar(10) not null)');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create unique index {3} on {2} (lower(note))');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, ''a''), (2, ''b'')');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				ExpressionIndexTableName,
				ExpressionIndexName
			);

		/// <summary>
		/// A table that lost a unique index the device could not carry, but lost no column, still adopts - with the key the
		/// reconciliation imposes over every column, which is true of the data because it covers the whole table. The case
		/// above refuses such a table where an excluded column cost it the index; the refusal has to turn on the column
		/// having been left out and not merely on the index having been dropped, because an index can be undroppable for a
		/// reason that costs the table variable nothing it holds.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Measured against PostgreSQL 16.2: gated on the dropped index alone, the device refused this table outright and an
		/// application naming it got <c>Unknown identifier</c>, where before that gate existed the table adopted and read
		/// both of its rows.
		/// </para>
		/// <para>
		/// <c>Storage.ExcludedKeys</c> is asserted as well as the key, because the report and the consequence are separate
		/// here and that is the point: the index is gone whatever cost it, so it is named, and the imposed key stands because
		/// no column is missing from the table variable for it to be a key over a projection of.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture
		/// shares one database with the device-coverage corpus.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceAdoptsATableWhoseOnlyUniqueIndexIsOverAnExpression()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table whose only unique index is over an expression"));

			_instance.ExecuteScript(CreateTheExpressionIndexTable);
			try
			{
				List<string> errors = ReconcileOneTable(ExpressionIndexTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors, so the device refused a table that lost no column.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(ExpressionIndexTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", ExpressionIndexTableName));

				Assert.That(tableVar.Keys.Count, Is.EqualTo(1), String.Format("{0} did not adopt with exactly the one imposed key.", tableVar.Name));
				Assert.That
				(
					D4.MetaData.GetTag(tableVar.Keys[0].MetaData, "Storage.IsImposedKey", null),
					Is.EqualTo("true"),
					String.Format("the one key {0} adopted with is not the key the reconciliation imposes.", tableVar.Name)
				);
				Assert.That
				(
					D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedKeys", null),
					Does.Contain(ExpressionIndexName),
					"nothing on the table variable says which unique index the device could not carry."
				);

				Assert.That
				(
					_instance.Evaluate(String.Format("Count({0})", tableVar.Name)),
					Is.EqualTo(2),
					String.Format("{0} did not read both of the table's rows.", tableVar.Name)
				);
			}
			finally
			{
				DropTheTable(ExpressionIndexTableName);
			}
		}

		/// <summary>
		/// The table the text-column case below adopts, in lower case because the create statement does not quote the name
		/// and PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string TextColumnTableName = "textcolumnreadtest";

		/// <summary>
		/// How many characters that table's one row holds: more than the 8,000 the device's read map used to cast the column
		/// down to, by enough that a truncation cannot be mistaken for anything else.
		/// </summary>
		private const int TextColumnLength = 9000;

		/// <summary>
		/// That table and its one row, created on the server rather than through the device: a PostgreSQL <c>text</c> column,
		/// which has no length bound, holding a value longer than any bounded character type on this device could carry.
		/// repeat() builds the value on the server, so that nothing about the length depends on how a literal of that size
		/// travels through the device's parameter handling.
		/// </summary>
		private static readonly string CreateTheTextTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null primary key, note text not null)');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, repeat(''x'', {3}))');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				TextColumnTableName,
				TextColumnLength
			);

		/// <summary>
		/// A value in a PostgreSQL <c>text</c> column arrives in the engine whole when it is read as a <c>String</c>. It did
		/// not: the device mapped <c>SQLDevice.SQLText.ReadValue</c> to a cast to <c>varchar(8000)</c> - a width copied from
		/// the SQL Server device, where 8000 is T-SQL's widest single-byte type and means nothing in PostgreSQL - and
		/// PostgreSQL truncates rather than raising on an explicit cast to a length-bounded character type, so a longer value
		/// came back with its tail cut off and nothing reported (bug-pgsql-device-truncates-a-text-column-on-read). The map
		/// is the bare column now.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The golden corpus pins the SQL this emits, for both devices and without a server; only this case says that the
		/// characters survive the whole way into the engine. The read goes through an <c>add</c> rather than a plain select
		/// because a plain select of such a column emits the column bare and the engine reads the value as a deferred stream,
		/// which is the shape that was never short - the representation's read accessor is what an application reaches for a
		/// <c>String</c>, and is where the cast was.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture
		/// shares one database with the device-coverage corpus.
		/// </para>
		/// <para>
		/// Measured 2026-12-09 against PostgreSQL 16.2, both ways: with the old map in place this case reads 8,000 of the
		/// 9,000 characters and fails, and with the map it has now it reads all 9,000. Re-measured by the review of that
		/// fix, the same way and to the same two numbers. The fixture reads the device out of the runtime layout
		/// (<c>artifacts/layout/&lt;configuration&gt;/Libraries</c>) rather than out of the device project's own output, and
		/// the catalog script is an embedded resource of the device assembly, so re-measuring the old behaviour means a
		/// solution build - <c>dotnet build Dataphor.slnx</c> - after patching the script. A narrower build cost the first
		/// attempt to measure the old behaviour a false green, so check the layout copy rather than assuming it moved.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceReadsAWholeTextColumnAsAString()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("read a PostgreSQL text column longer than 8,000 characters as a String"));

			_instance.ExecuteScript(CreateTheTextTable);
			try
			{
				List<string> errors = ReconcileOneTable(TextColumnTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(TextColumnTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", TextColumnTableName));

				Schema.TableVarColumn id = ColumnByStorageName(tableVar, "id");
				Schema.TableVarColumn note = ColumnByStorageName(tableVar, "note");

				object value =
					_instance.Evaluate
					(
						String.Format("({0} add {{ ({1}).ReadValue() S }})[1 by {{ {2} }}].S", tableVar.Name, note.Name, id.Name)
					);
				Assert.That(value, Is.InstanceOf<string>(), "reading the text column as a String did not produce a string.");
				string noteValue = (string)value;
				Assert.That
				(
					noteValue.Length,
					Is.EqualTo(TextColumnLength),
					"the value read out of the text column is not the length it was stored at; the device truncated it."
				);
				// The characters as well as the count, which is what "arrives whole" means - and by trimming rather than
				// comparing against a 9,000-character expectation, so a failure prints the characters that are wrong
				// rather than the whole value twice.
				Assert.That
				(
					noteValue.TrimStart('x'),
					Is.Empty,
					"the value read out of the text column is not the characters it was stored with."
				);
			}
			finally
			{
				DropTheTable(TextColumnTableName);
			}
		}

		/// <summary>
		/// The table the keyless case below adopts, in lower case because the create statement does not quote the name and
		/// PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string KeylessTableName = "nokeytest";

		/// <summary>
		/// That table and its two rows, created on the server rather than through the device: a table with no unique index of
		/// any kind, which is the shape a reconciliation gives a key of its own over every column of - D4 having no table
		/// without a key. Every column here is one the device maps, so nothing is left out and that imposed key is true of
		/// what the server returns, which is the case the imposed key is sound for; the refusal case above owns the other one.
		/// The note column is deliberately nullable, as the reproduction's was: the key then covers a nilable column and the
		/// key check the engine puts in front of a write carries the nil-aware comparison as well.
		/// </summary>
		private static readonly string CreateTheKeylessTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null, note varchar(10))');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, ''x''), (3, ''z'')');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				KeylessTableName
			);

		/// <summary>
		/// A write to an adopted table that has no unique index of its own reaches the server. Every insert and every update
		/// into such a table failed outright: the device reads it with <c>select distinct</c> - the imposed key being true of
		/// what the engine sees rather than of what the table holds - and asked for <c>for update</c> on the same select, and
		/// PostgreSQL accepts no statement that both de-duplicates and locks, so the key check the engine puts in front of a
		/// write came back as <c>FOR UPDATE is not allowed with DISTINCT clause</c>
		/// (bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written). The device no longer prints the locking clause
		/// on a select that cannot carry one.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This case is the reproduction and it needs a server: the defect was the server's refusal, and no server-free pass
		/// can see it. What the two devices emit for such a table is pinned without one by the DML.Insert.ImposedKey pair of
		/// goldens - the PostgreSQL one showing distinct with no locking clause, the SQL Server one distinct beside
		/// <c>(updlock)</c>, which SQL Server accepts.
		/// </para>
		/// <para>
		/// The key is still enforced, by the engine and with that same distinct select, which is what the duplicate insert
		/// here asserts. Nothing was given up by dropping the clause: measured against PostgreSQL 16.2, it locked no row in
		/// the case that decides anything - where the key is absent the select returns no rows and PostgreSQL locks only rows
		/// a query returns, and two sessions were measured landing the same key through it.
		/// </para>
		/// <para>
		/// All four writes are walked rather than the two that broke. The delete never failed - nothing checks a key in front
		/// of one - and the read never failed either; both are here so that a later change to this gate cannot quietly cost
		/// them. The fixture reads the device out of the runtime layout, so re-measuring the old behaviour means building the
		/// device into that layout rather than into the device project's own output.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture
		/// shares one database with the device-coverage corpus.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("write to a PostgreSQL table that has no unique index of its own"));

			_instance.ExecuteScript(CreateTheKeylessTable);
			try
			{
				List<string> errors = ReconcileOneTable(KeylessTableName);
				Assert.That(errors, Is.Empty, "Reconcile reported errors, so the device refused a table that lost no column.");

				Schema.BaseTableVar tableVar = FindReconciledTableVar(KeylessTableName);
				Assert.That(tableVar, Is.Not.Null, String.Format("the device did not reconcile {0} into the catalog at all.", KeylessTableName));

				Assert.That(tableVar.Keys.Count, Is.EqualTo(1), String.Format("{0} did not adopt with exactly the one imposed key.", tableVar.Name));
				Assert.That
				(
					D4.MetaData.GetTag(tableVar.Keys[0].MetaData, "Storage.IsImposedKey", null),
					Is.EqualTo("true"),
					String.Format("the one key {0} adopted with is not the key the reconciliation imposes, so this case is no longer the shape it is here for.", tableVar.Name)
				);

				string id = ColumnByStorageName(tableVar, "id").Name;
				string note = ColumnByStorageName(tableVar, "note").Name;
				string rowCount = String.Format("Count({0})", tableVar.Name);

				Assert.That(_instance.Evaluate(rowCount), Is.EqualTo(2), String.Format("{0} did not read both of the table's rows.", tableVar.Name));

				string insert =
					String.Format
					(
						"SetLibrary('{0}');\r\ninsert row {{ 9 {1}, \"n\" {2} }} into {3};\r\n",
						DeviceLibraryName,
						id,
						note,
						tableVar.Name
					);
				_instance.ExecuteScript(insert);
				Assert.That(_instance.Evaluate(rowCount), Is.EqualTo(3), "the inserted row is not there, although the insert reported nothing.");

				// The key the reconciliation imposed is checked by the engine, with the very select whose distinct the locking
				// clause could not be printed beside - so the same insert twice has to be refused, and refused by the engine.
				string duplicate = FrontendFixture.FlattenMessages(Assert.Catch(() => _instance.ExecuteScript(insert)));
				Assert.That
				(
					duplicate,
					Does.Contain("already has a row"),
					"inserting the same row twice was not refused by the key the reconciliation imposed. It raised: " + duplicate
				);
				Assert.That(_instance.Evaluate(rowCount), Is.EqualTo(3), "the refused duplicate insert landed a row anyway.");

				_instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}');\r\nupdate {1} set {{ {2} := \"q\" }} where {3} = 1;\r\n",
						DeviceLibraryName,
						tableVar.Name,
						note,
						id
					)
				);
				Assert.That
				(
					_instance.Evaluate(String.Format("Count({0} where {1} = \"q\")", tableVar.Name, note)),
					Is.EqualTo(1),
					"the update reported nothing and changed no row."
				);

				_instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}');\r\ndelete {1} where {2} = 9;\r\n",
						DeviceLibraryName,
						tableVar.Name,
						id
					)
				);
				Assert.That(_instance.Evaluate(rowCount), Is.EqualTo(2), "the delete reported nothing and took no row away.");
			}
			finally
			{
				DropTheTable(KeylessTableName);
			}
		}

		/// <summary>
		/// The table the deferred-column case below refuses, in lower case because the create statement does not quote the name
		/// and PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string DeferredColumnTableName = "deferredcolumnkeytest";

		/// <summary>The text column of that table, which is the one the device reads deferred and leaves out of a key.</summary>
		private const string DeferredColumnName = "bignote";

		/// <summary>
		/// That table and its two rows, created on the server rather than through the device: a PostgreSQL <c>text</c> column -
		/// which the device maps, and reads as a stream rather than as a value of the select - beside an integer, with no unique
		/// index of any kind. The two rows agree on every column but the text one, which is the shape a key over the rest is false
		/// of.
		/// </summary>
		private static readonly string CreateTheDeferredColumnTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null, {3} text)');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, ''a''), (1, ''b'')');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				DeferredColumnTableName,
				DeferredColumnName
			);

		/// <summary>
		/// A table that declares no unique index of its own and holds a column the device reads deferred is not adopted, and
		/// <c>Reconcile</c> reports which column cost it. Such a table used to adopt, with the key the reconciliation imposes over
		/// every column it can - which leaves out a <c>Storage.Deferred</c> column while the <c>distinct</c> that makes an imposed
		/// key true covers it, so the key was false of the rows the table variable itself read: measured against PostgreSQL 16.2 on
		/// this table, it adopted as <c>key { id }</c> and <c>Count(&lt;it&gt; where id = 1)</c> answered 2. The engine says which
		/// row a cursor is on and builds the <c>where</c> clause of an update or a delete from a declared key, so a write by that
		/// key acted on both rows.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Refusing the table rather than warning about it or adopting it read-only is the owner's decision of 2026-12-17
		/// (device-adopted-key-leaves-out-deferred-columns), and the remarks on
		/// <c>SQLDevice.AnImposedKeyWouldCoverPartOfTheTable</c> carry it. The remedy a deployment has is a unique index over the
		/// columns that do identify a row, or a view casting the large column to a bounded type; the neighbouring case above, a
		/// table with no unique index and nothing deferred or excluded, still adopts and is what says this refusal is narrow.
		/// </para>
		/// <para>
		/// The error row is the assertion rather than the instance log, for the reason the excluded-column refusal above records:
		/// it is what a deployment's reconciliation sees, and no tag can reach the catalog for a table that was refused.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture shares
		/// one database with the device-coverage corpus.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceRefusesATableWithADeferredColumnAndNoKeyOfItsOwn()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table holding a text column and no unique index of its own"));

			_instance.ExecuteScript(CreateTheDeferredColumnTable);
			try
			{
				List<string> errors = ReconcileOneTable(DeferredColumnTableName);
				TestContext.Progress.WriteLine("Reconcile: {0}", errors.Count == 0 ? "(no errors)" : String.Join(" | ", errors));

				Assert.That
				(
					errors.Count,
					Is.EqualTo(1),
					String.Format("Reconcile reported {0} errors where it should have reported the one refused table.", errors.Count)
				);
				Assert.That(errors[0], Does.Contain(DeferredColumnTableName), "the error does not name the table that was refused.");
				Assert.That(errors[0], Does.Contain(DeferredColumnName), "the error does not name the deferred column that cost the table a key.");

				Assert.That
				(
					FindReconciledTableVar(DeferredColumnTableName),
					Is.Null,
					String.Format("the device adopted {0} anyway, so it has a declared key that is false of the rows it reads.", DeferredColumnTableName)
				);
			}
			finally
			{
				DropTheTable(DeferredColumnTableName);
			}
		}

		/// <summary>
		/// The table the excluded-column case below refuses, in lower case because the create statement does not quote the name
		/// and PostgreSQL folds an unquoted identifier to lower case.
		/// </summary>
		private const string ExcludedColumnKeylessTableName = "boolnokeytest";

		/// <summary>
		/// That table and its two rows, created on the server rather than through the device: the <c>boolean</c> column the device
		/// leaves out, this time on a table with no unique index of any kind, so nothing is dropped and the only thing that says
		/// the table variable is a projection of the table is the exclusion itself. The two rows agree on every column the device
		/// maps and differ only in the excluded one, which is the shape a key over the mapped columns de-duplicates away.
		/// </summary>
		private static readonly string CreateTheExcludedColumnKeylessTable =
			String.Format
			(
				"SetLibrary('{0}');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'create table {2} (id integer not null, {3} boolean not null, note varchar(10))');\r\n"
					+ "SQLDevice.SQLExecute('{1}', 'insert into {2} values (1, false, ''a''), (1, true, ''a'')');\r\n",
				DeviceLibraryName,
				DeviceUnderTestName,
				ExcludedColumnKeylessTableName,
				BooleanColumnName
			);

		/// <summary>
		/// A table that declares no unique index of its own and holds a column the device left out is not adopted either, and
		/// <c>Reconcile</c> reports which column cost it. <c>TheDeviceRefusesATableWhoseOnlyKeyNamesAnExcludedColumn</c> turns on
		/// the table's own unique index having been dropped; this table has none to drop, so it went on adopting with the imposed
		/// key over the columns that remained - which is a key over a projection, so the <c>distinct</c> that makes it true hid
		/// rows that genuinely differ: measured against PostgreSQL 16.2 on this table, it adopted with
		/// <c>Storage.ExcludedColumns</c> naming the <c>boolean</c> column and <c>key { id, note }</c>, and the table variable
		/// read one of the two rows.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is the wider half of the same decision as the case above, and the same remarks carry it. A row that simply does not
		/// appear is worse than the false key the deferred arm gets, and the remedy is better: a view casting the column to a type
		/// the device maps gets the column back as well as the key.
		/// </para>
		/// <para>
		/// One table reconciled by name rather than the whole device, for the reason the cases above record: this fixture shares
		/// one database with the device-coverage corpus.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceRefusesATableWithAnExcludedColumnAndNoKeyOfItsOwn()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("adopt a PostgreSQL table holding a boolean column and no unique index of its own"));

			_instance.ExecuteScript(CreateTheExcludedColumnKeylessTable);
			try
			{
				List<string> errors = ReconcileOneTable(ExcludedColumnKeylessTableName);
				TestContext.Progress.WriteLine("Reconcile: {0}", errors.Count == 0 ? "(no errors)" : String.Join(" | ", errors));

				Assert.That
				(
					errors.Count,
					Is.EqualTo(1),
					String.Format("Reconcile reported {0} errors where it should have reported the one refused table.", errors.Count)
				);
				Assert.That(errors[0], Does.Contain(ExcludedColumnKeylessTableName), "the error does not name the table that was refused.");
				Assert.That(errors[0], Does.Contain(BooleanColumnName + " boolean"), "the error does not name the excluded column that cost the table a key.");

				Assert.That
				(
					FindReconciledTableVar(ExcludedColumnKeylessTableName),
					Is.Null,
					String.Format("the device adopted {0} anyway, so it has a declared key over part of the table.", ExcludedColumnKeylessTableName)
				);
			}
			finally
			{
				DropTheTable(ExcludedColumnKeylessTableName);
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
		/// Takes a case's table away again - this fixture empties its database at the start of a run, not at the end. The
		/// D4 table variable where the reconciliation made one, which takes the server's table with it because this device's
		/// reconciliation mode includes command; the server's table directly where it did not, so that a reconciliation that
		/// failed does not leave the table behind for the next run to adopt.
		/// </summary>
		/// <remarks>
		/// The native name is quoted in the drop statement: unquoted, PostgreSQL folds it, and a drop of a table whose name
		/// has a capital letter in it would silently drop nothing and leave the table for the next run to adopt.
		/// </remarks>
		private void DropTheTable(string nativeTableName)
		{
			Schema.BaseTableVar tableVar = FindReconciledTableVar(nativeTableName);
			_instance.ExecuteScript
			(
				tableVar == null
					? String.Format
						(
							"SetLibrary('{0}');\r\nSQLDevice.SQLExecute('{1}', 'drop table if exists \"{2}\"');\r\n",
							DeviceLibraryName,
							DeviceUnderTestName,
							nativeTableName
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

		/// <summary>The reconciled column whose Storage.Name tag is the given native column name, failing where there is none.</summary>
		private static Schema.TableVarColumn ColumnByStorageName(Schema.BaseTableVar tableVar, string storageName)
		{
			Schema.TableVarColumn column = FindColumnByStorageName(tableVar, storageName);
			if (column == null)
				Assert.Fail(String.Format("{0} did not reconcile, so there is no column to read; {1} has {2}.", storageName, tableVar.Name, ColumnNames(tableVar)));
			return column;
		}

		/// <summary>
		/// The reconciled column whose Storage.Name tag is the given native column name, or null where the table variable has
		/// none - for a case whose point is that a column was left out.
		/// </summary>
		private static Schema.TableVarColumn FindColumnByStorageName(Schema.BaseTableVar tableVar, string storageName)
		{
			foreach (Schema.TableVarColumn column in tableVar.Columns)
				if (D4.MetaData.GetTag(column.MetaData, "Storage.Name", column.Name) == storageName)
					return column;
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
		/// <summary>The unqualified name of the table the refused-query case creates, and the name the device gives it on the server.</summary>
		private const string RefusedQueryTableShortName = "refusedquerytest";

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
		/// comes back is PostgreSQL's own "division by zero".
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

		/// <summary>The drop the corpus runs in a finally, and on the SQL Server device the statement a refused query destroyed.</summary>
		private static readonly string RefusedQueryTableDrop =
			String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", DeviceLibraryName, RefusedQueryTableShortName);

		/// <summary>
		/// A query the server refuses leaves the transaction it ran in able to run the statements after it. The sibling of
		/// <see cref="LiveDeviceTest.ARefusedQueryDoesNotBreakTheNextStatement"/>, over a server that aborts the transaction
		/// where SQL Server keeps it.
		/// </summary>
		/// <remarks>
		/// The failure is in a fetch, so the server's error arrives while the statement's reader is still open: the savepoint
		/// taken before the statement can be gone back to only once that reader is closed, which the next statement on the
		/// connection does. All three statements run in one transaction, because outside one each opens a connection of its own.
		/// </remarks>
		[Test]
		public void ARefusedQueryLeavesTheSessionUsable()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("refuse a query on a PostgreSQL device and run the statement after it"));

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
								Does.Contain("division by zero"),
								"the refused query did not report the server's own error. It raised: " + refused
							);

							Exception poisoned = null;
							try
							{
								process.ExecuteScript(BlamelessRead);
								process.ExecuteScript(RefusedQueryTableDrop);
								process.CommitTransaction();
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
									: "a statement after the refused query failed, carrying: " + FrontendFixture.FlattenMessages(poisoned)
							);
						}
						finally
						{
							if (process.InTransaction)
								process.RollbackTransaction();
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
			finally
			{
				// Only for a run that failed before the drop above; this fixture's database keeps what a run leaves in it.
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
