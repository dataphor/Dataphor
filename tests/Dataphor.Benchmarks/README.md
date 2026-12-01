# The benchmark program

A console program that measures what the test suite's timing scripts cannot. There are two sets of measurements in it, in a class each, and they are published to a document each.

`EngineBenchmarks` publishes to [docs/perf-baseline.md](../../docs/perf-baseline.md), so that a later change which makes the engine much slower shows up as a difference rather than as a hunch. Like the timing scripts it is a tripwire, not a performance measurement of the product: nothing gates on these numbers. The timing scripts (`Timing` and `Timings`, measured by `PerfBaselineTest` in [tests/DAE.Server.Tests](../DAE.Server.Tests)) run inside an already-started server, so three costs are invisible to them. Those are what this class measures.

| Benchmark | What it measures |
|---|---|
| `EngineStart` | The whole cost of bringing an engine up the way a test case or a tool invocation does: a fresh instance directory, `Start`, `Stop`. The number to look at when a test run feels slow. |
| `DdlDmlMix` | A representative mix of database work on the in-memory device, on a server started outside the measured region: create a table, insert rows one at a time, update them all in one statement, read them all back through a cursor, empty the table and drop it. One number for the compiler and the memory device together. |
| `CatalogStoreCold` | The catalog store's write path: a server started on a new instance directory, so that the SQLite catalog is created and the system library registered, then stopped. |
| `CatalogStoreWarm` | The catalog store's read path: a server started on an instance directory a previous start already populated, then stopped. The catalog it reads holds only the System library; `CatalogLoadBenchmarks.RealisticCatalogWarmStart` below is the same measurement on a realistic one. |

`CatalogLoadBenchmarks` publishes to [docs/precompilation-research.md](../../docs/precompilation-research.md) instead. It is not a tripwire at all: it exists to answer the first question of the modernization plan's [WS14](../../docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation) — how much time a prebuilt "catalog assembly" could win — and that document carries its numbers and the answer. Every one of its measurements is taken at each of three catalog sizes, so that it can say whether the cost of an object is flat or rising.

| Benchmark | What it measures |
|---|---|
| `RealisticCatalogWarmStart` | `CatalogStoreWarm` with a real catalog: a server started on a copy of an instance directory holding nine registered libraries and a generated block of application-shaped objects, then stopped. |
| `FirstUseOfEveryObject` | On a warm-started server that has loaded nothing, `select Script(<name>)` once per catalog object, which resolves each one by name and so forces it to be read from the store and its stored `create` script parsed and compiled. |
| `SecondUseOfEveryObject` | The same sweep on a server whose setup has already swept it, where nothing is read from the store. The pair's difference is the load, and the pair checks itself: if the second were not markedly cheaper, the sweep would not be forcing a load. |
| `ParseEveryObjectScript` | Every object's `create` script through the D4 parser alone — no store, no compiler, no server — which bounds the parse's share of a load. |
| `PrepareWithoutPlanCache` | A fixed set of six statements prepared and unprepared on a session that does not use the plan cache, against a catalog whose objects are already loaded. The cost of a compile. |
| `PrepareWithPlanCache` | The same set on a session that does, after a setup that has already prepared it once. What the cache already saves. |

**That class's templates are wall clock nobody times.** Each of the three sizes needs one instance built once per run — nine libraries registered and the generated block run — which costs 4.6 to 8.3 seconds apiece on the slow machine class. The program prints each one, along with the catalog's object counts and the per-statement plan statistics, to standard output during its setup; `docs/precompilation-research.md` carries those. **Do not read a run's cost as the sum of the published means.**

`EngineStart` and `CatalogStoreCold` overlap on purpose — starting an engine on a new instance directory *is* the store's write path — because they answer two different questions. What separates them is `EngineStart`'s directory setup, which is inside its measured region and outside the other's — and which is far too small to see: over three runs the gap between the two means was −50 ms, +308 ms and +44 ms, changing sign, while the setup can only be a cost. Read nothing into the gap; `docs/perf-baseline.md` records the numbers.

`EngineBenchmarks.cs` holds the first four measurements and the D4 the mix runs; `CatalogLoadBenchmarks.cs` holds the other six, the library set and registration script a template runs, the generated block, the size knob and the statement set. Each of those is in one named place so that the next person to change it can see what the published numbers were measured against. **A silent change to the mix, to its row count, to the generated block or to the size knob invalidates every recorded number for it**: re-record, do not compare.

## Running it

Build the solution and run the program. **In Release**: a benchmark on a Debug build measures the wrong thing, and the numbers in `docs/perf-baseline.md` are kept in separate tables per configuration for that reason. A Debug build says so on standard error before it runs.

```
dotnet build Dataphor.slnx -c Release
artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe
```

With no arguments it runs every benchmark. Otherwise it takes BenchmarkDotNet's own command line, so one benchmark, or one class, is:

```
artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*CatalogStore*'
artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*CatalogLoadBenchmarks*'
```

A filter that matches only one of the two classes makes BenchmarkDotNet print `The filter '<the one given>' that you have provided returned 0 benchmarks.` and list the other class's cases, because `Program.Main` runs a switcher per class: a BenchmarkDotNet configuration's job applies to every class the switcher it is given runs, and the two classes want different iteration counts. Such a run is still a success and exits zero.

It exits non-zero if any benchmark's iterations failed, if a validator reported a critical error, or if nothing ran at all — a filter that matches nothing would otherwise look like a clean run. The switches that ask BenchmarkDotNet to print something instead of running anything (`--list`, `--help`, `--version`, `--info`) are the exception: they measure nothing by design and exit zero.

**What a run costs.** Measured on 2026-12-01 in Release on the slower of the two machine classes the root [AGENTS.md](../../AGENTS.md) quotes suite timings for: **about five and a half minutes** for everything (322 s and 328 s on two runs), of which `EngineBenchmarks`' four are about 100 seconds (99 s, 104 s and 100 s on three runs measured 2026-11-21, when they were the whole program) and `CatalogLoadBenchmarks`' eighteen cases are the rest, their three template builds included. That is inside the roughly ten minutes the root `AGENTS.md` calls the limit of what an agent can run in a ticket, so it does not have to be a by-hand-only step — but mind that it is five minutes of near-silence, and that the cost is proportional to the iteration counts in both directions. `--filter '*CatalogLoadBenchmarks*'` on its own is about three and three-quarter minutes (220 s measured), the templates being built either way.

**Where its output goes.** BenchmarkDotNet writes its log and its exports (markdown, CSV, HTML) to `artifacts/benchmarks/`, not to the `BenchmarkDotNet.Artifacts/` folder it would otherwise create beside the working directory: `artifacts/` is already git-ignored, so a run leaves nothing in the tree and nothing new has to be ignored. One summary and therefore one export per benchmark class: `artifacts/benchmarks/results/DAE.Benchmarks.EngineBenchmarks-report-github.md` is the markdown table carried into `docs/perf-baseline.md` by hand, and `DAE.Benchmarks.CatalogLoadBenchmarks-report-github.md` the one carried into `docs/precompilation-research.md`, both the way `docs/coverage-report.md` carries the coverage tool's output in by hand. Being one class each is what gives them separate exports, and each class's doc comment says so.

## Why it is configured the way it is

**It is in `Dataphor.slnx`, so it is compiled.** A benchmark project left out of the solution is built by no command anyone runs and rots inside a release. `dotnet build Dataphor.slnx` and CI therefore compile and type-check it.

**Nothing runs it automatically, and that is intended.** It is not a test project — no `Microsoft.NET.Test.Sdk`, no NUnit, and `IsTestProject` is set to false outright so that stays true however the SDK's defaults change — so `dotnet test` neither discovers nor runs it. CI builds it and runs nobody. Take the absence of a CI job here for a decision, not an oversight: a benchmark on a shared runner measures the runner.

**An in-process toolchain (`InProcessNoEmitToolchain`), and not optional.** By default BenchmarkDotNet generates a project per benchmark and builds it with the SDK. A generated project under this repository inherits `Directory.Build.props`, which switches the SDK's default compile items off (uncompiled source files sit beside compiled ones in this codebase) and redirects `ArtifactsPath` — so the generated project compiles nothing and the run fails in a way that looks like a BenchmarkDotNet defect. An in-process toolchain generates and builds nothing. It costs nothing here either: every iteration starts a Dataphor engine, so process-level isolation would buy little, and the engine still has some process-wide static state in any case (the object-id counter was part of it until `bug-object-id-counter-is-process-wide` gave each engine a generator of its own).

**`RunStrategy.Monitoring` with stated iteration counts.** BenchmarkDotNet's default job is built for operations measured in microseconds: it runs a pilot to find how many invocations fit in a time slice, then many warmup and measurement iterations. Against an operation that costs seconds — starting a server is seconds — the default job would run for a very long time and tell us nothing extra. `Program.cs` therefore states one warmup iteration and one invocation per iteration, with the reasoning beside each, and a measured iteration count per class: ten for `EngineBenchmarks` and five for `CatalogLoadBenchmarks`, which has eighteen cases rather than four. Both constants carry their reasoning, and `Program.Main` is where one class gets a job of its own. One consequence shows up in every run's warning list: with one invocation per iteration BenchmarkDotNet cannot batch operations to reach the 100 ms iteration it recommends, so it warns “the minimum observed iteration time is … very small” for each of `CatalogLoadBenchmarks`' four short measurements. That is expected rather than a defect — batching would change what is measured — and `docs/precompilation-research.md` says so where it uses those numbers.

**Every iteration gets a server of its own, except where a warm one is the point.** Sharing a server across iterations would measure a warm engine in one iteration and a cold one in the next, which is why the four `EngineBenchmarks`, `RealisticCatalogWarmStart` and `FirstUseOfEveryObject` each get one of their own. The other three measure what a *warm* engine costs, so a cold one would be the wrong engine there; they share one server, built in their global setup, which also takes a copy of the template directory and a server start — together several times what those three measure — out of every iteration but the first. `BenchmarkServerInstance` gives each instance a fresh temporary directory under `%TEMP%\Dataphor.Benchmarks`, with *copies* of the library folders it needs — never the runtime layout itself, which a running server would write into. It duplicates a part of the test suite's `TestServerInstance` on purpose; the reasons and the condition for extracting a shared helper instead are in a `NOTE:` at the top of that type.
