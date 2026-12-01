/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Globalization;
using System.Reflection;

using BenchmarkDotNet.Attributes;

namespace DAE.Benchmarks
{
	using Alphora.Dataphor.DAE;
	using Alphora.Dataphor.DAE.Runtime.Data;

	/// <summary>
	/// What WS14's scalar expression compilation prototype is worth: one scan of a table on the in-memory device, through a
	/// restriction and an extend, measured three ways - interpreted, compiled, and compiled without the column-index hoist -
	/// and a bare scan of the same table in each arm, which is the cursor's own cost with no expression in it.
	/// docs/precompilation-research.md carries the numbers and the recommendation they are for.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A class of its own for the reason <see cref="CatalogLoadBenchmarks"/> is one: a run produces one summary and therefore
	/// one markdown export per benchmark class, and these numbers go into docs/precompilation-research.md as prototype
	/// numbers, in a table with nothing else in it. They are not a tripwire on the shipped engine, which is what
	/// docs/perf-baseline.md holds, and the prototype is off in every build - so they must never be carried into that
	/// document.
	/// </para>
	/// <para>
	/// <b>The three arms.</b> The prototype does two separable things: it replaces a subtree of plan nodes with one delegate,
	/// which removes a PlanNode.Execute frame per node, and its compiled column read memoizes the column index that
	/// StackColumnReferenceNode otherwise resolves by name on every row. The second is worth taking on its own - it needs no
	/// code generation at all - so a measurement that reported only one number could not tell a recommendation worth a
	/// redesign from one worth a small ticket. <see cref="Arm.CompiledWithoutTheHoist"/> is what separates them: it compiles
	/// the same subtrees and reads columns exactly the way the interpreter does, so the difference between it and
	/// <see cref="Arm.Interpreted"/> is the dispatch saving alone, and the difference between it and
	/// <see cref="Arm.Compiled"/> is the hoist alone.
	/// </para>
	/// <para>
	/// <b>Why the switches are set in the global setup.</b> The prototype reads them while a plan is being prepared and a
	/// prepared plan keeps whichever arm compiled it, so an arm that flipped a switch after preparing would measure the other
	/// arm. The setup sets them before it prepares anything, and the compiled-subtree count then proves what each arm did:
	/// nought in the interpreted arm and positive in the two compiled ones, checked rather than assumed, because two arms
	/// that quietly compiled the same thing would be one measurement published as two.
	/// </para>
	/// <para>
	/// <b>One shared server, not one per iteration.</b> The four <see cref="EngineBenchmarks"/> measure an engine coming up,
	/// so each of their iterations needs a cold one; this class measures a scan on a warm engine, so a cold one would be the
	/// wrong engine - the same reason <see cref="CatalogLoadBenchmarks"/>' three warm measurements share one. What the
	/// per-iteration rule is really protecting against here is a plan prepared in one arm being executed in another, and no
	/// plan is shared: every case prepares its own in its global setup, with this arm's switches already set, and unprepares
	/// them in its cleanup, on a session whose plan cache is off. What the six cases do share is the server, the catalog and
	/// the filled table, which no case writes to and all three arms must scan identically anyway.
	/// </para>
	/// <para>
	/// Sharing is also what keeps this class affordable, and that is measured rather than assumed: a global setup runs once
	/// per case, so a server and a 30,000-row fill of its own per case would be six of each - 29 s of the 50 s this class
	/// took that way. One shared server makes it 11 s of about 31 s. The untimed work is worth that attention because most of
	/// this class's wall clock is in it: the six measured cases themselves are only about 21 s.
	/// <see cref="Program.EveryBenchmarkClass"/> records the other half of the same finding - that the same untimed work
	/// costs about 155 s in a process that has already run <see cref="CatalogLoadBenchmarks"/>, which is why this class is
	/// measured before it rather than after.
	/// </para>
	/// <para>
	/// <b>What keeps the numbers honest.</b> Every iteration of every arm counts the rows it read and sums one integer column
	/// of them, and raises unless both match what <see cref="ComputeTheExpectations"/> works out in C# from the same
	/// arithmetic the D4 does. So an iteration that silently did less work fails instead of publishing a faster number, and
	/// an arm whose evaluation path answered differently fails instead of publishing a wrong one - which is the only check
	/// anywhere on the compiled-without-the-hoist form, that form being research-expression-compilation-spike's own addition
	/// to the prototype rather than something the equivalence fixture covers.
	/// </para>
	/// </remarks>
	public class ExpressionCompilationBenchmarks
	{
		/// <summary>
		/// How many measured iterations each case here runs, instead of <see cref="Program.IterationCount"/>'s ten.
		/// </summary>
		/// <remarks>
		/// Fifteen, which is more than either other class rather than fewer, because what this class has to resolve is
		/// smaller than what they measure: the difference between two arms, against a run-to-run spread on this machine class
		/// that docs/perf-baseline.md records at 12 to 16 per cent. An iteration is a scan on a server the setup has already
		/// started - a fraction of a second, not the seconds an engine start costs - so fifteen of them in each of three arms
		/// is seconds of wall clock, and the narrower confidence interval is what a reader needs to tell a gain from noise.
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
		/// warned about all three of its cases; at 30,000 it is about 120 ms and nothing warns, with the expression scan at
		/// 200 to 390 ms depending on the arm. The fill - one insert statement per row - is the largest part of the eleven
		/// seconds of untimed setup this class pays once per run. It needs the in-memory device's row cap lifted; see
		/// <see cref="EngineBenchmarks.LiftTheMemoryDeviceRowCapScript"/>. Changing this number invalidates every recorded
		/// number for this class: re-record, do not compare.
		/// </remarks>
		public const int ScanRowCount = 30000;

		/// <summary>
		/// The table and its rows. The columns the predicate reads are deliberately not the key: a restriction on a key column
		/// would be served by an index seek instead of being evaluated per row, and then there would be nothing to compile.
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
		/// The predicate is 25 plan nodes and the extend's column expression 7, and between them they use nine of the
		/// prototype's sixteen eligible node types - the two leaves, both Boolean connectives and the negation, four of the
		/// six integer comparisons, and three of the four integer arithmetic operations. It is deliberately larger than the
		/// smallest predicate that would show something: what the prototype removes is a per-node cost, so a predicate of
		/// three nodes would measure mostly the cursor.
		/// </para>
		/// <para>
		/// Every term is parenthesized outright rather than left to D4's precedence, because the shape of the tree is what is
		/// being measured and a reader should not have to re-derive it. The restriction and the extend are in one statement,
		/// and so in one scan, because they are two sites in one plan rather than two measurements: the report says what each
		/// contributes by node count, not by a second benchmark.
		/// </para>
		/// <para>
		/// Nothing here is nilable and nothing can overflow at these magnitudes, so the compiled and interpreted forms take
		/// the same branches on every row. That is the point: this measures what the two paths cost for the same work, and the
		/// equivalence fixture CompiledScalarExpressionTest in tests/DAE.Server.Tests is what asks whether they agree in
		/// general.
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
		/// Without it the arms could only be compared with each other, and the report could not say what share of a query's
		/// time the expressions are - which is the number that decides whether a faster evaluator is worth having. It is
		/// measured in all three arms on purpose: it compiles nothing in any of them, so the three figures are a control, and
		/// three figures that differ would say the arms differ in something other than the compiled subtrees.
		/// </remarks>
		private static readonly string BareScanExpression = String.Format(CultureInfo.InvariantCulture, "select {0}", ScanTableName);

		/// <summary>The column each scan reads and sums, so that the row is materialized and the extend's expression is evaluated.</summary>
		private const string ComputedColumnName = "Computed";

		private const string BareScanColumnName = "X";

		/// <summary>Which evaluation path the current case measures; see the remarks on this class.</summary>
		public enum Arm
		{
			/// <summary>The shipped engine: the prototype's switch off, so every node is executed by PlanNode.Execute.</summary>
			Interpreted,

			/// <summary>Compiled, but reading columns the way the interpreter does - the dispatch saving with the hoist taken out of it.</summary>
			CompiledWithoutTheHoist,

			/// <summary>The prototype as it stands: compiled, with the column index memoized on the row type.</summary>
			Compiled
		}

		[Params(Arm.Interpreted, Arm.CompiledWithoutTheHoist, Arm.Compiled)]
		public Arm MeasuredArm;

		#region The server, the table and the prepared plans

		// One server, one catalog and one filled table for every case of this class, built by the first case's global setup
		// and therefore not disposable by a global cleanup - that runs after each case, and the next case needs it.
		// Program.Main disposes it once the run is over, as it does CatalogLoadBenchmarks' templates, which is before the
		// process-exit handler that removes the run directory. The remarks on this class say what is shared and what is not.
		private static BenchmarkServerInstance _instance;

		private static IServerSession _session;

		private static IServerProcess _process;

		/// <summary>Builds the server and fills its table if this run has not done it yet, and returns the shared process either way.</summary>
		/// <remarks>
		/// The session's plan cache is off: a cached plan is reused as it was compiled, which is a thing to measure in its own
		/// right and not here, and with the cache off every prepare below is a real compile - which is what the prepare-time
		/// figures need, and what stops a plan compiled in one arm from being handed to another.
		/// </remarks>
		private static IServerProcess EnsureTheSharedServer()
		{
			if (_process == null)
			{
				BenchmarkServerInstance instance = new BenchmarkServerInstance(nameof(ExpressionCompilationBenchmarks));
				try
				{
					instance.Server.Start();
					instance.ExecuteScript(EngineBenchmarks.LiftTheMemoryDeviceRowCapScript);
					instance.ExecuteScript(FillScript);

					SessionInfo sessionInfo = new SessionInfo(DefaultUserID, DefaultPassword);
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
		/// Stops and deletes the shared server, if this run built one, and puts the prototype's switches back to their
		/// defaults. Called by <see cref="Program.Main"/> after each class it runs, so that nothing of this class's - neither
		/// a server, nor a 30,000-row table, nor a switch - is still there while another class is measured.
		/// </summary>
		/// <remarks>
		/// The switches are reset here as well as in the global cleanup because a setup that threw before its cleanup ran
		/// would otherwise leave the prototype on for the rest of the process - and this class is the only thing in the
		/// program that ever turns it on.
		/// </remarks>
		public static void DisposeTheSharedServer()
		{
			TurnThePrototypeOff();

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

		/// <summary>
		/// Puts the prototype's switches back to their defaults - off, and the hoist on where it is compiled at all.
		/// </summary>
		/// <remarks>
		/// Public because <see cref="Program.Main"/> calls it before every class it runs, this being the only class in the
		/// program that ever turns the prototype on and the switches being process-wide. A class measured with the prototype
		/// on by accident would publish a number of something nothing in the product does.
		/// </remarks>
		public static void TurnThePrototypeOff()
		{
			Prototype.SetTheSwitches(false, true);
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
		/// Sets this arm's switches and prepares the two plans - and, for the first case of the run, builds the server and
		/// fills the table. All of it is outside every measured region. What is measured is what
		/// <see cref="ScanWithARestrictionAndAnExtend"/> and <see cref="BareScan"/> then do with those plans.
		/// </summary>
		[GlobalSetup]
		public void PrepareThePlansOfThisArm()
		{
			// Off while the table is filled, whatever the arm is: the fill's own insert statements are not what is being
			// measured, and compiling them would put their subtrees in the count this setup checks below.
			TurnThePrototypeOff();
			EnsureTheSharedServer();

			ComputeTheExpectations(out _expectedRows, out _expectedChecksum);
			Report("expectations", String.Format(CultureInfo.InvariantCulture, "{0} rows of {1}, checksum {2}", _expectedRows, ScanRowCount, _expectedChecksum));

			switch (MeasuredArm)
			{
				case Arm.Interpreted:
					Prototype.SetTheSwitches(false, true);
					break;

				case Arm.CompiledWithoutTheHoist:
					Prototype.SetTheSwitches(true, false);
					break;

				case Arm.Compiled:
					Prototype.SetTheSwitches(true, true);
					break;

				default:
					throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "No arm {0}.", MeasuredArm));
			}

			if (MeasuredArm == Arm.Compiled)
				ReportTheMemoHitRate();

			ReportThePrepareCost();

			Prototype.ResetCompiledSubtreeCount();
			_scanWithExpressions = PrepareAndCheck(ScanWithExpressionsExpression);
			_bareScan = PrepareAndCheck(BareScanExpression);
			CheckTheArmCompiledWhatItShould(Prototype.CompiledSubtreeCount);

			// Requested once rather than per iteration: a row belongs to a plan, and allocating one per iteration would put an
			// allocation this measurement is not about inside the measured region.
			_rowOfTheScanWithExpressions = _scanWithExpressions.RequestRow();
			_computedColumnIndex = _rowOfTheScanWithExpressions.DataType.Columns.IndexOf(ComputedColumnName);
			_rowOfTheBareScan = _bareScan.RequestRow();
			_bareScanColumnIndex = _rowOfTheBareScan.DataType.Columns.IndexOf(BareScanColumnName);
			if ((_computedColumnIndex < 0) || (_bareScanColumnIndex < 0))
				throw new InvalidOperationException("A prepared scan does not expose the column the benchmark reads.");
		}

		/// <summary>Unprepares this case's plans and leaves the prototype off; the shared server outlives every case.</summary>
		[GlobalCleanup]
		public void ReleaseThePlansOfThisArm()
		{
			TurnThePrototypeOff();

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

		#endregion

		#region The measurements

		/// <summary>
		/// One scan of the table through the restriction and the extend, read to the last row through a cursor. This is the
		/// measurement: the arms differ in how the 32 plan nodes of those two expressions are evaluated and in nothing else.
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
		/// expectation computed by asking the engine instead would be vacuous - a compiled path that answered wrongly would
		/// be checked against its own wrong answer.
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

		#endregion

		#region What the summary cannot hold: the compiled count, the prepare cost and the memo's hit rate

		public const string DefaultUserID = "Admin";

		public const string DefaultPassword = "";

		private IServerExpressionPlan PrepareAndCheck(string expression)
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

		/// <summary>
		/// Raises unless this arm compiled what it was supposed to: nothing in the interpreted arm, and something in the two
		/// compiled ones.
		/// </summary>
		/// <remarks>
		/// A compiled arm whose count came out nought would be the interpreted arm measured twice and published as two
		/// numbers, which is the one way this whole measurement could tell a lie without anything looking wrong. Two subtrees
		/// are expected - the restriction's predicate and the extend's column expression - and the count is reported rather
		/// than asserted exactly, so that a change in the eligibility set shows up as a different number in the report
		/// instead of as a failed run.
		/// </remarks>
		private void CheckTheArmCompiledWhatItShould(long compiled)
		{
			Report("compiled subtrees", compiled.ToString(CultureInfo.InvariantCulture));

			if ((MeasuredArm == Arm.Interpreted) && (compiled != 0))
				throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "The interpreted arm compiled {0} subtrees; it must compile none.", compiled));
			if ((MeasuredArm != Arm.Interpreted) && (compiled == 0))
				throw new InvalidOperationException("A compiled arm compiled no subtree at all, so it would measure the interpreter and report it as the compiled path.");
		}

		/// <summary>How many times each statement is prepared for the prepare-cost figures below.</summary>
		/// <remarks>
		/// One prepare is a sample of something that costs tens of microseconds, so it is mostly noise; twenty of them cost
		/// a few milliseconds of setup and give a mean worth printing. The interesting column is OptimizeTime, which is where
		/// building the delegates lands.
		/// </remarks>
		private const int PrepareSampleCount = 20;

		/// <summary>
		/// What preparing each of the two statements costs in this arm, as the engine reports it: CompileTime, OptimizeTime
		/// and PrepareTime, averaged over <see cref="PrepareSampleCount"/> prepares with the plan cache off.
		/// </summary>
		/// <remarks>
		/// The cost of the prototype is paid here, once per plan-cache miss, and the gain is paid back per row - so a report
		/// that quoted only the per-row gain would be arguing for the prototype from one half of its ledger. No BindingTime
		/// column: PlanStatistics.BindingTime is documented as no longer used and all of it is reported as OptimizeTime
		/// (src/engine/DAE/CLI.cs).
		/// </remarks>
		private void ReportThePrepareCost()
		{
			foreach (string expression in new string[] { ScanWithExpressionsExpression, BareScanExpression })
			{
				double compile = 0;
				double optimize = 0;
				double prepare = 0;
				for (int sample = 0; sample < PrepareSampleCount; sample++)
				{
					IServerExpressionPlan plan = PrepareAndCheck(expression);
					try
					{
						PlanStatistics statistics = plan.PlanStatistics;
						compile += statistics.CompileTime.TotalMilliseconds;
						optimize += statistics.OptimizeTime.TotalMilliseconds;
						prepare += statistics.PrepareTime.TotalMilliseconds;
					}
					finally
					{
						_process.UnprepareExpression(plan);
					}
				}

				Report
				(
					"prepare",
					String.Format
					(
						CultureInfo.InvariantCulture,
						"compile {0:N3} ms, optimize {1:N3} ms, prepare {2:N3} ms, mean of {3}  {4}",
						compile / PrepareSampleCount,
						optimize / PrepareSampleCount,
						prepare / PrepareSampleCount,
						PrepareSampleCount,
						expression
					)
				);
			}
		}

		/// <summary>
		/// How often the hoisted column-index memo finds the row type it last resolved against, measured on one unmeasured
		/// scan with counting on and its own plan, which is then thrown away.
		/// </summary>
		/// <remarks>
		/// The memo holds one entry per compiled column reference, matched by reference on the row type, so it pays only where
		/// the type of the row arriving at a site is the same instance row after row. The NOTE on CompiledScalarNode's
		/// ColumnBindingCache says a site fed rows whose type is built per row would miss every time and be slower than the
		/// plain lookup, and that the hit rate was unmeasured; this is the measurement, and a hit rate near one is what makes
		/// the hoist's contribution below worth reading as the hoist's. Counting is off again before anything is prepared for
		/// measurement.
		/// </remarks>
		private void ReportTheMemoHitRate()
		{
			Prototype.ResetColumnBindingStatistics();
			Prototype.CountColumnBindings = true;
			try
			{
				IServerExpressionPlan plan = PrepareAndCheck(ScanWithExpressionsExpression);
				try
				{
					IRow row = plan.RequestRow();
					try
					{
						Scan(plan, row, row.DataType.Columns.IndexOf(ComputedColumnName));
					}
					finally
					{
						plan.ReleaseRow(row);
					}
				}
				finally
				{
					_process.UnprepareExpression(plan);
				}
			}
			finally
			{
				Prototype.CountColumnBindings = false;
			}

			long hits = Prototype.ColumnBindingHits;
			long misses = Prototype.ColumnBindingMisses;
			Report
			(
				"column-index memo, one scan",
				String.Format
				(
					CultureInfo.InvariantCulture,
					"{0} hits, {1} misses{2}",
					hits,
					misses,
					(hits + misses) == 0 ? "" : String.Format(CultureInfo.InvariantCulture, ", {0:P2} hit rate", hits / (double)(hits + misses))
				)
			);
			Prototype.ResetColumnBindingStatistics();
		}

		/// <summary>
		/// One line of what BenchmarkDotNet's summary cannot hold, printed from the setup and never from a measured region;
		/// docs/precompilation-research.md carries these the way it carries <see cref="CatalogLoadBenchmarks"/>' own.
		/// </summary>
		private void Report(string what, string value)
		{
			Console.Out.WriteLine("[{0}] {1}: {2}", MeasuredArm, what, value);
		}

		#endregion

		#region Reaching the prototype

		/// <summary>
		/// The prototype's switches and counters, which are internal to the engine assembly and reached by reflection, as
		/// CompiledScalarExpressionTest in tests/DAE.Server.Tests reaches them.
		/// </summary>
		/// <remarks>
		/// Reflection rather than InternalsVisibleTo on purpose: the prototype is deliberately unreachable from outside the
		/// engine, so that no custom C# extension can build against something a recommendation may delete, and a measurement
		/// program is not a reason to open it. The accessor is a copy of that fixture's because the two are in different
		/// assemblies and neither is a library; it is small, and every member it reads is named in one place here.
		/// </remarks>
		private static class Prototype
		{
			private const string TypeName = "Alphora.Dataphor.DAE.Runtime.Instructions.CompiledScalarNode";

			private static readonly Type _type =
				typeof(Alphora.Dataphor.DAE.Runtime.Instructions.PlanNode).Assembly.GetType(TypeName, true);

			private static readonly PropertyInfo _enabled = Property("Enabled");
			private static readonly PropertyInfo _hoistColumnIndex = Property("HoistColumnIndex");
			private static readonly PropertyInfo _countColumnBindings = Property("CountColumnBindings");
			private static readonly PropertyInfo _compiledSubtreeCount = Property("CompiledSubtreeCount");
			private static readonly PropertyInfo _columnBindingHits = Property("ColumnBindingHits");
			private static readonly PropertyInfo _columnBindingMisses = Property("ColumnBindingMisses");
			private static readonly MethodInfo _resetCompiledSubtreeCount = Method("ResetCompiledSubtreeCount");
			private static readonly MethodInfo _resetColumnBindingStatistics = Method("ResetColumnBindingStatistics");

			private static PropertyInfo Property(string name)
			{
				return Member(_type.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic), name);
			}

			private static MethodInfo Method(string name)
			{
				return Member(_type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic), name);
			}

			private static T Member<T>(T member, string name) where T : class
			{
				if (member == null)
					throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "{0} has no static {1}; the prototype's switches or counters were renamed, and this program measures nothing until it is pointed at the new ones.", TypeName, name));
				return member;
			}

			/// <summary>Sets both switches in the order a reader expects to find them, and nothing else: an arm is exactly this pair.</summary>
			public static void SetTheSwitches(bool enabled, bool hoistColumnIndex)
			{
				_enabled.SetValue(null, enabled);
				_hoistColumnIndex.SetValue(null, hoistColumnIndex);
			}

			public static bool CountColumnBindings
			{
				set { _countColumnBindings.SetValue(null, value); }
			}

			public static long CompiledSubtreeCount
			{
				get { return (long)_compiledSubtreeCount.GetValue(null); }
			}

			public static long ColumnBindingHits
			{
				get { return (long)_columnBindingHits.GetValue(null); }
			}

			public static long ColumnBindingMisses
			{
				get { return (long)_columnBindingMisses.GetValue(null); }
			}

			public static void ResetCompiledSubtreeCount()
			{
				_resetCompiledSubtreeCount.Invoke(null, null);
			}

			public static void ResetColumnBindingStatistics()
			{
				_resetColumnBindingStatistics.Invoke(null, null);
			}
		}

		#endregion
	}
}
