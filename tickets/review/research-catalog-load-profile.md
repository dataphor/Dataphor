description: Measure how long a Dataphor server takes to load a realistic catalog and to compile queries against it, and write down whether storing the catalog as a prebuilt assembly could make that meaningfully faster.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
difficulty: medium
files: tests/Dataphor.Benchmarks/CatalogLoadBenchmarks.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/BenchmarkServerInstance.cs, tests/Dataphor.Benchmarks/DAE.Benchmarks.csproj, tests/Dataphor.Benchmarks/README.md, docs/precompilation-research.md, docs/perf-baseline.md, docs/README.md, AGENTS.md, tools/docs-size-check/README.md
----
## What landed

A second benchmark class, `tests/Dataphor.Benchmarks/CatalogLoadBenchmarks.cs`, and a new document, `docs/precompilation-research.md`, which carries its numbers and answers the first of WS14's questions. No engine behaviour changed; nothing outside the benchmark program and `docs/` was touched.

**The answer the document reaches**, so a reviewer knows what the numbers are being asked to support: loading a whole realistic catalog costs **one to two seconds**, about **0.6 to 1.0 ms per catalog object**, of which the **parse is about one per cent**; a warm start **does not move with catalog size at all**; and preparing a statement costs about **0.9 ms**, which the plan cache already takes down to **14 µs**. A catalog assembly would remove the first of those and nothing else, and the document says the measurement does not support building it. It files no decision ticket — `research-expression-compilation-spike` files the one that covers all of WS14.

### The benchmark class

Six measurements, each at three catalog sizes (10, 40 and 120 *groups* of generated objects; one group is a data table with a key and an order, a lookup table with a key, a reference, a view joining them and an operator — five named catalog objects):

| Benchmark | What it holds |
|---|---|
| `RealisticCatalogWarmStart` | `EngineBenchmarks.CatalogStoreWarm` with a real catalog: start and stop on a copy of a populated instance directory. |
| `FirstUseOfEveryObject` | `select Script(<rooted name>)` once per catalog object on a server that has loaded nothing, which drives `ResolveName` into `LoadCatalogObject`. |
| `SecondUseOfEveryObject` | The same sweep on a server whose setup already swept it. First minus second is the load. |
| `ParseEveryObjectScript` | Every object's `create` script through the D4 parser alone, which bounds the parse's share. |
| `PrepareWithoutPlanCache` | Six fixed statements prepared and unprepared with `SessionInfo.UsePlanCache` false. |
| `PrepareWithPlanCache` | The same with it true, after a setup that has already prepared them. |

The template instance registers `Frontend`, `Security`, `System.Internet`, `TestFramework.Controls`, `Sample.Rental`, `Sample.DetailAdd` and `Sample.Forms` (which pull in `SimpleDevice` and `TestFramework`), runs `Sample.Rental`'s `CopyCompleted` then its copied `Register`, and then the generated block. No library in the set names a SQL device, so nothing here needs a database server. Nothing about any application reaches the document; the generated block is this repository's own.

### What to check first

**The ticket's wording about where the generated block lives was not followed exactly.** It says "created in a library of the benchmark's own making"; the block is created in **`General`** instead, the library a server creates for objects belonging to no shipped library. The reasoning is in the doc comment on `GeneratedCatalogScript`: `General` is not a system library, so its objects are persisted and lazily loaded like any application's, which is the property the measurement needs, and inventing a library would put the `.d4l` descriptor format into a benchmark. If a reviewer thinks a library of its own is worth the code, that is the decision to revisit.

**`Program.cs` now runs one BenchmarkDotNet switcher per class**, because a configuration's job applies to every class a switcher is given and the two classes want different iteration counts (ten and five). The first attempt was the cleaner-looking one — the global job marked `AsDefault()` and a `[Config]` attribute on the class — and **it silently did not work**: the run came out with `IterationCount=10` on every case of the new class, so the class config contributed no job at all. The switcher-per-class version is deterministic and was verified in a run. Its cost: a filter that matches only one class makes BenchmarkDotNet print "no benchmarks found" and list the other class's cases. **Exit code 0 in that case was verified** (`--filter '*CatalogStoreWarm*'`), and the README says so.

**Three of the six measurements share one server across iterations**, built in a global setup, which is the opposite of what `EngineBenchmarks` does and is the thing most worth a second opinion. The argument is in the remarks on `OpenAWarmServer`: those three measure what a *warm* engine costs, so a cold one would be the wrong engine, and nothing they do writes to the catalog. It is also what brought a run from well over ten minutes down to five and a half, by taking a template copy and a server start (together some four seconds) out of every iteration but the first.

**The self-check is a floor plus equality between a case's own iterations, not equality with the survey**, and the reason is a real engine behaviour found along the way: `Script()` emits an object together with what the in-memory catalog holds about it, so compiling the statement set gives `BenchData1` a generated order and **every sweep after that emits 34 characters more for that one object**. That was localized by measurement (a second survey pass that named the object and the delta), not guessed. The warm setup therefore compiles the statement set *before* its own sweep, so that every sweep on that server emits the same text. This is expected behaviour rather than a defect — a plan's generated order is a catalog object like any other — but it is the kind of thing worth a second look, and it is written up in the document's "What these numbers do not mean".

### Validation run

- `dotnet build Dataphor.slnx -c Release` — 0 errors. `dotnet build Dataphor.slnx` (Debug) — 0 errors.
- The benchmark program with no arguments, three times: **322 s, 328 s and 324 s**, exit 0, every iteration of every case succeeded. `--filter '*CatalogLoadBenchmarks*'` on its own: **220 s**, exit 0. `--filter '*CatalogStoreWarm*'`: exit 0 with the one-class-matched message described above.
- `dotnet test tests/DAE.Server.Tests --no-build --filter Name=TheTimingScriptsRunAndTheirNumbersMatchTheBaseline --logger "console;verbosity=normal"` — 1 passed (run because `docs/perf-baseline.md` is edited).
- `python tools/docs-size-check/check_size.py` — 42 files, 0 over. `python tools/docs-link-check/check_links.py` — 3,969 links, 0 errors; that the new document is actually scanned was proved by breaking one of its links, seeing the error, and restoring it. `python tools/docs-migration-notes/check_notes.py` — 243 entries, 0 errors.
- **No migration-notes entry**, and none is owed: nothing an application, a deployment script or a custom extension can notice changes. The one public-surface change is an added `Connect(SessionInfo)` overload on `BenchmarkServerInstance`, a type in a program nothing ships.

### Tests

**No new NUnit test, deliberately.** This ticket adds a benchmark and a document and changes no engine behaviour, so there is nothing to characterize; the project's testing rule asks for a characterization test from a ticket that ports or changes a subsystem's behaviour. What keeps the numbers honest is inside the benchmark, the way `DdlDmlMix` does it: `CheckTheSweepDidTheWholeJob` raises if a sweep emits fewer characters than the survey's sweep of the same catalog did, or a different number from this case's first sweep; `ParseEveryObjectScript` raises if a script does not parse cleanly or if the survey handed it nothing; the template build and every registration raise rather than continue, so a half-built catalog ends the run instead of being measured.

### Known gaps, stated rather than papered over

- **The load is not split between the store read and the compile.** Only the parse was separated (about 1 %). Splitting the other two needs a benchmark against the catalog store's own API rather than through D4; the document says so and says why it is not worth building, the total being a second or two.
- **The parsed scripts are `Script()`'s output, not the bytes the store holds**, because an object's stored script is not reachable from D4. Same statements, same language; the document says so where it uses the number.
- **`PlanStatistics` is the same in both prepare arms.** It records the compile that produced the plan, so a plan served from the cache carries the original compile's figures; only the wall clock shows the cache. The per-statement table in the document is labelled accordingly. A reviewer reading the raw program output will see the two arms' printed statistics agree — that is expected, not a sign the cache was off (the wall-clock arms differ by a factor of sixty-five).
- **The short measurements are noisy in relative terms** — the parse and the two prepare arms moved by up to 24 % across four runs of the same build. The document states each measurement's spread and says the conclusions turn on orders of magnitude.
- **The program prints to standard output during its setup** (template build cost, object counts, per-statement plan statistics), because BenchmarkDotNet's summary cannot hold any of it and the document needs all of it. Those lines are printed from the template build and the survey only, never from a measured region.
- **The three templates' build cost is wall clock nobody times**: 4.5 to 8.3 s apiece per run. Both the README and the document say so, so that a run's cost is not read as the sum of the published means.

## Use cases to exercise

- **Reproduce the headline numbers.** `dotnet build Dataphor.slnx -c Release`, then `artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*CatalogLoadBenchmarks*'`. Expect about 220 s, exit 0, and means within the spread the document records. The two sweeps are the pair to look at: if the second is not far cheaper than the first, the sweep has stopped forcing a load and the document's central number is void.
- **Check the whole program still fits a ticket.** A no-argument run should be about five and a half minutes and exit 0. If it is much longer, the iteration counts and the shared-warm-server arrangement are where to look.
- **Check the honesty guards fire.** Pointing a sweep at fewer objects, or letting a registration fail, should end the run rather than publish a faster mean.
- **Check the published tables against the export.** `artifacts/benchmarks/results/DAE.Benchmarks.CatalogLoadBenchmarks-report-github.md` is the export; the document's tables are its means with derived columns (the load, the cost per object, the parse's share) worked out beside them, plus the object counts and plan statistics from the program's printed lines. The document's last section says exactly that, so the derivation can be rechecked.
- **Check the privacy rule.** No library name, schema, count or path from any application appears in the new document or in the benchmark; the machine is named only by the `dev-slow` label, and BenchmarkDotNet's environment header (processor model, Windows build) is deliberately not carried in.
