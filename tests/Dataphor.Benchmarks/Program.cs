/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.NoEmit;

using Perfolizer.Horology;

namespace DAE.Benchmarks
{
	/// <summary>
	/// The benchmark program's entry point and the BenchmarkDotNet configuration every measurement runs under.
	/// <see cref="EngineBenchmarks"/>, <see cref="CatalogLoadBenchmarks"/> and
	/// <see cref="ExpressionCompilationBenchmarks"/> hold the measurements themselves; README.md says how to run this and
	/// what a run costs, and docs/perf-baseline.md and docs/precompilation-research.md carry the numbers, one document per
	/// benchmark class (the last two classes share the second document, a section each).
	/// </summary>
	public static class Program
	{
		/// <summary>The folder under the build output root (artifacts/) that BenchmarkDotNet writes its export and logs to.</summary>
		/// <remarks>
		/// Inside artifacts/ rather than the BenchmarkDotNet.Artifacts/ folder it would otherwise create beside the working
		/// directory, because artifacts/ is already git-ignored: nothing new has to be ignored and a run leaves nothing in
		/// the tree.
		/// </remarks>
		public const string ArtifactsFolderName = "benchmarks";

		/// <summary>
		/// One warmup iteration and <see cref="IterationCount"/> measured ones, each one invocation of the benchmark.
		/// </summary>
		/// <remarks>
		/// BenchmarkDotNet's default job is built for operations measured in microseconds: it runs a pilot to find how many
		/// invocations fit in a time slice, then many warmup and measurement iterations. Every iteration here starts a
		/// Dataphor engine, which costs seconds, so the default job would run for a very long time and tell us nothing
		/// extra - hence <see cref="RunStrategy.Monitoring"/> with these counts stated outright. One warmup iteration is
		/// there to pay the one-off costs a process has on its first engine (assembly loading, the SQLite native library,
		/// the engine's lazily built tables) outside the measured set.
		/// </remarks>
		public const int WarmupCount = 1;

		// NOTE: EngineBenchmarks' four benchmarks at ten iterations cost about 100 seconds of wall clock on the slow machine
		// class, and CatalogLoadBenchmarks' eighteen cases at its own lower count cost most of the rest of the run
		// README.md records. The cost is proportional in both directions: if benchmarks are added or a count is raised and
		// a run grows past about ten minutes, it stops being agent-runnable and becomes a by-hand step, which
		// docs/perf-baseline.md and README.md would then have to say.
		/// <summary>
		/// How many measured iterations each benchmark of <see cref="EngineBenchmarks"/> runs; see
		/// <see cref="WarmupCount"/> for why the count is stated rather than found, and
		/// <see cref="CatalogLoadBenchmarks.IterationCount"/> and
		/// <see cref="ExpressionCompilationBenchmarks.IterationCount"/> for the two classes that state a different one.
		/// </summary>
		/// <remarks>
		/// Ten, not five: the two engine-start benchmarks vary by about a sixth of their mean between iterations on the
		/// slow machine class, and at five iterations BenchmarkDotNet's 99.9 % confidence interval came out wider than
		/// half the mean, which is too wide for a number anybody would compare against. Ten keeps the whole run near a hundred
		/// seconds of wall clock, which the README records.
		/// </remarks>
		public const int IterationCount = 10;

		/// <summary>What a run with no arguments does: every benchmark. BenchmarkDotNet would otherwise ask interactively, which a scripted or agent-driven run cannot answer.</summary>
		private static readonly string[] EveryBenchmark = ["--filter", "*"];

		/// <summary>Every benchmark class, in the order a run measures them, each with the measured iteration count it runs under.</summary>
		/// <remarks>
		/// <para>
		/// Named rather than discovered from the assembly, and paired with its count here rather than in a second place:
		/// a class added to the assembly and not to this list would run under no configuration at all, and a class added
		/// to a list of classes alone would silently inherit another class's count. A reader of a
		/// BenchmarkSwitcher.FromAssembly call would see neither.
		/// </para>
		/// <para>
		/// The order is measured rather than arbitrary. EngineBenchmarks stays first, which is the position its recorded
		/// numbers in docs/perf-baseline.md were taken in. ExpressionCompilationBenchmarks goes before
		/// CatalogLoadBenchmarks and not after it: its untimed setup work - a server start, a 30,000-row fill and a few
		/// hundred prepares - costs about 11 s in a fresh process and about 155 s in one that has already run the catalog
		/// class, which is 2 1/2 minutes of a run's wall clock for nothing. (Why is not chased down; the likeliest reason is
		/// the heap that eighteen catalog-loading cases leave behind, which every allocation afterwards pays for. The
		/// measured scans themselves move by only a few per cent, so what suffers is the clock rather than the numbers.)
		/// </para>
		/// </remarks>
		private static readonly (Type BenchmarkClass, int IterationCount)[] EveryBenchmarkClass =
			[
				(typeof(EngineBenchmarks), IterationCount),
				(typeof(ExpressionCompilationBenchmarks), ExpressionCompilationBenchmarks.IterationCount),
				(typeof(CatalogLoadBenchmarks), CatalogLoadBenchmarks.IterationCount)
			];

		public static int Main(string[] args)
		{
#if DEBUG
			// The validator in BenchmarkDotNet's default configuration warns about an unoptimized assembly, but it warns
			// among a lot of other output. A Debug number is not comparable with a Release one and docs/perf-baseline.md
			// keeps them in separate tables, so say it plainly before anything else is printed.
			Console.Error.WriteLine("This is a Debug build: its numbers belong in no baseline table. Build and run with -c Release.");
#endif

			string[] arguments = args.Length == 0 ? EveryBenchmark : args;
			List<Summary> summaries = new List<Summary>();
			try
			{
				if (PrintsSomethingInsteadOfRunning(arguments))
					// One switcher over every class, so that --list and --help print one answer rather than one per class.
					summaries.AddRange(BenchmarkSwitcher.FromTypes(Array.ConvertAll(EveryBenchmarkClass, entry => entry.BenchmarkClass)).Run(arguments, Configuration(IterationCount)));
				else
					// One switcher per class, because a configuration's job applies to every class the switcher is given
					// and the classes run different counts; each states its own. A filter that matches nothing in one of
					// them is not a failure - the check below counts what all of them measured.
					foreach ((Type benchmarkClass, int iterationCount) in EveryBenchmarkClass)
						try
						{
							// Before and after, so that no class is ever measured with the expression-compilation prototype on:
							// ExpressionCompilationBenchmarks is the only class that turns it on, its switches are process-wide,
							// and a setup of its own that failed before its cleanup ran would otherwise leave them set.
							ExpressionCompilationBenchmarks.TurnThePrototypeOff();
							summaries.AddRange(BenchmarkSwitcher.FromTypes([benchmarkClass]).Run(arguments, Configuration(iterationCount)));
						}
						finally
						{
							// Its server, its catalog and its 30,000-row table go as soon as its own cases are over, rather than
							// at the end of the run: a class measured after it should not be measured beside them.
							ExpressionCompilationBenchmarks.DisposeTheSharedServer();
						}
			}
			finally
			{
				// The templates CatalogLoadBenchmarks built are shared by every case at their size, so no global cleanup
				// could dispose them; here is the first point at which the run is over. Before the process-exit handler
				// that removes the run directory, so that a run leaves nothing behind that it could have removed.
				CatalogLoadBenchmarks.DisposeTheTemplates();
			}

			int measured = 0;
			bool failed = false;
			foreach (Summary summary in summaries)
			{
				if (summary.HasCriticalValidationErrors)
					failed = true;
				foreach (BenchmarkReport report in summary.Reports)
				{
					measured++;
					if (!report.Success)
						failed = true;
				}
			}

			// A benchmark whose iterations threw is reported in the summary and would otherwise leave the process exiting 0,
			// which is how a half-failed run gets published. Nothing measured at all - a filter that matched nothing - is a
			// failure for the same reason, unless the arguments asked BenchmarkDotNet to print something rather than to run
			// anything: --list and --help measure nothing by design, and the line below recommends --list.
			if (measured == 0 && !PrintsSomethingInsteadOfRunning(args))
			{
				Console.Error.WriteLine("No benchmark ran. Check the filter: DAE.Benchmarks --list flat shows the names.");
				failed = true;
			}

			return failed ? 1 : 0;
		}

		/// <summary>The switches BenchmarkDotNet answers by printing something and running nothing, so that a run which asked for one of them is not a failed run.</summary>
		private static readonly string[] SwitchesThatPrintInsteadOfRunning = ["--list", "--help", "-h", "--version", "--info"];

		private static bool PrintsSomethingInsteadOfRunning(string[] args)
		{
			foreach (string arg in args)
				foreach (string name in SwitchesThatPrintInsteadOfRunning)
					if (String.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
						return true;
			return false;
		}

		/// <summary>
		/// The configuration: the default one's columns, loggers and exporters, this program's job, and an artifacts path
		/// inside artifacts/.
		/// </summary>
		/// <remarks>
		/// The iteration count is a parameter rather than a constant because the three benchmark classes want different
		/// ones, and a configuration's job applies to every class the switcher it is given runs. <see cref="Main"/> is
		/// where that is arranged.
		/// </remarks>
		private static IConfig Configuration(int iterationCount)
		{
			Job job =
				Job.Default
					// An in-process toolchain, and not optional. By default BenchmarkDotNet generates a project per
					// benchmark and builds it with the SDK; a generated project under this repository inherits
					// Directory.Build.props, which switches the SDK's default compile items off (uncompiled files sit
					// beside compiled ones in this codebase) and redirects ArtifactsPath - so the generated project
					// compiles nothing and the run fails in a way that looks like a BenchmarkDotNet defect. An in-process
					// toolchain generates and builds nothing. It costs nothing here either: every iteration starts an
					// engine, so process-level isolation would buy little, and the engine still has some process-wide
					// static state in any case (the object-id counter was part of it until
					// bug-object-id-counter-is-process-wide gave each engine a generator of its own).
					.WithToolchain(InProcessNoEmitToolchain.Instance)
					.WithStrategy(RunStrategy.Monitoring)
					.WithWarmupCount(WarmupCount)
					.WithIterationCount(iterationCount)
					// One invocation per iteration, so that an iteration is exactly one engine's life and the iteration
					// setup and cleanup run once around it. BenchmarkDotNet requires the invocation count to be a multiple
					// of the unroll factor, so both are 1.
					.WithInvocationCount(1)
					.WithUnrollFactor(1);

			return
				ManualConfig.Create(DefaultConfig.Instance)
					.AddJob(job)
					// Milliseconds, stated rather than chosen: BenchmarkDotNet scales a summary's time column to its
					// smallest mean, so one sub-millisecond case would print every other mean in that summary as six
					// figures of microseconds. The published tables are in milliseconds and the exports are carried into
					// them by hand, so the unit has to be the same in every run.
					.WithSummaryStyle(SummaryStyle.Default.WithTimeUnit(TimeUnit.Millisecond))
					.WithArtifactsPath(Path.Combine(BenchmarkEnvironment.ArtifactsDirectory, ArtifactsFolderName));
		}
	}
}
