/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Globalization;

using BenchmarkDotNet.Attributes;

namespace DAE.Benchmarks
{
	using Alphora.Dataphor.DAE;
	using Alphora.Dataphor.DAE.Runtime.Data;

	/// <summary>
	/// What reading a column by name costs the interpreter: one scan of a table on the in-memory device, through a
	/// restriction and an extend that read thirteen columns a row, and a bare scan of the same table in the same run, which
	/// is what the cursor costs with no expression in it. docs/perf-baseline.md carries the numbers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A class of its own for the reason <see cref="CatalogLoadBenchmarks"/> is one: a run produces one summary and therefore
	/// one markdown export per benchmark class, and the pair of figures below goes into a table of its own.
	/// </para>
	/// <para>
	/// <b>Why it exists.</b> <c>StackColumnReferenceNode</c> is the plan node behind every column name read out of a row in a
	/// stack slot, and it used to resolve that column by name on every execution - a lock and some four allocations per
	/// column read per row, which docs/precompilation-research.md measured at 0.28 to 0.36 microseconds a read inside a
	/// prototype that has since been reverted. <c>remember-a-columns-position-per-row-type</c> made the node remember the
	/// index per row type instead, and this class is the before-and-after that measurement owed on the interpreter itself.
	/// It is the same table, the same expressions and the same row count the reverted prototype was measured against, so the
	/// two are comparable; what it is not is three arms, because there is only one evaluation path again.
	/// </para>
	/// <para>
	/// <b>One shared server, not one per iteration.</b> The four <see cref="EngineBenchmarks"/> measure an engine coming up,
	/// so each of their iterations needs a cold one; this class measures a scan on a warm engine, so a cold one would be the
	/// wrong engine - the same reason <see cref="CatalogLoadBenchmarks"/>' three warm measurements share one. The two cases
	/// share the server, the catalog and the filled table, which neither writes to and both scan identically; each prepares
	/// its own plans in its global setup, on a session whose plan cache is off, and unprepares them in its cleanup. Sharing
	/// is also what keeps the class affordable: a global setup runs once per case, so a server and a 30,000-row fill of its
	/// own per case would be two of each.
	/// </para>
	/// <para>
	/// <b>What keeps the numbers honest.</b> Every iteration counts the rows it read and sums one integer column of them, and
	/// raises unless both match what <see cref="ComputeTheExpectations"/> works out in C# from the same arithmetic the D4
	/// does. So an iteration that silently did less work fails instead of publishing a faster number, and an engine change
	/// that answered differently fails instead of publishing a wrong one.
	/// </para>
	/// </remarks>
	public class ColumnReferenceBenchmarks
	{
		/// <summary>
		/// How many measured iterations each case here runs, instead of <see cref="Program.IterationCount"/>'s ten.
		/// </summary>
		/// <remarks>
		/// Fifteen, which is more than either other class rather than fewer, because what this class has to resolve is
		/// smaller than what they measure: the difference between two runs of the same case, against a run-to-run spread on
		/// this machine class that docs/perf-baseline.md records at 12 to 16 per cent. An iteration is a scan on a server the
		/// setup has already started - a fraction of a second, not the seconds an engine start costs - so fifteen of them in
		/// each of two cases is seconds of wall clock, and the narrower confidence interval is what a reader needs to tell a
		/// gain from noise.
		/// </remarks>
		public const int IterationCount = 15;

		/// <summary>The table the scan reads, on the in-memory device.</summary>
		private const string ScanTableName = "BenchScan";

		/// <summary>
		/// How many rows <see cref="FillScript"/> inserts.
		/// </summary>
		/// <remarks>
		/// Scalar expression evaluation is a per-row cost, so the row count is what decides whether this measures the
		/// expressions or the fixed costs around them, and it is chosen the way <see cref="EngineBenchmarks.MixRowCount"/>
		/// was: large enough that BenchmarkDotNet's 100 ms minimum iteration is cleared in every case (it warns below that,
		/// and the absence of the warning is the check), small enough that an iteration is a fraction of a second. Measured
		/// on the slow machine class in Release: at 20,000 rows the bare scan came in at 73 to 80 ms and BenchmarkDotNet
		/// warned; at 30,000 it is about 120 ms and nothing warns. The fill - one insert statement per row - is the largest
		/// part of the untimed setup this class pays once per run. It needs the in-memory device's row cap lifted; see
		/// <see cref="EngineBenchmarks.LiftTheMemoryDeviceRowCapScript"/>. Changing this number invalidates every recorded
		/// number for this class: re-record, do not compare.
		/// </remarks>
		public const int ScanRowCount = 30000;

		/// <summary>
		/// The table and its rows. The columns the predicate reads are deliberately not the key: a restriction on a key column
		/// would be served by an index seek instead of being evaluated per row, and then there would be nothing to measure.
		/// </summary>
		/// <remarks>
		/// Filled a row at a time, which is slow and does not matter - it is in the global setup, which BenchmarkDotNet does
		/// not time. The two moduli are coprime and smaller than the row count, so Y and Z take every value in their range
		/// many times and are equal on some rows and not on others; <see cref="ComputeTheExpectations"/> is the C# that works
		/// out what the predicate below keeps, and the two must say the same thing.
		/// </remarks>
		private static readonly string FillScript =
			String.Format
			(
				CultureInfo.InvariantCulture,
@"create table {0} in System.Temp {{ ID : Integer, X : Integer, Y : Integer, Z : Integer, key {{ ID }} }};

for var LIndex := 1 to {1} do
	insert row {{ LIndex ID, LIndex X, LIndex mod 97 Y, LIndex mod 89 Z }} into {0};
",
				ScanTableName,
				ScanRowCount
			);

		/// <summary>
		/// The measured expression: one scan of the table through a restriction and an extend.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The predicate is 25 plan nodes and the extend's column expression 7, and between them they read a column thirteen
		/// times a row - ten in the predicate and three in the extend - which is what makes this a measurement of the column
		/// read rather than of the cursor. It is deliberately the expression the reverted prototype was measured against, so
		/// that docs/precompilation-research.md's figures and this class's are figures for the same work.
		/// </para>
		/// <para>
		/// Every term is parenthesized outright rather than left to D4's precedence, because the shape of the tree is what is
		/// being measured and a reader should not have to re-derive it. The restriction and the extend are in one statement,
		/// and so in one scan, because they are two sites in one plan rather than two measurements.
		/// </para>
		/// <para>
		/// Nothing here is nilable and nothing can overflow at these magnitudes, so every row takes the same branches.
		/// </para>
		/// </remarks>
		private static readonly string ScanWithExpressionsExpression =
			String.Format
			(
				CultureInfo.InvariantCulture,
				"select {0} where (X > 10) and (Y <> Z) and ((X + Y) > Z) and not (Z > (X * 2)) and ((-Z) <= Y) add {{ ((X * 2) + Y) - Z Computed }}",
				ScanTableName
			);

		/// <summary>The same scan with no expression in it at all, which is what the cursor, the device and the row marshalling cost on their own.</summary>
		/// <remarks>
		/// Without it the measurement above could only be compared with another run of itself, and nothing could say what
		/// share of a scan the expressions are - which is the number that decides whether a column read is worth attention.
		/// It is also the control on a before-and-after: a change that moved both figures moved something other than the
		/// expressions.
		/// </remarks>
		private static readonly string BareScanExpression = String.Format(CultureInfo.InvariantCulture, "select {0}", ScanTableName);

		/// <summary>The column each scan reads and sums, so that the row is materialized and the extend's expression is evaluated.</summary>
		private const string ComputedColumnName = "Computed";

		private const string BareScanColumnName = "X";

		#region The server, the table and the prepared plans

		// One server, one catalog and one filled table for both cases of this class, built by the first case's global setup
		// and therefore not disposable by a global cleanup - that runs after each case, and the next case needs it.
		// Program.Main disposes it once this class's cases are over, as it does CatalogLoadBenchmarks' templates, which is
		// before the process-exit handler that removes the run directory.
		private static BenchmarkServerInstance _instance;

		private static IServerSession _session;

		private static IServerProcess _process;

		/// <summary>Builds the server and fills its table if this run has not done it yet, and returns the shared process either way.</summary>
		/// <remarks>
		/// The session's plan cache is off: a cached plan is reused as it was compiled, which is a thing to measure in its own
		/// right and not here, and with the cache off every prepare below is a real compile.
		/// </remarks>
		private static IServerProcess EnsureTheSharedServer()
		{
			if (_process == null)
			{
				BenchmarkServerInstance instance = new BenchmarkServerInstance(nameof(ColumnReferenceBenchmarks));
				try
				{
					instance.Server.Start();
					instance.ExecuteScript(EngineBenchmarks.LiftTheMemoryDeviceRowCapScript);
					instance.ExecuteScript(FillScript);

					SessionInfo sessionInfo = new SessionInfo(BenchmarkServerInstance.DefaultUserID, BenchmarkServerInstance.DefaultPassword);
					sessionInfo.UsePlanCache = false;
					IServerSession session = instance.Connect(sessionInfo);
					_process = session.StartProcess(new ProcessInfo(session.SessionInfo));
					_session = session;
					_instance = instance;
				}
				catch
				{
					instance.Dispose();
					throw;
				}
			}
			return _process;
		}

		/// <summary>
		/// Stops and deletes the shared server, if this run built one. Called by <see cref="Program.Main"/> after each class
		/// it runs, so that nothing of this class's - neither a server nor a 30,000-row table - is still there while another
		/// class is measured.
		/// </summary>
		public static void DisposeTheSharedServer()
		{
			IServerProcess process = _process;
			IServerSession session = _session;
			BenchmarkServerInstance instance = _instance;
			_process = null;
			_session = null;
			_instance = null;
			try
			{
				if ((session != null) && (process != null))
					session.StopProcess(process);
			}
			finally
			{
				try
				{
					if ((instance != null) && (session != null))
						instance.Server.Disconnect(session);
				}
				finally
				{
					if (instance != null)
						instance.Dispose();
				}
			}
		}

		private IServerExpressionPlan _scanWithExpressions;

		private IRow _rowOfTheScanWithExpressions;

		private int _computedColumnIndex;

		private IServerExpressionPlan _bareScan;

		private IRow _rowOfTheBareScan;

		private int _bareScanColumnIndex;

		/// <summary>What the restricted scan must read, and the sum of its computed column; see <see cref="ComputeTheExpectations"/>.</summary>
		private int _expectedRows;

		private long _expectedChecksum;

		/// <summary>
		/// Prepares the two plans - and, for the first case of the run, builds the server and fills the table. All of it is
		/// outside every measured region. What is measured is what <see cref="ScanWithARestrictionAndAnExtend"/> and
		/// <see cref="BareScan"/> then do with those plans.
		/// </summary>
		[GlobalSetup]
		public void PrepareThePlans()
		{
			EnsureTheSharedServer();

			ComputeTheExpectations(out _expectedRows, out _expectedChecksum);
			Report("expectations", String.Format(CultureInfo.InvariantCulture, "{0} rows of {1}, checksum {2}", _expectedRows, ScanRowCount, _expectedChecksum));

			_scanWithExpressions = PrepareAndCheck(ScanWithExpressionsExpression);
			_bareScan = PrepareAndCheck(BareScanExpression);

			// Requested once rather than per iteration: a row belongs to a plan, and allocating one per iteration would put an
			// allocation this measurement is not about inside the measured region.
			_rowOfTheScanWithExpressions = _scanWithExpressions.RequestRow();
			_computedColumnIndex = _rowOfTheScanWithExpressions.DataType.Columns.IndexOf(ComputedColumnName);
			_rowOfTheBareScan = _bareScan.RequestRow();
			_bareScanColumnIndex = _rowOfTheBareScan.DataType.Columns.IndexOf(BareScanColumnName);
			if ((_computedColumnIndex < 0) || (_bareScanColumnIndex < 0))
				throw new InvalidOperationException("A prepared scan does not expose the column the benchmark reads.");
		}

		/// <summary>Unprepares this case's plans; the shared server outlives both cases.</summary>
		[GlobalCleanup]
		public void ReleaseThePlans()
		{
			IServerProcess process = _process;
			if (process == null)
				return;

			try
			{
				ReleaseThePlan(process, ref _scanWithExpressions, ref _rowOfTheScanWithExpressions);
			}
			finally
			{
				ReleaseThePlan(process, ref _bareScan, ref _rowOfTheBareScan);
			}
		}

		private static void ReleaseThePlan(IServerProcess process, ref IServerExpressionPlan plan, ref IRow row)
		{
			IServerExpressionPlan thePlan = plan;
			IRow theRow = row;
			plan = null;
			row = null;
			if (thePlan == null)
				return;

			try
			{
				if (theRow != null)
					thePlan.ReleaseRow(theRow);
			}
			finally
			{
				process.UnprepareExpression(thePlan);
			}
		}

		private static IServerExpressionPlan PrepareAndCheck(string expression)
		{
			IServerExpressionPlan plan = _process.PrepareExpression(expression, null);
			try
			{
				plan.CheckCompiled();
			}
			catch
			{
				_process.UnprepareExpression(plan);
				throw;
			}
			return plan;
		}

		#endregion

		#region The measurements

		/// <summary>
		/// One scan of the table through the restriction and the extend, read to the last row through a cursor. This is the
		/// measurement: 32 plan nodes a row, thirteen of them a column read.
		/// </summary>
		[Benchmark]
		public void ScanWithARestrictionAndAnExtend()
		{
			CheckTheScan(Scan(_scanWithExpressions, _rowOfTheScanWithExpressions, _computedColumnIndex), _expectedRows, _expectedChecksum);
		}

		/// <summary>
		/// The same table scanned with no expression in it, which is the cursor's, the device's and the row marshalling's own
		/// cost. Subtracting it from the measurement above is what says how much of a scan the expressions are.
		/// </summary>
		[Benchmark]
		public void BareScan()
		{
			CheckTheScan(Scan(_bareScan, _rowOfTheBareScan, _bareScanColumnIndex), ScanRowCount, BareScanChecksum);
		}

		/// <summary>The sum of X over every row the fill inserts - the bare scan's checksum, which is the sum of 1 to the row count.</summary>
		private const long BareScanChecksum = ((long)ScanRowCount * (ScanRowCount + 1)) / 2;

		/// <summary>Reads every row of the plan's cursor, returning how many there were and the sum of the one column it reads.</summary>
		private static (int Rows, long Checksum) Scan(IServerExpressionPlan plan, IRow row, int columnIndex)
		{
			int rows = 0;
			long checksum = 0;
			IServerCursor cursor = plan.Open(null);
			try
			{
				while (cursor.Next())
				{
					cursor.Select(row);
					rows++;
					checksum += (int)row[columnIndex];
				}
			}
			finally
			{
				plan.Close(cursor);
			}
			return (rows, checksum);
		}

		/// <summary>
		/// Raises unless the scan read the rows it was meant to and they summed to what they were meant to, so that an
		/// iteration which did less work, or an evaluation path which answered differently, fails instead of publishing a
		/// number.
		/// </summary>
		private static void CheckTheScan((int Rows, long Checksum) scan, int expectedRows, long expectedChecksum)
		{
			if (scan.Rows != expectedRows)
				throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "The scan read {0} rows, not {1}.", scan.Rows, expectedRows));
			if (scan.Checksum != expectedChecksum)
				throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "The scan summed to {0}, not {1}.", scan.Checksum, expectedChecksum));
		}

		/// <summary>
		/// How many rows <see cref="ScanWithExpressionsExpression"/>'s predicate keeps, and what its extend column sums to
		/// over them, worked out here in C# so that the check on every iteration is independent of the engine.
		/// </summary>
		/// <remarks>
		/// This is the D4 of that expression and of <see cref="FillScript"/>, transcribed. The two must be read against each
		/// other whenever either changes: D4's mod and C#'s % agree on non-negative operands, which is all this uses. An
		/// expectation computed by asking the engine instead would be vacuous - an engine that answered wrongly would be
		/// checked against its own wrong answer.
		/// </remarks>
		private static void ComputeTheExpectations(out int rows, out long checksum)
		{
			rows = 0;
			checksum = 0;
			for (int index = 1; index <= ScanRowCount; index++)
			{
				int x = index;
				int y = index % 97;
				int z = index % 89;
				if ((x > 10) && (y != z) && ((x + y) > z) && !(z > (x * 2)) && ((-z) <= y))
				{
					rows++;
					checksum += ((x * 2) + y) - z;
				}
			}
		}

		/// <summary>
		/// One line of what BenchmarkDotNet's summary cannot hold, printed from the setup and never from a measured region;
		/// docs/perf-baseline.md carries it the way it carries the summary itself.
		/// </summary>
		private static void Report(string what, string value)
		{
			Console.Out.WriteLine("[{0}] {1}: {2}", nameof(ColumnReferenceBenchmarks), what, value);
		}

		#endregion
	}
}
