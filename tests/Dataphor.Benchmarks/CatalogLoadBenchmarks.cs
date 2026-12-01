/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

using BenchmarkDotNet.Attributes;

namespace DAE.Benchmarks
{
	using Alphora.Dataphor.DAE;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Server;

	/// <summary>
	/// What a realistic catalog costs: a warm start on one, first and second use of every object in it, and the cost of
	/// preparing a fixed set of statements against it with the plan cache off and on. These answer the first of WS14's
	/// questions - how much time a prebuilt "catalog assembly" could win - and docs/precompilation-research.md carries
	/// their numbers and the answer.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A class of its own rather than more methods on <see cref="EngineBenchmarks"/>, for the reason that class is one
	/// class: a run produces one summary and therefore one markdown export per benchmark class, and these numbers are
	/// carried into a different document (docs/precompilation-research.md) from that class's (docs/perf-baseline.md), so
	/// they want a summary and an export of their own.
	/// </para>
	/// <para>
	/// It also wants a different job: <see cref="IterationCount"/> says why, and <see cref="Program.Main"/> is where one
	/// class gets a job of its own - it runs a BenchmarkDotNet switcher per class, because a configuration's job applies
	/// to every class that switcher is given.
	/// </para>
	/// <para>
	/// Loading is lazy: a server that starts on an existing catalog resolves only the core system objects and reads every
	/// other object from the store on first use, by parsing and executing the <c>create</c> script stored for it
	/// (ServerCatalogDeviceSession.LoadCatalogObject, and LoadPersistentObject beneath it). So a warm start is expected to
	/// be close to the empty-catalog warm start docs/perf-baseline.md records however large the catalog is, and the cost a
	/// catalog assembly would remove shows up in the first-use sweep instead. Each measurement below says which part of
	/// that it holds.
	/// </para>
	/// </remarks>
	public class CatalogLoadBenchmarks
	{
		/// <summary>
		/// How many measured iterations each case here runs, instead of <see cref="Program.IterationCount"/>'s ten.
		/// </summary>
		/// <remarks>
		/// Five, because there are eighteen cases - six measurements at each of the three catalog sizes
		/// (<see cref="SmallCatalog"/> and its siblings) - and three of them cost a second apiece on top of an untimed
		/// server start. At ten iterations this class alone would take longer than the whole program is meant to, and the
		/// wall clock README.md records is what that count is chosen against. Five rather than three because
		/// BenchmarkDotNet's Error column is half a 99.9 % interval, which at three measurements is some thirty times the
		/// standard error and so comes out wider than the mean it belongs to; at five it is a few times the standard
		/// deviation, which is a number a reader can use. The quantities here are large and systematic - a sweep that loads
		/// every object against the same sweep that loads none - so five is enough to see them.
		/// </remarks>
		public const int IterationCount = 5;

		#region The realistic catalog

		/// <summary>
		/// The libraries this repository ships that a Frontend application actually needs, plus the three data-shaped
		/// samples. Every template instance gets a copy of these folders and registers them.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Deliberately not Sample.Pubs, Sample.Demo, Sample.Forum or Sample.Shipping: each names MSSQLDevice as a
		/// requisite and needs a live SQL Server, and nothing in this program may need a database server. Deliberately not
		/// Sample.Components either: it and the three samples here both bring in a library declaring an operator named
		/// GetNextGenerator, and one instance holding both sets makes a sample's beginscript fail to compile on the
		/// ambiguity. docs/contributing/running-the-samples.md records both facts.
		/// </para>
		/// <para>
		/// TestFramework is here because TestFramework.Controls requires it. SimpleDevice is here because Sample.Rental's
		/// device class comes from it, and it is not in <see cref="RegistrationScript"/> because Frontend requires it:
		/// registering a library registers its requisites, and registering an already-registered library fails outright.
		/// Every name here has to be a folder of the runtime layout, which is what BenchmarkEnvironment.CopyLibraries
		/// checks.
		/// </para>
		/// </remarks>
		private static readonly string[] LibraryNames =
			[
				"Frontend",
				"SimpleDevice",
				"Security",
				"System.Internet",
				"TestFramework",
				"TestFramework.Controls",
				"Sample.Rental",
				"Sample.DetailAdd",
				"Sample.Forms"
			];

		/// <summary>
		/// What the template instance runs to register that set, in one place so that the next person to change it can see
		/// what the published numbers were measured against.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The order is not free. Sample.Rental's shipped documents are the "...Completed" ones and its shipped Register
		/// document is empty, so the library's own CopyCompleted script has to run before the copied Register can, and the
		/// current library has to be set around both calls because Frontend.ExecuteScript does not change it and those
		/// scripts name operators unqualified and create their table variables in whatever library is current.
		/// docs/contributing/running-the-samples.md explains all three, and the test library's own SetupSampleApplications
		/// document is the by-hand equivalent of this script.
		/// </para>
		/// <para>
		/// This is not that document, for two reasons: it registers SimpleDevice itself, which Frontend has already
		/// brought in by the time it would run here, and it adds twelve Frontend applications and two tables of rows,
		/// which are data rather than catalog objects and so are weight a catalog measurement does not want.
		/// </para>
		/// <para>
		/// A half-finished template is not the catalog the numbers claim, so nothing here is tolerant: an error ends the
		/// script, which fails the global setup, which ends the run.
		/// </para>
		/// </remarks>
		private const string RegistrationScript =
@"RegisterLibrary('Frontend');
RegisterLibrary('Security');
RegisterLibrary('System.Internet');
RegisterLibrary('TestFramework.Controls');
RegisterLibrary('Sample.Rental');
SetLibrary('Sample.Rental');
Frontend.ExecuteScript('Sample.Rental', 'CopyCompleted');
Frontend.ExecuteScript('Sample.Rental', 'Register');
SetLibrary('General');
RegisterLibrary('Sample.DetailAdd');
RegisterLibrary('Sample.Forms');
";

		/// <summary>The three catalog sizes measured, as group counts; <see cref="GroupCount"/> says what a group is.</summary>
		/// <remarks>
		/// Three sizes rather than one, so that the report can say whether the cost of an object is flat or rising rather
		/// than quoting one catalog's total. Ten, forty and a hundred and twenty groups are 50, 200 and 600 named catalog
		/// objects on top of the shipped set - enough of the whole to see, and small enough that the largest template
		/// still builds in seconds.
		/// </remarks>
		public const int SmallCatalog = 10;
		public const int MediumCatalog = 40;
		public const int LargeCatalog = 120;

		/// <summary>
		/// How many groups of generated objects the catalog being measured holds. One group is a data table with a key and
		/// an order, a lookup table with a key, a reference between them, a view joining them and an operator - five named
		/// catalog objects, the shape an application's own library has.
		/// </summary>
		/// <remarks>
		/// This is the only part of the catalog whose size can be chosen: the rest is what this repository ships. The
		/// generated block is this repository's own invention, so that no application's schema, library names or counts
		/// reach a public document. Changing this number, or <see cref="GeneratedCatalogScript"/>, invalidates every
		/// recorded number here: re-record, do not compare.
		/// </remarks>
		[Params(SmallCatalog, MediumCatalog, LargeCatalog)]
		public int GroupCount;

		/// <summary>
		/// The generated block, in one place beside its reasoning, as <see cref="EngineBenchmarks"/> keeps the mix's D4.
		/// </summary>
		/// <remarks>
		/// It is created in General, the library a server creates for exactly this - objects that belong to no shipped
		/// library. General is not a system library, so its objects are persisted and loaded lazily like any
		/// application's, which is the property this measurement needs; inventing a library of its own would put the .d4l
		/// descriptor format into a benchmark for nothing. The tables are on the default device, which is the in-memory
		/// one, because what is being measured is the catalog object and not the rows.
		/// </remarks>
		private static string GeneratedCatalogScript(int groupCount)
		{
			StringBuilder result = new StringBuilder();
			for (int group = 1; group <= groupCount; group++)
			{
				result.AppendFormat(CultureInfo.InvariantCulture, "create table BenchGroup{0} {{ Group_ID : Integer, Label : String, key {{ Group_ID }} }};\r\n", group);
				result.AppendFormat(CultureInfo.InvariantCulture, "create table BenchData{0} {{ ID : Integer, Group_ID : Integer, Name : String, Amount : Integer, key {{ ID }}, order {{ Name }} }};\r\n", group);
				result.AppendFormat(CultureInfo.InvariantCulture, "create reference BenchData{0}_BenchGroup{0} BenchData{0} {{ Group_ID }} references BenchGroup{0} {{ Group_ID }};\r\n", group);
				result.AppendFormat(CultureInfo.InvariantCulture, "create view BenchView{0} BenchData{0} join BenchGroup{0};\r\n", group);
				result.AppendFormat(CultureInfo.InvariantCulture, "create operator BenchOperator{0}(const AValue : Integer) : Integer begin result := AValue + {0}; end;\r\n", group);
			}
			return result.ToString();
		}

		#endregion

		#region The statement set and the sweep

		/// <summary>
		/// The statements <see cref="PrepareWithoutPlanCache"/> and <see cref="PrepareWithPlanCache"/> prepare, in one
		/// place with the reasoning beside them.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Six shapes, one of each an application prepares: a base table select, a restriction, a view with a join in it,
		/// an extend, an aggregate, and a call of a D4 operator. They name group 1 of the generated block, which every
		/// size has, so that the set is the same statement text at every catalog size and the three sizes' numbers are
		/// comparable.
		/// </para>
		/// <para>
		/// Not one of them creates a session object, and that is load-bearing: a session caches plans only while
		/// UsePlanCache is set, Server.PlanCacheSize is above zero and the session has no non-generated session objects
		/// (ServerSession.AddCachedPlan), so a set that created a session table would measure the uncached path in both
		/// arms and the two arms would come out the same.
		/// </para>
		/// </remarks>
		private static readonly string[] PreparedStatements =
			[
				"select BenchData1",
				"select BenchData1 where ID = 5",
				"select BenchView1 where Amount > 0",
				"select BenchData1 add { Amount * 2 Doubled }",
				"select BenchData1 group by { Group_ID } add { Count() DataRows, Sum(Amount) Total }",
				"BenchOperator1(7)"
			];

		/// <summary>The expression the sweeps evaluate once per object, and the name of its parameter.</summary>
		/// <remarks>
		/// System.Script resolves its argument through the compiler's catalog identifier resolution, which is what drives
		/// ServerCatalogDeviceSession.ResolveName into LoadCatalogObject for an object that is not loaded yet - so
		/// evaluating this once per object is a first use of every object. ScriptCatalog() would not do: it emits from the
		/// in-memory catalog and so sees only what is already loaded.
		///
		/// It is prepared once and evaluated with a parameter rather than compiled once per object, so that the compile of
		/// the sweep's own expression is not in either sweep's number.
		/// </remarks>
		private const string SweepExpression = "Script(ASpecifier)";

		private const string SweepParameterName = "ASpecifier";

		#endregion

		#region The template cache

		/// <summary>One catalog size, built once and shared by every case measured at that size.</summary>
		private sealed class RealisticCatalog
		{
			public RealisticCatalog(int groupCount, BenchmarkServerInstance template)
			{
				GroupCount = groupCount;
				Template = template;
			}

			public readonly int GroupCount;

			/// <summary>The stopped instance every iteration copies. Never started again: a start writes to the catalog it reads.</summary>
			public readonly BenchmarkServerInstance Template;

			/// <summary>Every catalog object's rooted name, in the order the sweeps visit them.</summary>
			/// <remarks>
			/// Rooted, because resolution of an unrooted name is limited to the current library and its requisites, and
			/// these objects are spread over nine libraries that no one library requires.
			/// </remarks>
			public string[] ObjectNames;

			/// <summary>What Script() returned for each of <see cref="ObjectNames"/>, for <see cref="ParseEveryObjectScript"/> to parse.</summary>
			public string[] ObjectScripts;

			/// <summary>How many characters a sweep of this catalog emits, which is the floor every measured sweep checks itself against.</summary>
			public int SweptCharacters;
		}

		// A template is built once per size and used by every case at that size, so it cannot be disposed by a global
		// cleanup - that runs after each case, and a later case needs it. Program.Main disposes them once the run is over
		// instead, which is before the process-exit handler that removes the run directory, so a run leaves nothing behind
		// that it could have removed.
		private static readonly Dictionary<int, RealisticCatalog> _catalogs = new Dictionary<int, RealisticCatalog>();

		private static RealisticCatalog CatalogOfSize(int groupCount)
		{
			RealisticCatalog result;
			if (!_catalogs.TryGetValue(groupCount, out result))
			{
				result = BuildTheTemplate(groupCount);
				_catalogs.Add(groupCount, result);
			}
			return result;
		}

		/// <summary>Disposes every template this run built. Called by <see cref="Program.Main"/> once the run is over.</summary>
		public static void DisposeTheTemplates()
		{
			List<RealisticCatalog> catalogs = new List<RealisticCatalog>(_catalogs.Values);
			_catalogs.Clear();
			foreach (RealisticCatalog catalog in catalogs)
				catalog.Template.Dispose();
		}

		/// <summary>
		/// Builds one size's template and measures the build: registering the libraries and running the generated block is
		/// wall clock that BenchmarkDotNet does not time, so the program prints it and README.md and the research document
		/// say what it was, lest a run's cost be read as the sum of the published means.
		/// </summary>
		private static RealisticCatalog BuildTheTemplate(int groupCount)
		{
			Stopwatch watch = Stopwatch.StartNew();
			BenchmarkServerInstance template = new BenchmarkServerInstance(String.Format(CultureInfo.InvariantCulture, "Template-{0}", groupCount), LibraryNames);
			try
			{
				template.Server.Start();
				try
				{
					template.ExecuteScript(RegistrationScript);
					template.ExecuteScript(GeneratedCatalogScript(groupCount));
				}
				finally
				{
					template.Server.Stop();
				}
			}
			catch
			{
				template.Dispose();
				throw;
			}
			watch.Stop();

			RealisticCatalog result = new RealisticCatalog(groupCount, template);
			Report(result, "template build", String.Format(CultureInfo.InvariantCulture, "{0:N1} s", watch.Elapsed.TotalSeconds));
			SurveyTheCatalog(result);
			return result;
		}

		/// <summary>
		/// Everything about one size that the report needs and BenchmarkDotNet cannot say: the object counts, the list of
		/// objects the sweeps visit, the scripts they emit, and the per-statement plan statistics with the plan cache off
		/// and on.
		/// </summary>
		/// <remarks>
		/// Done on a throwaway copy of the template rather than on the template itself, so that the template stays a
		/// catalog with nothing loaded - which is what every iteration measures against.
		/// </remarks>
		private static void SurveyTheCatalog(RealisticCatalog catalog)
		{
			using (BenchmarkServerInstance survey = new BenchmarkServerInstance(String.Format(CultureInfo.InvariantCulture, "Survey-{0}", catalog.GroupCount), catalog.Template))
			{
				survey.Server.Start();
				OnAProcess
				(
					survey,
					NewSessionInfo(true),
					process =>
					{
						CountTheObjects(catalog, process);
						CollectTheObjects(catalog, process);
					}
				);

				// After the collection above, which loaded every object: a prepare measured on a catalog with objects
				// still to load would be measuring the load, which the two sweeps measure instead.
				ReportThePlanStatistics(catalog, survey, false);
				ReportThePlanStatistics(catalog, survey, true);
			}
		}

		/// <summary>What the catalog holds: the count the research document quotes, and a breakdown by object type.</summary>
		private static void CountTheObjects(RealisticCatalog catalog, IServerProcess process)
		{
			Report(catalog, "Count(Objects)", Evaluate(process, "Count(Objects)").ToString(CultureInfo.InvariantCulture));
			Report(catalog, "Count(CatalogObjects)", Evaluate(process, "Count(CatalogObjects)").ToString(CultureInfo.InvariantCulture));

			List<string> counts = new List<string>();
			ForEachRow
			(
				process,
				"select Objects group by { Type } add { Count() ObjectCount }",
				row => counts.Add(String.Format(CultureInfo.InvariantCulture, "{0} {1}", (string)row["Type"], (int)row["ObjectCount"]))
			);
			counts.Sort(StringComparer.Ordinal);
			Report(catalog, "Objects by type", String.Join(", ", counts));
		}

		/// <summary>
		/// The objects the sweeps visit and the script each one emits, gathered once so that a sweep is a fixed amount of
		/// work at a fixed size and <see cref="ParseEveryObjectScript"/> has the same text to parse.
		/// </summary>
		/// <remarks>
		/// <para>
		/// An object whose script the emitter refuses is left out and counted rather than failing the survey: what the
		/// sweeps measure is the cost of loading what can be loaded, and an object the emitter refuses would otherwise end
		/// a run. The count and the reasons are printed, so that the report can say what the sweep did not cover.
		/// </para>
		/// </remarks>
		private static void CollectTheObjects(RealisticCatalog catalog, IServerProcess process)
		{
			List<string> names = new List<string>();
			ForEachRow(process, "select CatalogObjects over { Name }", row => names.Add("." + (string)row["Name"]));
			names.Sort(StringComparer.Ordinal);

			List<string> swept = new List<string>(names.Count);
			List<string> scripts = new List<string>(names.Count);
			List<string> refused = new List<string>();
			DataParams parameters = new DataParams();
			DataParam parameter = DataParam.Create(process, SweepParameterName, String.Empty);
			parameters.Add(parameter);
			IServerExpressionPlan plan = process.PrepareExpression(SweepExpression, parameters);
			try
			{
				foreach (string name in names)
				{
					parameter.Value = name;
					try
					{
						using (IDataValue value = plan.Evaluate(parameters))
						{
							swept.Add(name);
							scripts.Add((string)value.AsNative);
						}
					}
					catch (Exception exception)
					{
						refused.Add(String.Format(CultureInfo.InvariantCulture, "{0} ({1})", name, exception.Message));
					}
				}
			}
			finally
			{
				process.UnprepareExpression(plan);
			}

			catalog.ObjectNames = swept.ToArray();
			catalog.ObjectScripts = scripts.ToArray();
			int characters = 0;
			foreach (string script in scripts)
				characters += script.Length;
			catalog.SweptCharacters = characters;

			Report(catalog, "objects swept", String.Format(CultureInfo.InvariantCulture, "{0} of {1}", swept.Count, names.Count));
			Report(catalog, "characters emitted", characters.ToString("N0", CultureInfo.InvariantCulture));
			if (refused.Count > 0)
				Report(catalog, "objects the emitter refused", String.Join("; ", refused));
		}

		/// <summary>
		/// What preparing each statement of the set costs, as the engine itself reports it: CompileTime, OptimizeTime and
		/// PrepareTime per statement, with the plan cache off and on.
		/// </summary>
		/// <remarks>
		/// No BindingTime column: PlanStatistics.BindingTime is documented as no longer used, and all of it is reported as
		/// OptimizeTime (src/engine/DAE/CLI.cs).
		/// </remarks>
		private static void ReportThePlanStatistics(RealisticCatalog catalog, BenchmarkServerInstance instance, bool usePlanCache)
		{
			OnAProcess
			(
				instance,
				NewSessionInfo(usePlanCache),
				process =>
				{
					// Once to fill the cache in the arm that has one, so that the figures below are a cache hit rather
					// than the compile that populated it; the other arm caches nothing and this is simply a first compile.
					PrepareEveryStatement(process);

					foreach (string statement in PreparedStatements)
					{
						IServerExpressionPlan plan = process.PrepareExpression(statement, null);
						try
						{
							plan.CheckCompiled();
							PlanStatistics statistics = plan.PlanStatistics;
							Report
							(
								catalog,
								String.Format(CultureInfo.InvariantCulture, "prepare, plan cache {0}", usePlanCache ? "on" : "off"),
								String.Format
								(
									CultureInfo.InvariantCulture,
									"compile {0:N3} ms, optimize {1:N3} ms, prepare {2:N3} ms  {3}",
									statistics.CompileTime.TotalMilliseconds,
									statistics.OptimizeTime.TotalMilliseconds,
									statistics.PrepareTime.TotalMilliseconds,
									statement
								)
							);
						}
						finally
						{
							process.UnprepareExpression(plan);
						}
					}
				}
			);
		}

		#endregion

		#region The measurements

		/// <summary>The catalog size the current case measures, resolved by the global setup.</summary>
		private RealisticCatalog _catalog;

		/// <summary>The instance the current case measures: created by an iteration setup, or by a global setup for the three that share one.</summary>
		private BenchmarkServerInstance _instance;

		private IServerSession _session;

		private IServerProcess _process;

		/// <summary>
		/// Builds this size's template if this run has not built it yet, for the three measurements that want a server of
		/// their own per iteration (or none at all).
		/// </summary>
		[GlobalSetup(Targets = [nameof(RealisticCatalogWarmStart), nameof(FirstUseOfEveryObject), nameof(ParseEveryObjectScript)])]
		public void BuildTheRealisticCatalog()
		{
			_catalog = CatalogOfSize(GroupCount);
		}

		/// <summary>The same for the three warm measurements, each of which also needs <see cref="OpenAWarmServer"/>.</summary>
		/// <remarks>
		/// One method per target rather than one for the three, because a global setup is not told which benchmark it is
		/// setting up and <see cref="PrepareWithoutPlanCache"/> needs a session that does not use the cache.
		/// </remarks>
		[GlobalSetup(Target = nameof(SecondUseOfEveryObject))]
		public void OpenAWarmServerForTheSecondSweep()
		{
			OpenAWarmServer(true);
		}

		/// <summary>See <see cref="OpenAWarmServerForTheSecondSweep"/>.</summary>
		[GlobalSetup(Target = nameof(PrepareWithoutPlanCache))]
		public void OpenAWarmServerWithoutAPlanCache()
		{
			OpenAWarmServer(false);
		}

		/// <summary>See <see cref="OpenAWarmServerForTheSecondSweep"/>.</summary>
		[GlobalSetup(Target = nameof(PrepareWithPlanCache))]
		public void OpenAWarmServerWithAPlanCache()
		{
			OpenAWarmServer(true);
		}

		/// <summary>
		/// One server that every iteration of one of the three warm measurements shares: started, with every object
		/// loaded, and with its plan cache already holding the statement set if it has one.
		/// </summary>
		/// <remarks>
		/// Shared rather than one per iteration, which is the opposite of what <see cref="EngineBenchmarks"/> does and is
		/// right here for the same reason it is wrong there. Those benchmarks measure an engine coming up, so an engine
		/// warmed by a previous iteration would be the wrong engine; these three measure what a warm engine costs, so a
		/// cold one would be. Sharing also takes the copy of the template directory and a server start - together some
		/// four seconds, several times what these three measure - out of every iteration but the first, which is what
		/// keeps a whole run inside the wall clock README.md records. Nothing these three do writes to the catalog.
		/// </remarks>
		private void OpenAWarmServer(bool usePlanCache)
		{
			_catalog = CatalogOfSize(GroupCount);
			OpenAServer("Warm", usePlanCache);

			// The statement set first and the sweep second, not the other way round: compiling the set gives BenchData1 a
			// generated order, which every sweep after that emits. Compiling before the setup's own sweep therefore makes
			// every sweep on this server - the setup's and the measured ones - emit the same text, which is what
			// CheckTheSweepDidTheWholeJob compares between iterations.
			PrepareEveryStatement(_process);
			CheckTheSweepDidTheWholeJob(SweepEveryObject(_process, _catalog));
		}

		[GlobalCleanup(Targets = [nameof(SecondUseOfEveryObject), nameof(PrepareWithoutPlanCache), nameof(PrepareWithPlanCache)])]
		public void CloseTheWarmServer()
		{
			CloseTheServer();
		}

		/// <summary>
		/// The catalog store's read path on a realistic catalog: a server started on a copy of a populated instance
		/// directory, then stopped. This is EngineBenchmarks.CatalogStoreWarm with a real catalog in place of one holding
		/// only the System library, which is the number docs/perf-baseline.md promised this work would produce.
		/// </summary>
		[Benchmark]
		public void RealisticCatalogWarmStart()
		{
			_instance.Server.Start();
			_instance.Server.Stop();
		}

		/// <summary>
		/// Copies the populated directory for this iteration, which is also what restores it: a start writes to the
		/// catalog it reads, so an iteration must never be given the directory a previous iteration started on.
		/// </summary>
		[IterationSetup(Target = nameof(RealisticCatalogWarmStart))]
		public void CopyTheRealisticCatalog()
		{
			_instance = new BenchmarkServerInstance(nameof(RealisticCatalogWarmStart), _catalog.Template);
		}

		/// <summary>
		/// First use of every object in the catalog: on a warm-started server that has loaded nothing but the core system
		/// objects, resolve and emit every catalog object, which forces each one to be read from the store and its stored
		/// create script to be parsed and compiled.
		/// </summary>
		/// <remarks>
		/// This minus <see cref="SecondUseOfEveryObject"/> is the quantity a prebuilt catalog assembly would remove, and
		/// <see cref="ParseEveryObjectScript"/> says how much of that is the parse.
		/// </remarks>
		[Benchmark]
		public void FirstUseOfEveryObject()
		{
			CheckTheSweepDidTheWholeJob(SweepEveryObject(_process, _catalog));
		}

		[IterationSetup(Target = nameof(FirstUseOfEveryObject))]
		public void StartAServerThatHasLoadedNothing()
		{
			OpenAServer(nameof(FirstUseOfEveryObject), true);
		}

		/// <summary>
		/// Second use of every object: the same sweep on the shared warm server, whose global setup has already swept it,
		/// so every object is in memory and nothing is read from the store. What is left is the resolution and the emit,
		/// which the first sweep also pays.
		/// </summary>
		/// <remarks>
		/// The pair checks itself. If this is not markedly cheaper than <see cref="FirstUseOfEveryObject"/> then the sweep
		/// is not forcing a load, and then the pair must not be published: the report has to say so and the sweep needs
		/// another handle. The check is deliberately not an assertion inside the benchmark - a timing assertion on this
		/// machine class would be flaky - so the two published numbers carry it.
		/// </remarks>
		[Benchmark]
		public void SecondUseOfEveryObject()
		{
			CheckTheSweepDidTheWholeJob(SweepEveryObject(_process, _catalog));
		}

		/// <summary>
		/// Parsing alone: every object's create script through the D4 parser, with no store, no compiler and no server. It
		/// bounds the parse's share of a first use, so that the difference between the two sweeps can be divided between
		/// the store read, the parse and the compile by measurement rather than by assertion.
		/// </summary>
		/// <remarks>
		/// The scripts are the ones Script() emitted during the survey, not the bytes the store holds: the stored script of
		/// an object is not reachable from D4, and the emitted form is the same statement in the same language. The report
		/// says so where it uses this number.
		/// </remarks>
		[Benchmark]
		public void ParseEveryObjectScript()
		{
			// How many scripts there are is fixed by the survey, so this body cannot silently do less work the way a sweep
			// can - except by being handed nothing at all, which would publish a mean of nought rather than fail.
			if (_catalog.ObjectScripts.Length == 0)
				throw new InvalidOperationException("The survey collected no scripts, so there is nothing to parse.");

			foreach (string script in _catalog.ObjectScripts)
			{
				ParserMessages messages = new ParserMessages();
				Statement statement = new Parser().ParseScript(script, messages);
				if ((statement == null) || (messages.Count > 0))
					throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "A create script did not parse cleanly: {0}", script));
			}
		}

		/// <summary>
		/// What compiling the statement set costs: every statement of <see cref="PreparedStatements"/> prepared and
		/// unprepared on a session that does not use the plan cache, against a catalog whose objects the global setup has
		/// already loaded. This is the cost of a compile.
		/// </summary>
		[Benchmark]
		public void PrepareWithoutPlanCache()
		{
			PrepareEveryStatement(_process);
		}

		/// <summary>
		/// The same set on a session that does use the plan cache, after a global setup that has already prepared it once.
		/// This is what the cache already saves.
		/// </summary>
		/// <remarks>
		/// If this comes out near <see cref="PrepareWithoutPlanCache"/> then the cache was off in both arms, and
		/// ServerSession.AddCachedPlan's three conditions are the way to check why; see the remarks on
		/// <see cref="PreparedStatements"/>.
		/// </remarks>
		[Benchmark]
		public void PrepareWithPlanCache()
		{
			PrepareEveryStatement(_process);
		}

		/// <summary>
		/// Stops the process, disconnects the session and disposes the instance of the two measurements that get one of
		/// their own per iteration; the three warm ones share one and close it in their global cleanup, and
		/// <see cref="ParseEveryObjectScript"/> needs no server at all.
		/// </summary>
		[IterationCleanup(Targets = [nameof(RealisticCatalogWarmStart), nameof(FirstUseOfEveryObject)])]
		public void CloseTheServer()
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

		#endregion

		#region The work the measurements do

		/// <summary>Resolves and emits every object of the catalog, and returns how many characters the emits came to.</summary>
		/// <remarks>
		/// The returned count is what <see cref="CheckTheSweepDidTheWholeJob"/> checks: an iteration that silently did less
		/// work than the one before it would otherwise publish a faster number.
		/// </remarks>
		private static int SweepEveryObject(IServerProcess process, RealisticCatalog catalog)
		{
			DataParams parameters = new DataParams();
			DataParam parameter = DataParam.Create(process, SweepParameterName, String.Empty);
			parameters.Add(parameter);
			IServerExpressionPlan plan = process.PrepareExpression(SweepExpression, parameters);
			try
			{
				int characters = 0;
				foreach (string name in catalog.ObjectNames)
				{
					parameter.Value = name;
					using (IDataValue value = plan.Evaluate(parameters))
						characters += ((string)value.AsNative).Length;
				}
				return characters;
			}
			finally
			{
				process.UnprepareExpression(plan);
			}
		}

		/// <summary>What the first sweep of this case emitted; nought until it has run. See <see cref="CheckTheSweepDidTheWholeJob"/>.</summary>
		private int _charactersTheFirstSweepEmitted;

		/// <summary>
		/// Raises unless the sweep emitted at least what the survey's sweep of the same catalog did and exactly what this
		/// case's first sweep did, so that an iteration which silently did less work than the one before it fails instead
		/// of publishing a faster number.
		/// </summary>
		/// <remarks>
		/// A floor and not equality against the survey, because Script() emits an object together with what the in-memory
		/// catalog holds about it, and compiling a statement can add to that: the warm server's global setup compiles
		/// <see cref="PreparedStatements"/>, which gives BenchData1 a generated order, and every sweep after that emits 34
		/// characters more for that one object than the survey's sweep did. Equality between a case's own iterations is the
		/// part that catches an iteration doing less.
		/// </remarks>
		private void CheckTheSweepDidTheWholeJob(int characters)
		{
			if (characters < _catalog.SweptCharacters)
				throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "The sweep emitted {0} characters, fewer than the {1} the survey of this catalog emitted.", characters, _catalog.SweptCharacters));
			if (_charactersTheFirstSweepEmitted == 0)
				_charactersTheFirstSweepEmitted = characters;
			else if (characters != _charactersTheFirstSweepEmitted)
				throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture, "The sweep emitted {0} characters, not the {1} this case's first sweep emitted.", characters, _charactersTheFirstSweepEmitted));
		}

		/// <summary>Prepares and unprepares every statement of the set, checking that each one compiled.</summary>
		private static void PrepareEveryStatement(IServerProcess process)
		{
			foreach (string statement in PreparedStatements)
			{
				IServerExpressionPlan plan = process.PrepareExpression(statement, null);
				try
				{
					plan.CheckCompiled();
				}
				finally
				{
					process.UnprepareExpression(plan);
				}
			}
		}

		#endregion

		#region Sessions, processes and reporting

		public const string DefaultUserID = "Admin";

		public const string DefaultPassword = "";

		private static SessionInfo NewSessionInfo(bool usePlanCache)
		{
			SessionInfo result = new SessionInfo(DefaultUserID, DefaultPassword);
			result.UsePlanCache = usePlanCache;
			return result;
		}

		/// <summary>
		/// Gives the iteration a copy of the template, started, with a session and a process open on it. All of that is
		/// outside the measured region: what is measured is what the benchmark body then does on that process.
		/// </summary>
		private void OpenAServer(string name, bool usePlanCache)
		{
			_instance = new BenchmarkServerInstance(name, _catalog.Template);
			_instance.Server.Start();
			_session = _instance.Connect(NewSessionInfo(usePlanCache));
			_process = _session.StartProcess(new ProcessInfo(_session.SessionInfo));
		}

		/// <summary>Runs an action on a session and process of its own, for the survey, which is not a measured region.</summary>
		private static void OnAProcess(BenchmarkServerInstance instance, SessionInfo sessionInfo, Action<IServerProcess> action)
		{
			IServerSession session = instance.Connect(sessionInfo);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					action(process);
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

		private static int Evaluate(IServerProcess process, string expression)
		{
			using (IDataValue value = process.Evaluate(expression, null))
				return (int)value.AsNative;
		}

		private static void ForEachRow(IServerProcess process, string expression, Action<IRow> action)
		{
			IServerCursor cursor = process.OpenCursor(expression, null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
						action(row);
			}
			finally
			{
				process.CloseCursor(cursor);
			}
		}

		/// <summary>
		/// One line of what BenchmarkDotNet's summary cannot hold: the template's build cost, the catalog's object counts
		/// and the per-statement plan statistics. Printed because the research document needs it and nothing else produces
		/// it, and printed only from the template build and the survey, never from a measured region.
		/// </summary>
		private static void Report(RealisticCatalog catalog, string what, string value)
		{
			Console.Out.WriteLine("[catalog {0} groups] {1}: {2}", catalog.GroupCount, what, value);
		}

		#endregion
	}
}
