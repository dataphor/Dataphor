# Compiled catalog and precompilation: the research

[WS14 of the modernization plan](modernization-plan.md#ws14-research-compiled-catalog-and-precompilation) asks one question: would compiling catalogs or query plans into .NET assemblies be worth building? It is a research workstream, so its output is numbers and a recommendation rather than code, and this page is where both go.

The workstream has two halves and this page holds them both as they are measured. The first half — **how much time is there to win?** — is below, measured by `research-catalog-load-profile`. The second — whether compiling scalar expression subtrees to delegates with `System.Linq.Expressions` pays — is `research-expression-compilation-spike`'s, and it will add its sections and the recommendation that covers all of WS14 to this page.

The thing that second half measures already exists in the tree: `research-scalar-expression-compiler` built a prototype that replaces an eligible scalar expression subtree in a query plan with one plan node holding a compiled delegate (`CompiledScalarNode`, internal to the engine assembly). **It is off unless the `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` environment variable is set, nothing in the product sets it, and reverting it is one of the outcomes the recommendation may choose.** It is the only place the engine generates code at run time, and the class's own remarks carry what it compiles, what it deliberately does not, and the two behaviour changes it brings with it.

Nothing here is a performance measurement of the product. These are the numbers a decision is being made against, taken on one machine class, and [perf-baseline.md](perf-baseline.md) is the document that records how fast the engine is in general.

## The question the load profile answers

A Dataphor server loads its catalog **lazily**. On a start against an existing catalog it resolves only the core system objects and the system data types; every other object — every operator, table variable, scalar type, reference — stays in the store until something asks for it by name. Asking for it runs `ServerCatalogDeviceSession.LoadCatalogObject`, which computes a load order over the object and everything it depends on and then, for each of those, **parses and compiles the `create` statement the store holds for it** (`LoadPersistentObject`, in the same file).

That parse-and-compile on first use is exactly what a prebuilt "catalog assembly" would remove. So the first thing to know is how much of it there is.

## What was measured

| | |
|---|---|
| Label | `dev-slow` |
| Date | 2026-12-01 |
| Configuration | **Release**, .NET 10, Windows x64 |
| Machine | one slow development laptop, nothing deliberately competing — the slower of the two machine classes the root [AGENTS.md](../AGENTS.md) quotes suite timings for. "Quiet" means no other work was started on purpose, not that the machine was idle |
| Measured by | `CatalogLoadBenchmarks` in [tests/Dataphor.Benchmarks](../tests/Dataphor.Benchmarks), six measurements at each of three catalog sizes, one warmup and five measured iterations each |
| Wall clock of the run | about five and a half minutes for the whole benchmark program, both classes (322 s, 328 s and 324 s on the three whole runs behind the spread figures below) |

A label rather than a machine name, and Release rather than Debug, for the two reasons [perf-baseline.md](perf-baseline.md) states: absolute times are comparable only within a machine class, and this repository is public. The export's own environment header — processor model, Windows build, SDK build — is in the run's log under the git-ignored `artifacts/benchmarks/`, and is not carried in here.

### The catalog

"Realistic" is built out of what this repository already ships, because no application's schema, library names or object counts may reach a public document. Each measured instance registers `Frontend`, `Security`, `System.Internet` and `TestFramework.Controls` — which bring in `SimpleDevice` and `TestFramework` as requisites — and the three data-shaped samples `Sample.Rental`, `Sample.DetailAdd` and `Sample.Forms`. No library here names a SQL device, so nothing in the measurement needs a database server.

On top of that sits a **generated block** of D4 that is this repository's own invention, and whose size is the one thing about the catalog that can be chosen. It is written as *groups*: one group is a data table with a key and an order, a lookup table with a key, a reference between them, a view joining them and an operator — five named catalog objects, the shape an application's own library has. Three sizes were measured, so that the report can say whether the cost of an object is flat or rising rather than quoting one catalog's total.

| Groups | Catalog objects | All objects | Of which operators | Base table variables | Views | References |
|---|---|---|---|---|---|---|
| 10 | 1,627 | 2,567 | 1,238 | 102 | 38 | 100 |
| 40 | 1,777 | 3,197 | 1,268 | 162 | 68 | 130 |
| 120 | 2,177 | 4,877 | 1,348 | 322 | 148 | 210 |

"Catalog objects" is `Count(CatalogObjects)` — the top-level objects a name resolves to, which is the set the sweeps below visit — and "all objects" is `Count(Objects)`, which also counts columns, keys, orders and constraints. The shipped set dominates: a bare engine already carries about 1,078 operators and 23 scalar types from the System library alone, so of the 1,238 operators in the smallest catalog above, roughly 150 come from the registered libraries and ten from the generated block. The benchmark prints the full breakdown by object type for each size; the columns above are the ones the numbers below turn on.

**Building one of those instances costs 4.6 to 8.3 seconds of wall clock that BenchmarkDotNet does not time**, once per size per run — registering the libraries and running the generated block. Do not read a run's cost as the sum of the published means.

## A warm start on a realistic catalog

This is `EngineBenchmarks.CatalogStoreWarm` with a real catalog in place of one holding only the System library: a server started on a copy of a populated instance directory, then stopped.

| Groups | Warm start | The same, empty catalog ([perf-baseline.md](perf-baseline.md)) |
|---|---|---|
| 10 | 966.7 ms | 300.6 ms |
| 40 | 949.1 ms | |
| 120 | 954.6 ms | |

**It does not move with catalog size at all** — the three figures differ by less than their own standard deviations, and the second run gave 975.8, 958.0 and 944.1 ms, moving in the other direction. That is the lazy load showing: a start reads the store's headers and the registered-library list and loads no object, so trebling the number of objects in the catalog changes nothing.

What it *does* cost is about 650 to 700 ms more than the empty-catalog case — a range rather than a figure because that case moves too: `perf-baseline.md` records 300.6 ms for it and reruns of the same build have given 250 to 300 ms. The difference is the nine library folders: attaching each library, loading the assemblies three of them carry, and the device and class-loader setup that goes with them. That cost is a function of how many libraries a deployment registers, not of how large their catalogs are, and a catalog assembly would not touch it.

## First use of every object

On a warm-started server that has loaded nothing, `select Script(<name>)` was evaluated once for every catalog object, which resolves the object by name and so drives the load. The same sweep was then measured on a server whose setup had already swept it, where every object is already in memory. The pair is self-checking: if the second sweep were not markedly cheaper, the handle would not be forcing a load.

| Groups | First use | Second use | The difference — the load | Per catalog object |
|---|---|---|---|---|
| 10 | 982.5 ms | 15.5 ms | 967.0 ms | 0.59 ms |
| 40 | 1,286.9 ms | 16.9 ms | 1,270.0 ms | 0.71 ms |
| 120 | 2,130.0 ms | 22.8 ms | 2,107.2 ms | 0.97 ms |

The second sweep is sixty to a hundred times cheaper than the first, so the handle is doing what it is meant to. What the second sweep costs — 15 to 23 ms — is the resolution and the emit, which the first sweep pays as well; subtracting it leaves the load.

**Loading a whole realistic catalog costs one to two seconds, and the cost per object is about 0.6 to 1.0 ms.** The rise across the three rows is not the catalog getting dearer per object as it grows; it is the mix changing. The marginal cost of the generated objects is flat: the step from 10 to 40 groups adds 150 objects and 303 ms of load, and the step from 40 to 120 adds 400 objects and 837 ms, which is **10.1 and 10.5 ms per group, or about 2.0 ms per application object** either way. Working backwards, the 1,577 shipped and System objects at the smallest size cost about 0.55 ms each. An application's table, view, reference and operator each cost roughly four times what one of the System library's operator declarations costs, and both are flat in the size of the catalog they sit in.

### Where that cost goes

The ticket asked for the load to be divided between the store read, the parse and the compile by measurement rather than by assertion. The parse can be separated, and it is small.

| Groups | The load | Parsing every object's script | The parse's share |
|---|---|---|---|
| 10 | 967.0 ms | 11.3 ms | 1.2 % |
| 40 | 1,270.0 ms | 13.2 ms | 1.0 % |
| 120 | 2,107.2 ms | 15.6 ms | 0.7 % |

The parse figure is every object's `create` script through the D4 parser, with no store, no compiler and no server — 393 to 579 KB of D4 across 1,627 to 2,177 scripts. The scripts are the ones `Script()` emitted, not the bytes the store holds, because an object's stored script is not reachable from D4; they are the same statements in the same language, and the parser has no way to tell the difference.

So **the parse is about one per cent of a load, and the remaining ninety-nine per cent is the store read and the compile together.** This measurement does not split those two — doing so would need a benchmark against the catalog store's own API rather than through D4 — and it is not worth building, because the total it would divide is already a second or two for an entire catalog.

## What preparing a statement costs

A fixed set of six statements — a base table select, a restriction, a view with a join in it, an extend, an aggregate, and a call of a D4 operator — was prepared and unprepared against the realistic catalog, on a server whose objects were already loaded, with the plan cache off and on.

| Groups | The six statements, cache off | The same, cache on |
|---|---|---|
| 10 | 5.41 ms | 0.083 ms |
| 40 | 4.85 ms | 0.085 ms |
| 120 | 5.73 ms | 0.072 ms |

That is **about 0.9 ms to prepare a statement and about 14 µs to get one from the cache — a factor of sixty-five**, and neither figure moves with catalog size. The engine's own view of the same six, from `IServerPlan.PlanStatistics` at the largest size with the cache off, is finer grained:

| Statement | CompileTime | OptimizeTime | PrepareTime |
|---|---|---|---|
| `select BenchData1` | 0.018 ms | 0.003 ms | 0.021 ms |
| `select BenchData1 where ID = 5` | 0.047 ms | 0.057 ms | 0.105 ms |
| `select BenchView1 where Amount > 0` | 0.105 ms | 0.045 ms | 0.150 ms |
| `select BenchData1 add { Amount * 2 Doubled }` | 0.054 ms | 0.008 ms | 0.062 ms |
| `select BenchData1 group by { Group_ID } add { Count() DataRows, Sum(Amount) Total }` | 0.276 ms | 0.155 ms | 0.430 ms |
| `BenchOperator1(7)` | 0.007 ms | 0.002 ms | 0.009 ms |

No `BindingTime` column: that statistic is documented as no longer used and all of it is reported as `OptimizeTime`.

Two things to read carefully here. The six `PrepareTime` figures add up to 0.78 ms, against 5.73 ms of wall clock for the same six prepare-and-unprepare cycles, so **what the engine counts as preparing a plan is about a seventh of what a client waits for**; the rest is the plan object, the program, the security context and the unprepare. And **`PlanStatistics` is the record of the compile that produced the plan**, so the figures the cache-on arm prints are not a cache hit at all: they are the compile that filled the cache. The two arms are therefore two independent compiles of the same six statements, and their figures come out the same size rather than sixty-five times apart — re-measured 2026-12-01, the six `PrepareTime` figures total 0.770 ms in both arms at the largest size, while one statement at the middle size came out 0.176 ms in one arm against 0.069 ms in the other, which is the spread of one compile against another and not an effect of the cache. **Only the wall clock above shows the cache working.**

## Could a catalog assembly buy anything?

**The quantity it would remove is the parse and compile of stored `create` scripts on first use: 0.6 to 1.0 ms per catalog object, one to two seconds for every object in a realistic catalog, of which about one per cent is the parse.** It would not touch the warm start, which is flat in catalog size and dominated by library attachment, and it would not touch plan compilation, which is sub-millisecond and already cached.

And no deployment pays the whole one to two seconds. The load is lazy and per object, so an application pays only for the objects it actually touches, once, spread over the first use of each — a form that opens one browse over three table variables pays for those and their dependencies, not for 1,238 operators. The one-to-two-second figure is the ceiling, reached only by something that sweeps the catalog.

Against that, the plan's own WS14 section already lists what building it would cost: a second source of truth for the catalog, a build step inside the server, an invalidation story for `alter` statements, and security data that still needs a store regardless. Each of those is permanent complexity in the subsystem that this port has already found the most defects in.

**The measurement does not support building it.** A second or two of lazily paid, one-off work, against a second source of truth for the catalog and an invalidation story for every DDL statement, is not a trade this codebase should make. If the question is reopened, the thing to re-measure first is the *marginal* figure — about 2.0 ms per application object — because that is what would grow if a deployment's own libraries ever became much larger than the shipped set is.

This page states the answer and files no decision ticket. One decision ticket covers all of WS14, and `research-expression-compilation-spike` files it.

## Does ahead-of-time compilation of whole operators deserve more than a paragraph?

No. The whole wall clock of preparing a statement is about 0.9 ms, the engine's own compile time for one is between 0.007 and 0.28 ms, and the plan cache already takes a repeat prepare down to 14 µs. There is no room in those numbers for precompiling whole operators to be worth a build step; the final recommendation should say so in a sentence and spend its length on expression compilation instead, which `research-expression-compilation-spike` measures.

## What these numbers do not mean

**They are Release.** The timing-script numbers at the top of [perf-baseline.md](perf-baseline.md) are Debug and must never be compared with these.

**They are one machine class.** Four runs of the same build were taken within the hour, three of the whole program and one with this class filtered. The two long measurements moved by at most 11 % across them — warm start by 2–4 % at the two smaller sizes and 11 % at the largest, first use by 0.5–6 % — and the second sweep by at most 6 %. The three short ones are noisier in relative terms, as a measurement of twenty or fewer milliseconds on this machine class is: the parse moved by up to 24 %, the cache-off prepare by up to 16 % and the cached one by up to 23 %. That is why the conclusions above turn on these numbers' order of magnitude and not on their third digit. Across machine classes nothing here transfers at all.

**BenchmarkDotNet says the four short measurements are below the time it likes to measure.** It warns, once per case, that the minimum observed iteration is “very small” and recommends raising it to at least 100 ms — against 49 to 77 µs for the cached prepare, 4.4 to 4.7 ms for the uncached one, and 11 to 20 ms for the parse and the second sweep. That warning cannot be answered here and is not a defect: the job runs one invocation per iteration on purpose, so that an iteration is exactly one engine's life or one sweep of the whole catalog, and BenchmarkDotNet's own remedy — batching more operations into an iteration — would change what is being measured. It is the same fact as the spreads above, said by the tool, and it is why the conclusions here turn on factors of sixty and a hundred rather than on the third digit of anything.

**The sweeps are a ceiling, not a workload.** Touching every object in the catalog is not what an application does; it is the measurement that bounds what a catalog assembly could win.

**`Script()` emits an object together with what the in-memory catalog holds about it.** Two consequences worth knowing if these numbers are re-measured: the sweep is the handle that forces a load, but its own emit work is in both sweeps' numbers (which is why the pair is subtracted rather than read separately), and the text it returns can grow as the rest of the catalog comes into memory — compiling the statement set gives `BenchData1` a generated order, and every sweep after that emits 34 characters more for that one object. The benchmark's self-check is a floor plus equality between a case's own iterations for that reason, and `CatalogLoadBenchmarks` says so where it checks.

**Nothing here gates.** Like the benchmark numbers in `perf-baseline.md`, these have no machine-readable copy and no comparison step. They are a decision record, not a tripwire.

## How to regenerate these numbers

```
dotnet build Dataphor.slnx -c Release
artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*CatalogLoadBenchmarks*'
```

Release, not Debug — the program says so on standard error if it was built in Debug. The filtered run takes about three and three-quarter minutes (220 s measured); with no arguments the whole program takes about five and a half and measures `EngineBenchmarks` as well, whose numbers go into [perf-baseline.md](perf-baseline.md) instead. A filter that matches only one of the two classes makes BenchmarkDotNet print `The filter '<the one given>' that you have provided returned 0 benchmarks.` and list the other class's cases; the run is still a success and exits zero.

The run writes `artifacts/benchmarks/results/DAE.Benchmarks.CatalogLoadBenchmarks-report-github.md`, which is the markdown table carried into this document by hand, the way [coverage-report.md](coverage-report.md) carries the coverage tool's output in by hand. The tables above are not that export verbatim: they are the export's means with the derived columns — the load, the cost per object, the parse's share — worked out beside them, and with the object counts, the template build cost and the per-statement plan statistics taken from the lines the program prints to standard output during its setup. Leave BenchmarkDotNet's environment header out, as above. [tests/Dataphor.Benchmarks/README.md](../tests/Dataphor.Benchmarks/README.md) says what each benchmark does and why the program is configured as it is.
