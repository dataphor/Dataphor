/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Text;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>One check of the device-coverage corpus that the applicability query decided applies to a device.</summary>
	public sealed class DeviceCheck
	{
		public DeviceCheck(int id, string kind)
		{
			ID = id;
			Kind = kind;
		}

		/// <summary>The corpus's DeviceCase.ID, which is what TestDevice takes.</summary>
		public int ID { get; }

		/// <summary>DeviceCase.Type: "Type" for a scalar type's round trip, "Operator" for an operator's translation.</summary>
		public string Kind { get; }
	}

	/// <summary>What the corpus recorded for one check - a row of DeviceCaseResults, with the check's own naming beside it.</summary>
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

		/// <summary>The recorded Results text: "Succeeded", or the error the check failed with.</summary>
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
		/// <summary>Every result row the run left in DeviceCaseResults for this device, in ascending ID order.</summary>
		public IReadOnlyList<DeviceCheckResult> Results => _results;

		private readonly List<DeviceCheckResult> _failures = new List<DeviceCheckResult>();
		public IReadOnlyList<DeviceCheckResult> Failures => _failures;

		private readonly List<DeviceCheck> _unrecorded = new List<DeviceCheck>();
		/// <summary>
		/// The applicable checks that recorded nothing. Empty is what makes the roll-up the whole truth rather than a tail:
		/// before the corpus was driven one check per statement, results written before the first server-side failure could
		/// go with the transaction that failure rolled back, and nothing said so.
		/// </summary>
		public IReadOnlyList<DeviceCheck> Unrecorded => _unrecorded;

		private readonly List<string> _escapes;
		/// <summary>
		/// What a check's own statement raised past the corpus's error handling, one entry per statement that raised. The
		/// corpus records a failure itself and raises nothing, so an entry here is an error its handler could not catch -
		/// which, with the whole corpus in one statement, ended the run.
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
				result.AppendFormat(", {0} recorded a result", _results.Count);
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
	/// transaction: a check that fails on the server takes that transaction with it - on PostgreSQL every server error is a
	/// transaction failure, and the engine then rolls back every active level - so result rows written before it can go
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
			List<string> escapes = RunEachCheck(instance, applicable, deviceName);
			List<DeviceCheckResult> results = ReadResults(instance, device);

			return new DeviceCoverageCorpusRun(qualifiedDeviceName ?? deviceName, applicable, results, escapes);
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
				String.Format("ApplicableDeviceCases where DeviceName = {0} over {{ ID, DeviceName, Type }}", device),
				row =>
				{
					deviceName ??= Convert.ToString(row["DeviceName"]);
					result.Add(new DeviceCheck(Convert.ToInt32(row["ID"]), Convert.ToString(row["Type"])));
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
		private static List<string> RunEachCheck(TestServerInstance instance, List<DeviceCheck> applicable, string deviceName)
		{
			List<string> escapes = new List<string>();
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
							escapes.Add(String.Format("Device Case {0} raised: {1}", check.ID, FrontendFixture.FlattenMessages(exception)));

							// A statement that raised can leave the process holding a transaction the device has already
							// thrown away, and the next statement's implicit transaction cannot begin over one. Once, not in
							// a loop: a rollback that raises is itself worth reporting rather than retrying.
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
