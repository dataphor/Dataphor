/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>One check of the device-coverage corpus that the applicability query decided applies to a device.</summary>
	public sealed class DeviceCheck
	{
		public DeviceCheck(int id, string name, int sequence, string kind)
		{
			ID = id;
			Name = name;
			Sequence = sequence;
			Kind = kind;
		}

		/// <summary>The corpus's DeviceCase.ID, which is what TestDevice takes.</summary>
		public int ID { get; }

		/// <summary>DeviceCase.Name; see <see cref="DeviceCheckResult.Name"/>.</summary>
		public string Name { get; }

		/// <summary>DeviceCase.Sequence; see <see cref="DeviceCheckResult.Sequence"/>.</summary>
		public int Sequence { get; }

		/// <summary>DeviceCase.Type: "Type" for a scalar type's round trip, "Operator" for an operator's translation.</summary>
		public string Kind { get; }
	}

	/// <summary>
	/// What the corpus recorded for one check - a row of DeviceCaseResults, with the check's own naming beside it - or, for a
	/// check whose statement lost its transaction and with it the right to record anything, the error that statement raised.
	/// </summary>
	public sealed class DeviceCheckResult
	{
		public DeviceCheckResult(int id, string name, int sequence, string kind, bool succeeded, string message)
		{
			ID = id;
			Name = name;
			Sequence = sequence;
			Kind = kind;
			Succeeded = succeeded;
			Message = message;
		}

		public int ID { get; }

		/// <summary>DeviceCase.Name: a scalar type's name for a type check, the corpus's mangled operator spelling for an operator check.</summary>
		public string Name { get; }

		/// <summary>DeviceCase.Sequence. Every ticket about this corpus names a check Name/Sequence, so a roll-up line carries both.</summary>
		public int Sequence { get; }

		public string Kind { get; }

		public bool Succeeded { get; }

		/// <summary>The recorded Results text: "Succeeded", or the error the check failed with, its innermost message first.</summary>
		public string Message { get; }

		/// <summary>How the tickets about this corpus name a check, so that a roll-up line can be looked up.</summary>
		public string Description => String.Format("{0} {1}/{2}", Kind, Name, Sequence);
	}

	/// <summary>
	/// One run of the device-coverage corpus against one device: which checks applied, what each of them recorded, and the
	/// roll-up a fixture reports.
	/// </summary>
	public sealed class DeviceCoverageCorpusRun
	{
		internal DeviceCoverageCorpusRun
		(
			string deviceName,
			List<DeviceCheck> applicable,
			List<DeviceCheckResult> results,
			List<string> escapes
		)
		{
			_deviceName = deviceName;
			_applicable = applicable;
			_results = results;
			_escapes = escapes;

			HashSet<int> recorded = new HashSet<int>();
			foreach (DeviceCheckResult result in results)
			{
				recorded.Add(result.ID);
				if (!result.Succeeded)
					_failures.Add(result);
			}
			foreach (DeviceCheck check in applicable)
				if (!recorded.Contains(check.ID))
					_unrecorded.Add(check);
		}

		private readonly string _deviceName;
		/// <summary>The device as the catalog names it, which is what the corpus wrote into its own rows.</summary>
		public string DeviceName => _deviceName;

		private readonly List<DeviceCheck> _applicable;
		/// <summary>Every check the applicability query decided applies to this device, in ascending ID order.</summary>
		public IReadOnlyList<DeviceCheck> Applicable => _applicable;

		private readonly List<DeviceCheckResult> _results;
		/// <summary>Every result row the run left in DeviceCaseResults for this device, and every check that lost its transaction, in ascending ID order.</summary>
		public IReadOnlyList<DeviceCheckResult> Results => _results;

		private readonly List<DeviceCheckResult> _failures = new List<DeviceCheckResult>();
		public IReadOnlyList<DeviceCheckResult> Failures => _failures;

		private readonly List<DeviceCheck> _unrecorded = new List<DeviceCheck>();
		/// <summary>
		/// The applicable checks that recorded nothing and did not say why. Empty is what makes the roll-up the whole truth rather than a tail:
		/// before the corpus was driven one check per statement, results written before the first server-side failure could
		/// go with the transaction that failure rolled back, and nothing said so.
		/// </summary>
		public IReadOnlyList<DeviceCheck> Unrecorded => _unrecorded;

		/// <summary>
		/// The same set as <see cref="Unrecorded"/> as bare ids, so that an assertion over it prints the checks rather than
		/// a list of objects.
		/// </summary>
		public IReadOnlyList<int> UnrecordedIDs
		{
			get
			{
				List<int> result = new List<int>();
				foreach (DeviceCheck check in _unrecorded)
					result.Add(check.ID);
				return result;
			}
		}

		private readonly List<string> _escapes;
		/// <summary>
		/// What a check's own statement raised past the corpus's error handling, one entry per statement that raised. The
		/// corpus records a failure itself and raises nothing, so an entry here is an error its handler could not catch -
		/// which, with the whole corpus in one statement, ended the run. A statement that reports a lost transaction is left
		/// out: its error is the check's result.
		/// </summary>
		public IReadOnlyList<string> Escapes => _escapes;

		/// <summary>How many applicable checks are of one kind - "Type" or "Operator".</summary>
		public int ApplicableOf(string kind)
		{
			int result = 0;
			foreach (DeviceCheck check in _applicable)
				if (check.Kind == kind)
					result++;
			return result;
		}

		/// <summary>The kinds the corpus has, in the order a report names them.</summary>
		private static readonly string[] Kinds = ["Type", "Operator"];

		/// <summary>
		/// The counts line: how many checks applied, how many recorded anything, and how many passed and failed, each
		/// broken down by kind. Without it "no other check failed" and "no other check was reported" read the same.
		/// </summary>
		public string Header
		{
			get
			{
				StringBuilder result = new StringBuilder();
				result.AppendFormat("{0}: {1} applicable device cases ({2})", _deviceName, _applicable.Count, Breakdown(KindsOf(_applicable)));
				result.AppendFormat(", {0} have a result", _results.Count);
				result.AppendFormat(", {0} succeeded, {1} failed", _results.Count - _failures.Count, _failures.Count);
				if (_failures.Count > 0)
					result.AppendFormat(" ({0})", Breakdown(KindsOf(_failures)));
				result.Append('.');
				return result.ToString();
			}
		}

		private static IEnumerable<string> KindsOf(IEnumerable<DeviceCheck> checks)
		{
			foreach (DeviceCheck check in checks)
				yield return check.Kind;
		}

		private static IEnumerable<string> KindsOf(IEnumerable<DeviceCheckResult> results)
		{
			foreach (DeviceCheckResult result in results)
				yield return result.Kind;
		}

		private static string Breakdown(IEnumerable<string> kinds)
		{
			Dictionary<string, int> counts = new Dictionary<string, int>();
			foreach (string kind in Kinds)
				counts.Add(kind, 0);
			foreach (string kind in kinds)
				counts[kind] = counts.TryGetValue(kind, out int count) ? count + 1 : 1;

			List<string> parts = new List<string>();
			foreach (KeyValuePair<string, int> entry in counts)
				parts.Add(String.Format("{0} {1}", entry.Value, entry.Key));
			return String.Join(", ", parts);
		}

		/// <summary>
		/// The whole report: the counts, one line per failed check in the shape the corpus's own script raised, and then
		/// what the run could not account for - the checks that recorded nothing, and the statements that raised.
		/// </summary>
		public string RollUp
		{
			get
			{
				StringBuilder result = new StringBuilder();
				result.Append(Header);
				foreach (DeviceCheckResult failure in _failures)
					result.AppendFormat("\r\nDevice Case {0} failed ({1}): {2}", failure.ID, failure.Description, failure.Message);
				if (_unrecorded.Count > 0)
				{
					result.AppendFormat("\r\n\r\nNo result was recorded for {0} of the {1} applicable device cases:", _unrecorded.Count, _applicable.Count);
					foreach (DeviceCheck check in _unrecorded)
						result.AppendFormat("\r\nDevice Case {0} ({1}) recorded nothing.", check.ID, check.Kind);
				}
				if (_escapes.Count > 0)
				{
					result.AppendFormat("\r\n\r\n{0} device case statements raised past the corpus's own error handling:", _escapes.Count);
					foreach (string escape in _escapes)
						result.AppendFormat("\r\n{0}", escape);
				}
				return result.ToString();
			}
		}
	}

	/// <summary>
	/// Runs the device-coverage corpus of TestFramework.Coverage.Devices against a device, one check per statement, and
	/// reads back what each check recorded. Shared by <see cref="LiveDeviceTest"/> and <see cref="LivePGSQLDeviceTest"/>,
	/// and by whatever fixture a future device brings.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <b>Why the driving loop is here rather than in D4.</b> The corpus records each check's outcome as a row of
	/// DeviceCaseResults - a table of the corpus library, held on a device - and writes it inside a D4 <c>try ... commit</c>,
	/// which is a nested transaction level and so reaches the database only when the outermost level commits. Run as one
	/// statement, which is what the library's own TestPGSQLDevice.d4 and TestMSSQLDevice.d4 do, the whole corpus is one
	/// transaction: a check that costs it, as a string SQL Server cannot convert to a number does, takes every active level
	/// with it, so result rows written before it can go
	/// with it, the table of applicable checks the run is walking can be emptied under it, and a later write that lands
	/// with no transaction open is discarded without a word
	/// (bug-a-device-write-with-no-transaction-is-silently-discarded). D4 cannot put each check in a statement of its own
	/// from inside the corpus: everything within one operator invocation is one transactional call, and Execute runs on the
	/// same process in the same transaction. The statement boundary has to come from the caller, which is this class.
	/// </para>
	/// <para>
	/// So the run is: PrepareApplicableDeviceCases in a statement of its own, so that its rows are committed and no later
	/// rollback can take them; this device's old results cleared in another; one <c>TestDevice(ObjectName(...), id)</c>
	/// statement per applicable check; and then the results read back. Measured 2026-12-10 against PostgreSQL 16.2: 936
	/// applicable checks and 936 results, where the single statement left two of them unrecorded.
	/// </para>
	/// <para>
	/// A check that costs its transaction can record nothing: the corpus handles the error and then writes its result row, and
	/// that write is refused with the rest of the work in a lost transaction. Its statement raises the failure that lost it, so
	/// the verdict is taken from there.
	/// </para>
	/// <para>
	/// The two scripts stay in the library, for Dataphoria and for a run by hand, and say at their top what they can and
	/// cannot report.
	/// </para>
	/// </remarks>
	public static class DeviceCoverageCorpus
	{
		/// <summary>The library holding the corpus, its applicability query and the TestDevice operator that runs one check.</summary>
		public const string LibraryName = "TestFramework.Coverage.Devices";

		/// <summary>What the corpus writes into Status for a check that passed; anything else is a failure.</summary>
		private const string SucceededStatus = "Succeeded";

		/// <summary>
		/// The owner of a failure family no ticket is going to end: the rule that the engine's answer is the specification, so
		/// that a check recording another one keeps it, unedited, and goes on failing.
		/// </summary>
		public const string EngineAnswerRule = "docs/modernization-plan.md#ws3-test-suite";

		/// <summary>
		/// The other rule that settles a failure family: a device answers a comparison, an order or a range by its database's
		/// rules. The check records D4's answer, the database gives its own, and that is the answer an application gets.
		/// </summary>
		public const string DatabaseAnswerRule = "docs/architecture/devices/whose-answer-a-device-gives.md";

		/// <summary>
		/// The twenty-seven checks <see cref="EngineAnswerRule"/> settles on every SQL device: each records an answer the
		/// engine does not give, so no device can pass it and agree with the engine. What only one device fails is in that
		/// device's own fixture.
		/// </summary>
		/// <remarks>
		/// The engine's answers were read from the engine itself on 2026-12-24. The numbers are the ids a run reports, which are
		/// assigned as the corpus is loaded and can move, so a pattern matches the message and never the id.
		/// </remarks>
		public static readonly (string Owner, Regex Pattern)[] SettledFailureFamilies =
		[
			(
				// 509, 724, 725, 770, 772, 773: D4 answers for a position or a length at or past the end of the text; it is no error.
				EngineAnswerRule,
				new Regex(@"failed to throw on (?:index|length) out of range", RegexOptions.CultureInvariant)
			),
			(
				// 922, 923, 931, 932: ToInteger of a fraction gives a whole number, not an error.
				EngineAnswerRule,
				new Regex(@"ToInteger\((?:Decimal|Money)\) failed to throw on", RegexOptions.CultureInvariant)
			),
			(
				// 918: the two texts ToGuid is expected to refuse are valid Guids.
				EngineAnswerRule,
				new Regex(@"ToGuid\(String\) failed to throw on non-Guid values", RegexOptions.CultureInvariant)
			),
			(
				// 146, 148, 798: the engine writes AM or PM and the checks record neither; 146 and 148 also contradict each other.
				EngineAnswerRule,
				new Regex(@"\.ReadAsString\([A-Za-z]+\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 170: the engine numbers Sunday 0 and the check numbers it 1.
				EngineAnswerRule,
				new Regex(@"System\.DayOfWeek\(DateTime\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 371: records that UserID("CASETEST") does not equal itself.
				EngineAnswerRule,
				new Regex(@"iEqual\(UserID,UserID\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 431, 552: an outer join leaves Integer1 nil in a row with no match, and the checks record the other side's value.
				EngineAnswerRule,
				new Regex(@"Specified i(?:Left|Right)Join\(table,table\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 558 to 561: 255 shifted right by 3 is 31 and the checks record 32.
				EngineAnswerRule,
				new Regex(@"iShiftRight\([A-Za-z]+,Integer\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 612: records 5 for LastPos(" Carbon", "East Carbon"), which is 4 - as 611 records for the same search.
				EngineAnswerRule,
				new Regex(@"LastPos\(String, String\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 717: records the name without the Object_ the engine puts in front of it.
				EngineAnswerRule,
				new Regex(@"NameFromGuid\(Guid\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 988: records "True" and "False" where the engine answers "true" and "false".
				EngineAnswerRule,
				new Regex(@"ToString\(Boolean\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 992: records the eight decimal places of the column, "1.00000000", where the engine answers "1".
				EngineAnswerRule,
				new Regex(@"ToString\(Decimal\) failed", RegexOptions.CultureInvariant)
			),
			(
				// 996: records "-1.00" where the engine answers "($1.00)".
				EngineAnswerRule,
				new Regex(@"ToString\(Money\) failed", RegexOptions.CultureInvariant)
			)
		];

		/// <summary>
		/// Runs every check the corpus decides applies to <paramref name="deviceName"/> and returns what each recorded. The
		/// name is the one the corpus's own scripts use - unqualified, resolved with ObjectName on a session whose default
		/// library is the corpus library, so that a device in any library the corpus requires is reachable.
		/// </summary>
		public static DeviceCoverageCorpusRun Run(TestServerInstance instance, string deviceName)
		{
			string device = String.Format("ObjectName('{0}')", deviceName);

			// Each of these is its own statement, and so its own implicit transaction: the applicable checks are committed
			// before any check can fail, which is the whole point of driving the corpus from here.
			Execute(instance, String.Format("PrepareApplicableDeviceCases({0});", device));
			Execute(instance, String.Format("delete DeviceCaseResults where DeviceName = {0};", device));

			List<DeviceCheck> applicable = ReadApplicable(instance, device, out string qualifiedDeviceName);
			List<string> escapes = RunEachCheck(instance, applicable, deviceName, out Dictionary<int, string> losses);
			List<DeviceCheckResult> results = ReadResults(instance, device);
			AddTheLosses(results, applicable, losses);

			return new DeviceCoverageCorpusRun(qualifiedDeviceName ?? deviceName, applicable, results, escapes);
		}

		/// <summary>Adds a failure for each check that recorded nothing because its statement lost the transaction.</summary>
		private static void AddTheLosses(List<DeviceCheckResult> results, List<DeviceCheck> applicable, Dictionary<int, string> losses)
		{
			HashSet<int> recorded = new HashSet<int>();
			foreach (DeviceCheckResult result in results)
				recorded.Add(result.ID);

			foreach (DeviceCheck check in applicable)
				if (!recorded.Contains(check.ID) && losses.TryGetValue(check.ID, out string message))
					results.Add(new DeviceCheckResult(check.ID, check.Name, check.Sequence, check.Kind, false, message));

			results.Sort((left, right) => left.ID.CompareTo(right.ID));
		}

		/// <summary>An error the way the corpus's own GetErrorDescription writes one: the innermost message first.</summary>
		private static string DescribeAsTheCorpusDoes(Exception exception)
		{
			List<string> messages = new List<string>();
			for (Exception current = exception; current != null; current = current.InnerException)
				messages.Insert(0, current.Message);
			return String.Join("\r\n----\r\n", messages);
		}

		/// <summary>
		/// The bargain every live device fixture strikes with the corpus, in one place because each of them strikes the
		/// same one: the run must account for every check that applied, both kinds of check must have applied, and what is
		/// left must still fail in the families the fixture records - so a family that is fixed is reported rather than
		/// quietly matching nothing. A failure in a family nothing here records is <em>not</em> asserted, deliberately: see
		/// the remarks on either fixture's own KnownFailureFamilies for why the set cannot be pinned to one server. The
		/// whole roll-up reaches the result either way, as a warning when the run is what the fixture recorded and in the
		/// failure otherwise, because the roll-up <em>is</em> the result of the run.
		/// </summary>
		/// <remarks>
		/// The first four are what make the roll-up readable as a result rather than as a tail. A report that accounts for
		/// fewer checks than applied cannot distinguish "no other check failed" from "no other check was reported", which
		/// is exactly what this pass was blind to while the whole corpus ran in one statement. And both kinds of check must
		/// apply: an applicability query that silently stops matching one kind is the defect
		/// debt-the-device-corpus-loses-the-results-before-its-first-failure found, and it had cost both fixtures every
		/// operator check the corpus holds. An escape is the same category as an unrecorded check and not a device failure,
		/// so it fails the run rather than reaching the warning the way an unrecorded failure message does: it is the
		/// harness losing a verdict, not the device giving a new answer.
		/// </remarks>
		/// <param name="server">How the fixture names the server it measured, for the assertion messages.</param>
		/// <param name="knownFailureFamilies">Each family with its owner: the ticket that will end it, or the rule that settles it, <see cref="EngineAnswerRule"/> or <see cref="DatabaseAnswerRule"/>.</param>
		public static void AssertTheRecordedFailureFamilies
		(
			DeviceCoverageCorpusRun run,
			string server,
			IEnumerable<(string Owner, Regex Pattern)> knownFailureFamilies
		)
		{
			string rollUp = run.RollUp;

			Assert.That
			(
				run.ApplicableOf("Type"), Is.GreaterThan(0),
				String.Format("no device case of kind Type applies to this device, so the corpus checked no type at all. Against {0}:\r\n{1}", server, rollUp)
			);
			Assert.That
			(
				run.ApplicableOf("Operator"), Is.GreaterThan(0),
				String.Format("no device case of kind Operator applies to this device, so the corpus checked no operator translation at all - which is what the applicability query did until debt-the-device-corpus-loses-the-results-before-its-first-failure. Against {0}:\r\n{1}", server, rollUp)
			);
			Assert.That
			(
				run.UnrecordedIDs, Is.Empty,
				String.Format("the corpus recorded no result for some of the device cases that apply to it, so the roll-up below is not the whole run. Against {0}:\r\n{1}", server, rollUp)
			);
			Assert.That
			(
				run.Escapes, Is.Empty,
				String.Format("a device case statement raised past the corpus's own error handling, so what that case found is not in the roll-up. Against {0}:\r\n{1}", server, rollUp)
			);

			if (run.Failures.Count == 0)
				Assert.Fail(String.Format("the corpus now runs to the end against {0}. Every recorded failure family has gone: record what it does now in the fixture, which is what the fixture is for.\r\n{1}", server, rollUp));

			foreach ((string owner, Regex pattern) in knownFailureFamilies)
				if (!pattern.IsMatch(rollUp))
					Assert.Fail(String.Format("known failure (owned by {0}): expected the roll-up to match \"{1}\", and it did not. Against {2} the corpus reported:\r\n{3}", owner, pattern, server, rollUp));

			Assert.Warn(String.Format("known failures against {0}:\r\n{1}", server, rollUp));
		}

		/// <summary>One D4 script on a session and process of its own, so that it is one statement and one transaction.</summary>
		private static void Execute(TestServerInstance instance, string script)
		{
			IServerSession session = Connect(instance);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript(script);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
		}

		/// <summary>
		/// A session whose default library is the corpus library: the corpus resolves its own tables and operators there,
		/// and ObjectName resolves a device in a library it requires.
		/// </summary>
		private static IServerSession Connect(TestServerInstance instance)
		{
			return instance.Server.Connect(new SessionInfo("Admin", String.Empty, LibraryName));
		}

		/// <summary>
		/// Every check the applicability query decided applies, in ascending ID order, and the catalog's own spelling of
		/// the device - taken from the rows rather than composed here, so that the report names the device the way the
		/// result rows in the database do.
		/// </summary>
		private static List<DeviceCheck> ReadApplicable(TestServerInstance instance, string device, out string qualifiedDeviceName)
		{
			List<DeviceCheck> result = new List<DeviceCheck>();
			string deviceName = null;
			ReadRows
			(
				instance,
				String.Format("(ApplicableDeviceCases where DeviceName = {0} over {{ ID, DeviceName, Type }}) join (DeviceCase over {{ ID, Name, Sequence }})", device),
				row =>
				{
					deviceName ??= Convert.ToString(row["DeviceName"]);
					result.Add(new DeviceCheck(Convert.ToInt32(row["ID"]), Convert.ToString(row["Name"]), Convert.ToInt32(row["Sequence"]), Convert.ToString(row["Type"])));
				}
			);
			result.Sort((left, right) => left.ID.CompareTo(right.ID));
			qualifiedDeviceName = deviceName;
			return result;
		}

		/// <summary>
		/// Every result row the run left for this device, with the check's own name and sequence beside it. Results is a
		/// SQLDevice.SQLText column, read through its representation accessor so that it arrives as a string: a bare
		/// select of such a column reaches the engine as a deferred stream instead.
		/// </summary>
		private static List<DeviceCheckResult> ReadResults(TestServerInstance instance, string device)
		{
			List<DeviceCheckResult> result = new List<DeviceCheckResult>();
			ReadRows
			(
				instance,
				String.Format
				(
					"("
						+ "(DeviceCaseResults where DeviceName = {0} rename {{ DeviceCase_ID ID }})"
						+ " join (DeviceCase over {{ ID, Name, Sequence, Type }})"
						+ ")"
						+ " {{ ID, Name, Sequence, Type, Status, IfNil(Results.ReadValue(), '') Message }}",
					device
				),
				row =>
					result.Add
					(
						new DeviceCheckResult
						(
							Convert.ToInt32(row["ID"]),
							Convert.ToString(row["Name"]),
							Convert.ToInt32(row["Sequence"]),
							Convert.ToString(row["Type"]),
							Convert.ToString(row["Status"]) == SucceededStatus,
							Convert.ToString(row["Message"])
						)
					)
			);
			result.Sort((left, right) => left.ID.CompareTo(right.ID));
			return result;
		}

		/// <summary>
		/// Opens a cursor over one D4 expression on a session whose default library is the corpus library, and hands each
		/// row to <paramref name="read"/>. Public because a fixture that asks the corpus a question of its own - which
		/// cases the applicability query decided apply, and why - needs the same session and the same resolution.
		/// </summary>
		public static void ReadRows(TestServerInstance instance, string expression, Action<IRow> read)
		{
			IServerSession session = Connect(instance);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor = process.OpenCursor(expression, null);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								read(row);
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
				instance.Server.Disconnect(session);
			}
		}

		/// <summary>
		/// One statement per check, on one session and process - a session each would cost nine hundred connections, and
		/// the transaction boundary is the statement rather than the session. A check whose error escapes the corpus's own
		/// handler is caught here and reported: with the whole corpus in one statement such an error ended the run, and
		/// every check after it was simply never reached.
		/// </summary>
		/// <param name="losses">For each check whose statement lost its transaction, by the check's ID, the error it raised.</param>
		private static List<string> RunEachCheck(TestServerInstance instance, List<DeviceCheck> applicable, string deviceName, out Dictionary<int, string> losses)
		{
			List<string> escapes = new List<string>();
			losses = new Dictionary<int, string>();
			IServerSession session = Connect(instance);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					foreach (DeviceCheck check in applicable)
					{
						try
						{
							process.ExecuteScript(String.Format("TestDevice(ObjectName('{0}'), {1});", deviceName, check.ID));
						}
						catch (Exception exception)
						{
							Exception loss = InProcessTestFixture.FindError(exception, (int)Device.DeviceException.Codes.TransactionFailure);
							if (loss != null)
								losses.Add(check.ID, DescribeAsTheCorpusDoes(loss));
							else
								escapes.Add(String.Format("Device Case {0} raised: {1}", check.ID, FrontendFixture.FlattenMessages(exception)));

							// A statement that raised can leave the process holding a transaction the device has already
							// thrown away, and the next statement's implicit transaction cannot begin over one. Once, not in
							// a loop: a rollback that raises is itself worth reporting rather than retrying.
							// NOTE: the only statements that raise on either configured device are those that lost their
							// transaction (measured 2026-12-24), and the engine has rolled every level back by then, so this
							// recovery is unexercised. Kept because the catch around it is not: without
							// it one escaping check would end the run and leave every later check unreported, which is the
							// defect this driver exists to remove. If a device ever does produce an escape, that run is the
							// first measurement of this path - read it rather than trusting it.
							try
							{
								if (process.InTransaction)
									process.RollbackTransaction();
							}
							catch (Exception rollbackFailure)
							{
								escapes.Add(String.Format("Device Case {0} left a transaction that would not roll back: {1}", check.ID, FrontendFixture.FlattenMessages(rollbackFailure)));
							}
						}
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
			return escapes;
		}
	}
}
