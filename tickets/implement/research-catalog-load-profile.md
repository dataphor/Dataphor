description: Measure how long a Dataphor server takes to load a realistic catalog and to compile queries against it, and write down whether storing the catalog as a prebuilt assembly could make that meaningfully faster.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
difficulty: medium
files: tests/Dataphor.Benchmarks/EngineBenchmarks.cs, tests/Dataphor.Benchmarks/BenchmarkServerInstance.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/README.md, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/CLI.cs, src/engine/DAE/Server/ServerSession.cs, docs/precompilation-research.md, docs/perf-baseline.md, docs/README.md
----
## What this is

The first of the three WS14 research tickets. It produces numbers and a document; it changes no engine behaviour.

WS14 asks whether compiling the catalog or query plans into .NET assemblies would be worth building. The plan's first question is the cheapest one to answer: *how much time is there to win?* Today a server loads its catalog **lazily**, one object at a time, and it loads an object by **re-parsing and re-compiling the `create` statement it has stored for that object**. `ServerCatalogDeviceSession.LoadCatalogObject` (`src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs:1344`) computes a load order over the object and its dependencies and then calls `LoadPersistentObject` (same file, line 1464) for each, which parses and executes the stored script. That parse-and-compile on first use is exactly what a prebuilt "catalog assembly" would remove. If it is cheap, the idea is dead and the research can say so with a number rather than an opinion.

The benchmark program already measures the empty-catalog case. `docs/perf-baseline.md` records `CatalogStoreWarm` at about 300 ms on the slow machine class — a start on an instance directory whose catalog exists but holds only the System library — and both that document and `tests/Dataphor.Benchmarks/README.md` already say, in as many words, that this ticket is the one that extends that number to realistic catalogs. This is that extension.

## What a realistic catalog is here, and what it must not be

The repository is public and no customer's schema, library names or data may be written into it, so "realistic" is built out of what this repository already ships. Register, into one template instance:

- `Frontend`, `SimpleDevice`, `Security`, `System.Internet` and `TestFramework.Controls` — the shipped set a Frontend application actually needs.
- One of the two sample sets, not both: the three data-shaped samples `Sample.Rental`, `Sample.DetailAdd` and `Sample.Forms`. `docs/contributing/running-the-samples.md` records why the two sets cannot share an instance (both `SetupSampleComponents` and `SetupSampleApplications` register a library declaring an operator named `GetNextGenerator`, and a sample's `beginscript` then fails to compile on the ambiguity) and what `Sample.Rental` needs in what order.
- A **generated block** of D4 on top, so the measurement scales: N tables with keys and orders, N views over them and N operators, created in a library of the benchmark's own making. N is the knob that turns one measurement into a curve, and it is the only part of the catalog whose size can be chosen. Measure at least three sizes, so the report can say whether cost per object is flat or rising.

Deliberately **out**: `Sample.Pubs`, `Sample.Demo`, `Sample.Forum` and `Sample.Shipping`, which name `MSSQLDevice` as a requisite and need a live SQL Server. Nothing in this ticket may need a database server — the same rule the coverage fixture holds itself to.

For calibration: a bare engine registers about 1,078 operators and 23 scalar types from System alone (the figure the root `AGENTS.md` quotes for the spike's smoke run, and the same 1,078 the development environment's object tree shows with generated objects visible). State the realistic catalog's own object counts in the report, measured with `select Count(Objects)` and a breakdown by type, so a later reader knows what size the numbers belong to.

## What to measure

Add a second benchmark class to `tests/Dataphor.Benchmarks` — not more methods on `EngineBenchmarks`. That class's doc comment explains that it is one class so that a run produces one summary and therefore one markdown export to carry into `docs/perf-baseline.md`; these numbers belong in a different document, so they want a summary and an export of their own. Say that in the new class's comment, and amend the old one's so the two reasons sit side by side.

- **A warm start on a realistic catalog.** Start and stop a server on a copy of the populated template directory. This is `CatalogStoreWarm` with a real catalog instead of an empty one, and it is the number the two documents promised. Because loading is lazy, expect it to be close to the empty-catalog number: say so in the report if it is, because that *is* the finding.
- **First use of every object.** On a warm-started server, sweep the catalog forcing each object to load, and measure the sweep. `select Script('<name>')` (`System.Script(const AName : Name) : String`, declared at `src/engine/DAE/Schema/SystemCatalog.d4:519`) resolves an object by name, which is what drives `ResolveName` into `LoadCatalogObject`; `ScriptCatalog()` will **not** do — it emits from the in-memory catalog and so sees only what is already loaded.
- **Second use of every object**, as a separate benchmark on a server whose setup has already swept it. The pair is self-checking: if the second sweep is not markedly cheaper than the first, the handle is not forcing a load, and then the report must say so and the implementer must find another handle rather than publish the pair. Do not assert the ratio inside the benchmark — a timing assertion on this machine class would be flaky; let the two published numbers carry it.
- **Plan compile cost.** Prepare, without executing, a fixed set of statements against the realistic catalog, and report `PlanStatistics.CompileTime`, `OptimizeTime` and `PrepareTime` per statement from `IServerPlan.PlanStatistics` (`src/engine/DAE/CLI.cs:596`). Do it twice: with `SessionInfo.UsePlanCache` false, which is the cost of a compile, and with it true, which is what the cache already saves. The statement set is fixed, named in one place in the source with its reasoning beside it, and covers the shapes an application prepares: a base table select, a restriction, a view with a join, an `extend`, an aggregate, and a call of a D4 operator.

## Interfaces and shapes

Reuse `BenchmarkServerInstance` as it stands. It already has both constructors this needs: `BenchmarkServerInstance(string name, params string[] libraryNames)` copies named library folders out of the runtime layout, and `BenchmarkServerInstance(string name, BenchmarkServerInstance template)` copies a whole stopped instance directory — which is what makes a warm measurement possible, and which throws if the template is still running. Build the template once in a `[GlobalSetup]` and give every iteration a fresh copy, exactly as `CatalogStoreWarm` does.

The report is a new document, `docs/precompilation-research.md`: one page for all of WS14, created by this ticket with the load-profile sections and extended by `research-expression-compilation-spike` with the expression-compilation sections and the recommendation. It is a measurement-and-recommendation document, so it belongs beside `docs/perf-baseline.md` and `docs/coverage-report.md` at the top of `docs/`, not under `docs/architecture/`, whose 1,500-word cap a numbers table would fight. Add it to the "Project documents" list in `docs/README.md`.

It must answer, in plain words with the numbers beside them:

- What a warm start costs on a realistic catalog, and how that moves with object count.
- What first use of an object costs, and how that cost divides between the store read, the parse and the compile. Separate the three by measurement rather than by assertion: time the sweep, then time a parse of the same stored scripts with nothing else, and say what the difference bounds.
- What preparing a statement costs, with the plan cache off and on.
- **Whether a catalog assembly could buy anything.** Name the quantity it would remove — parse and compile of stored `create` scripts on first use, as measured above — and set it against the costs the plan's WS14 section already lists for the idea: a second source of truth, a build step inside the server, an invalidation story for `alter`, and security data that still needs a store. The report states the answer; it files no decision ticket. One decision ticket covers all of WS14, and `research-expression-compilation-spike` files it.
- A sentence saying whether the plan-compile numbers are large enough that ahead-of-time compilation of whole operators deserves more than a paragraph in the final recommendation.

Every number is Release, like the rest of the benchmark program's, under a label naming the machine class — never a machine name. The two conventions `docs/perf-baseline.md` already states apply unchanged: a Debug number belongs in no table here, and a label rather than a machine name because this repository is public.

## Edge cases & interactions

- **The template build is wall clock that BenchmarkDotNet does not time.** Registering eight-odd libraries and creating the generated block happens in `[GlobalSetup]`. Measure it separately and state it in the report and in `tests/Dataphor.Benchmarks/README.md`, so nobody reads the run's cost as the sum of the published means. *Verified by:* a stopwatch around the setup, printed by the program.
- **Total run time.** The whole program costs about 100 seconds today for four benchmarks at ten iterations, and `Program.cs` carries a `NOTE:` saying the cost is proportional in both directions and that past about ten minutes the program stops being agent-runnable. Keep a no-argument run at or under about five minutes. If the realistic-catalog benchmarks push past that, give the new class its own job with fewer iterations rather than raising the ceiling, and say in the class comment why its iteration count differs from `Program.IterationCount`. *Verified by:* the measured wall clock of a run, recorded in the README.
- **A running server writes into its own library directory and its own catalog.** Registering `Sample.Rental` runs `CopyCompleted`, which creates six documents in the library folder. Every instance therefore gets a copy of the library folders, never the layout itself — which `BenchmarkEnvironment.CopyLibraries` already does — and every iteration gets a copy of the template directory, never the template. *Verified by:* the existing constructors, and by inspection that no new code points a server at `BenchmarkEnvironment.LayoutDirectory`.
- **Registration order matters, and registering twice fails.** `Sample.Rental` needs `SimpleDevice` registered before it, its own `Register` document is empty until `CopyCompleted` has run, and `RegisterLibrary` fails on a library already registered. A template build that stops half way leaves a directory that is not the catalog the numbers claim, so let the setup raise rather than continue. *Verified by:* the setup's own failure path — an exception in `[GlobalSetup]` ends the run, which is the behaviour wanted.
- **No database server.** A registration that needs a device the engine cannot start must fail the setup loudly rather than silently register less. *Verified by:* the chosen library set, which names no SQL device, plus the report stating the object counts it actually got.
- **`BindingTime` is always zero.** `PlanStatistics.BindingTime` is documented as no longer used — all of it is reported as `OptimizeTime` (`src/engine/DAE/CLI.cs:611`). Do not put a `BindingTime` column in the report. *Verified by inspection.*
- **The plan cache turns itself off.** `ServerSession` caches only when `UsePlanCache` is set, `Server.PlanCacheSize` is above zero *and* `HasNonGeneratedSessionObjects()` is false (`src/engine/DAE/Server/ServerSession.cs:151`). A prepare benchmark that creates a session table silently measures the uncached path in both arms. Keep session objects out of the prepare set. *Verified by inspection,* and by the cached arm being much cheaper than the uncached one — if the two match, the cache was off in both.
- **Two exports now.** A run produces one markdown export per benchmark class under `artifacts/benchmarks/results/`. Name both in the README's "where its output goes" paragraph and say which document each is carried into. *Verified by inspection of a run's artifacts folder.*
- **Privacy.** Nothing about the first application to move — no library names, no schema, no counts taken from it — reaches this document. The generated block is this repository's own invention. *Verified by inspection.*

## Tests

**No new NUnit test.** This ticket adds a benchmark and a document and changes no engine behaviour, so there is nothing to characterize; the project's rule asks for a characterization test from a ticket that ports or changes a subsystem's behaviour, and this is not one. What keeps the numbers honest is in the benchmark itself, the way `DdlDmlMix` already does it: a body that counts the work it did and raises when an iteration did less than the one before it, so a silently cheaper iteration fails instead of publishing a faster number.

Targeted validation for the handoff: `dotnet build Dataphor.slnx -c Release`, then the benchmark program (all benchmarks, and the new filter on its own), then `dotnet test tests/DAE.Server.Tests --no-build --filter Name=TheTimingScriptsRunAndTheirNumbersMatchTheBaseline --logger "console;verbosity=normal"`, because `docs/perf-baseline.md` is edited. Name the filters and the measured wall clock in the handoff.

## TODO

- Read `tests/Dataphor.Benchmarks/README.md` and `docs/perf-baseline.md` end to end first: both already describe what this ticket extends and the conventions its numbers must follow.
- Add the new benchmark class with the template build in `[GlobalSetup]`: register the library set, run the generated block, stop the server, and hand every iteration a copy.
- Add the five measurements: warm start on a realistic catalog, first-use sweep, second-use sweep, prepare with the plan cache off, prepare with it on.
- Put the generated block, the statement set and the object-count knob each in one named place in the source, with the reasoning beside it, as `DdlDmlMixScript` is.
- Measure the three catalog sizes, the template-build cost and the whole run's wall clock.
- Write `docs/precompilation-research.md` with the load-profile sections and the catalog-assembly answer; link it from `docs/README.md`.
- Amend `tests/Dataphor.Benchmarks/README.md` (the benchmark table, the two exports, the run's cost) and `docs/perf-baseline.md` (its promise that this ticket extends `CatalogStoreWarm` is now kept — say where the numbers are).
- Run `python tools/docs-size-check/check_size.py`. No migration-notes entry: nothing an application, a deployment script or an extension can notice changes.
