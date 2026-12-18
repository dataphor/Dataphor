# Compiled catalog and precompilation: the research

[WS14 of the modernization plan](modernization-plan.md#ws14-research-compiled-catalog-and-precompilation) asks one question: would compiling catalogs or query plans into .NET assemblies be worth building? It is a research workstream, so its output is numbers and a recommendation rather than code, and this page is where both go.

The workstream has two halves and this page holds them both. The first — **how much time is there to win?** — was measured by `research-catalog-load-profile` and is the first half of this page. The second — whether compiling scalar expression subtrees to delegates with `System.Linq.Expressions` pays — was measured by `research-expression-compilation-spike` and is the second. [The recommendation](#the-recommendation), which covers all four of WS14's questions, is at the end.

The thing that second half measures is no longer in the tree. `research-scalar-expression-compiler` built a prototype that replaced an eligible scalar expression subtree in a query plan with one plan node holding a compiled delegate (`CompiledScalarNode`, internal to the engine assembly), switched off unless the `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` environment variable was set and turned on by nothing in the product. **The owner accepted [the recommendation](#the-recommendation) on 2026-12-17, and the prototype was then removed together with the equivalence fixture and the benchmark class that measured it; the numbers on this page are what remains of it.** Everything below was measured against it while it was there, and the code is in the branch's history (`ticket(implement): research-scalar-expression-compiler` and the two commits after it) for anyone who wants to read it. With it gone the engine generates no code at run time anywhere.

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
| Wall clock of the run | about five and a half minutes for the whole benchmark program as it stood when these numbers were taken, two classes (322 s, 328 s and 324 s on the three whole runs behind the spread figures below). It was about six minutes while the expression-compilation class was the third of them, and it is about six minutes again now that `ColumnReferenceBenchmarks` is; `CatalogLoadBenchmarks`' own share is unchanged at about 210 s |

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

This page states the answer and filed no decision ticket of its own: one decision covered all of WS14, and [the recommendation](#the-recommendation) below is what it was taken against.

## What compiling scalar expressions buys

This is the second half of the workstream: what the prototype described at the top of this page was worth. It was measured by `ExpressionCompilationBenchmarks` in the same benchmark program — a class removed with the prototype, so these numbers cannot be regenerated without restoring both — and all of it is prototype numbers: nothing in the product ever turned the prototype on.

### What was measured, and the three arms

One table of 30,000 rows on the in-memory device, with an integer key and three other integer columns, scanned once to the last row through a cursor, with two expressions in the plan:

- a restriction whose predicate is 25 plan nodes — `(X > 10) and (Y <> Z) and ((X + Y) > Z) and not (Z > (X * 2)) and ((-Z) <= Y)`, which uses nine of the prototype's sixteen eligible node types and reads a column ten times per row — and
- an `extend` whose column expression is 7 nodes of arithmetic over three columns.

29,645 of the 30,000 rows pass the predicate, so one iteration of the measurement evaluates 957,515 plan nodes and reads 388,935 columns. The benchmark counts the rows it reads and sums the extend's column, and fails unless both match what the benchmark works out in C# from the same arithmetic, so an iteration that did less work, or an evaluation path that answered differently, fails rather than publishing a number.

Three arms over one server, one catalog and one filled table — which no arm writes to and all three scan identically — each with plans of its own, compiled while that arm's switches were set and prepared on a session whose plan cache is off, and each checked against the prototype's compiled-subtree count — nought in the first arm and two in the other two, which is what stops two arms from quietly being one measurement published twice:

| Arm | What it is |
|---|---|
| Interpreted | The shipped engine. The prototype's switch is off, so every one of those 957,515 nodes goes through `PlanNode.Execute`. |
| Compiled, without the hoist | The prototype, with its compiled column read doing the same by-name column lookup the interpreter does on every row. What this removes, and all it removes, is the per-node `Execute` frame. |
| Compiled | The prototype as it stands: the same delegates, with the column index memoized on the row type it was resolved in. |

And a **bare scan** of the same table — no restriction, no extend — measured in each arm, which is what the cursor, the device and the row marshalling cost with no expression in the plan. It compiles nothing in any arm, so the three figures are a control, and subtracting it is what turns a scan's wall clock into the expressions' share of it.

| | |
|---|---|
| Label | `dev-slow` |
| Date | 2026-12-01 |
| Configuration | **Release**, .NET 10, Windows x64 |
| Machine | the same machine class as the first half of this page: one slow development laptop, nothing deliberately competing |
| Measured by | `ExpressionCompilationBenchmarks`, six cases, one warmup and fifteen measured iterations each, one invocation per iteration |
| Wall clock of the run | about 32 seconds for this class on its own; about six minutes for the whole benchmark program, which is what it cost while this class was in it |

The export, with the arm names spelled out (BenchmarkDotNet abbreviates the longest to `Compi(...)Hoist [23]`) and its environment header left out, for the reason the first half of this page states:

| Case | Arm | Mean | Error | StdDev |
|---|---|---:|---:|---:|
| the scan with a restriction and an extend | Interpreted | 392.8 ms | 56.59 ms | 52.94 ms |
| the bare scan | Interpreted | 131.8 ms | 10.87 ms | 10.17 ms |
| the scan with a restriction and an extend | Compiled, without the hoist | 324.6 ms | 23.53 ms | 22.01 ms |
| the bare scan | Compiled, without the hoist | 118.6 ms | 11.71 ms | 10.95 ms |
| the scan with a restriction and an extend | Compiled | 216.4 ms | 22.40 ms | 20.96 ms |
| the bare scan | Compiled | 122.9 ms | 11.05 ms | 10.34 ms |

`Error` is half of BenchmarkDotNet's 99.9 % confidence interval and `StdDev` the standard deviation of the fifteen iterations; under `RunStrategy.Monitoring` outliers are reported and not removed, so they are inside the means. The three bare scans agree inside their own spread, which is the control doing its job.

**So the prototype makes this scan about 1.8 times faster** — 216 ms against 393 — and the three bare scans put the cursor's own cost at about 124 ms of either figure. Subtracting it:

| Arm | The whole scan | The expressions' share | What it removed |
|---|---|---|---|
| Interpreted | 392.8 ms | 268 ms | |
| Compiled, without the hoist | 324.6 ms | 200 ms | 68 ms — the per-node `Execute` frame |
| Compiled | 216.4 ms | 92 ms | a further 108 ms — the column-index memo |

**The prototype removes about two thirds of the expression time, and most of what it removes is the memo rather than the compilation.** Seven runs were taken, five of this class alone and two inside a whole-program run (the first three of them before the class was changed to share one server between its cases, which is setup work and outside every measured region). The total saving came out between about 160 and 180 ms every time, but its split moved: the memo was worth 108 to 139 ms and the dispatch saving 28 to 68 ms, which is the memo taking between 61 and 83 per cent of the gain. The dispatch saving is the part to read carefully — at 28 to 68 ms against an interpreted arm whose own standard deviation is 21 to 55 ms, **compiling the expressions to delegates is, on its own, at the edge of what this measurement can resolve.** The memo is not: 108 ms is well outside any run's spread.

### Why the memo is worth that much, and whether it hits

The memo's hit rate was the open question `research-scalar-expression-compiler`'s review parked at the site, because the memo holds **one** entry per compiled column reference, matched by reference on the row type: a site fed rows whose type is built per row would miss every time and pay an allocation on top of the lookup it was meant to remove. Measured here, on one scan with counting on and outside every measured region: **388,922 hits and 13 misses**. Thirteen is exactly the number of compiled column-reference sites in the two expressions, so every site misses once and hits on every row after that. For a scan the memo is as good as it can be; that says nothing about a site fed a row type built per row, and the follow-up the recommendation names still owes that case.

What one miss saves is worth stating, because it is why half the expression time is here at all. `StackColumnReferenceNode` resolves its column by name on every execution — the branch that would have bound a column position is compiled out of this engine — and `Columns.IndexOf(string)` is not a dictionary probe: it takes `lock (this)` on the column list, allocates a `List<string>` for the ambiguity report and an `IntegerList` for the matches, does a dictionary lookup per namespace depth and adds the matched name to the list. That is a lock and some four allocations **per column read per row**, and the measurement puts it at 0.28 to 0.36 µs a read. The memo replaces all of it with a reference comparison.

### What it costs at prepare time

Building the delegates lands in `PlanStatistics.OptimizeTime`, which is where the prototype's cost is paid — once per plan, on every plan-cache miss. Each arm prepared each statement twenty times with the plan cache off and reported the mean:

| Arm | `OptimizeTime`, the scan with the expressions | `OptimizeTime`, the bare scan |
|---|---|---|
| Interpreted | 0.108 ms | 0.003 ms |
| Compiled, without the hoist | 4.203 ms | 0.003 ms |
| Compiled | 2.583 ms | 0.003 ms |

**Compiling the two subtrees of this one statement costs about 2.5 to 6 ms**, against about a tenth of a millisecond without it. Over seven runs the two compiled arms gave 2.58 to 6.06 ms and the spread *inside* one arm was as wide as the difference between them, so read that as one figure with a range and not as two: the arms compile the same two subtrees, and which of them ran first in the process is worth more than the hoist is. The bare scan's figures are the control again — nothing is compiled there in any arm.

Put beside the per-row gain, that is the whole case for and against in one line. This plan saves 5.9 µs a row, so **the compile pays for itself somewhere around 400 to 1,000 rows.** A plan prepared once and run over a large table is far past that; a plan prepared on a cache miss and run over three rows is far short of it, and loses by a couple of milliseconds. A server with a 100-plan cache and an application that prepares constantly sits nearer the losing end than the winning one. Nothing here measures how often a real application is on which side of that line, and this repository has no corpus that would say.

### Against the interpreter's own floor

[perf-baseline.md](perf-baseline.md) records the `Timing` coverage script — a ten-million-iteration counting loop, which is the interpreter's per-node cost and nothing else — at 17,764 ms in **Debug**, which is 1.78 µs per loop iteration. An iteration is an assignment, an addition and two leaves, so four node executions at least: at most about 0.45 µs per node execution, in Debug.

This measurement's own arithmetic, in **Release**: 268 ms of expression time over 957,515 node executions is at most **0.28 µs per node execution** — at most, because some of that difference is the restriction and the extend nodes' own per-row work rather than the scalar nodes'. Of that 0.28 µs, the prototype removes about 0.07 µs per node by taking away the `Execute` frame (29 to 71 nanoseconds across the runs), and the memo removes about 0.3 µs per *column read*, of which this plan does 13 per row.

The two figures are not comparable as a ratio — one is Debug and one is Release, and the node mixes differ — and the point of putting them beside each other is the order of magnitude: **the interpreter costs a few tenths of a microsecond per plan node, and what compiling a subtree to a delegate takes off that is tens of nanoseconds.** The rest of what looks like a win for code generation here is a name lookup that no code generation is needed to remove.

### What it would cost to have

The measurement is one half of the ledger. The other half, stated plainly, is what a deployment would be taking on if this were switched on:

- **A second evaluation path over sixteen node types.** Every future change to any of them — `ValueNode`, the two stack references, six integer comparisons, four integer arithmetic operations and the three Boolean connectives — has to be made twice and kept in step, in the node and in the emitter that mirrors it. The emitter already has to know that `IntegerNegateNode` is unchecked where the other three arithmetic nodes are checked, and that the Boolean nodes must call `BooleanUtility` rather than `AndAlso`/`OrElse`, which would both skip an evaluation D4 does not skip and get nil wrong.
- **A seam with device translation that is a correctness condition, not a tuning choice.** `research-scalar-expression-compiler`'s review found and fixed the one real defect of the prototype there: `DeviceSupported` is set per node, so the *condition* of a restriction that the catalog device or an SQL device will execute is not itself marked, and compiling it both wasted the work and broke the device's own translation, which type-tests those children. A second evaluation path meets device translation at every such node, and that is the worked example of what the first bullet costs.
- **A prepare-time cost on every plan-cache miss**, measured above, and the break-even in rows that comes with it.
- **A coarser error locator as soon as the node set is widened.** With the current sixteen it is not observable — the only error any of them can raise is an overflow, which `PlanNode.Execute`'s handler turns into a message with no locator in either arm — but the wrapper is the node a handler sees, so the moment the set includes anything that raises a `RuntimeException`, a `CompilerException` or a `NullReferenceException`, an error reports the subtree's position instead of the failing child's. Widening the set owes a differential test on an error's reported line.
- **A narrow set, so a narrow benefit.** The zeros in the previous ticket's measurements say where it stops: a cast, a conversion, a string or decimal comparison, an `IsNil`, an `if` expression and `div`, `mod` or `/` all end a subtree. `ScanTable` compiled 520 subtrees and `Conditionals`, `Exceptions` and `NilLibrary` compiled none. Most D4 is not in the set, and widening it is where the costs above grow.
- **A measurement only as trustworthy as its equivalence fixture.** `CompiledScalarExpressionTest`, removed with the prototype, ran twelve coverage scripts with the prototype on and held each to its recorded result: `ApplicationTransactions`, `BooleanLibrary`, `Conditionals`, `Exceptions`, `IntegerLibrary`, `NilLibrary`, `NodeOptimization`, `Operators`, `ScanTable`, `Tables`, `Views` and `_3VLProofs`, plus a nil case and the device-support case, and 66 cases of the suite's ownership, cursor and application-transaction fixtures were run with the switch set by hand. **The rest of the corpus was never run with the prototype on** — the whole of the device, frontend, debugger and store coverage, and every script outside that list — so "it answers the same" is a claim about those scripts and not about the product.
- **Unreachable from outside the engine assembly, by design.** The node and its switches were `internal`; the equivalence fixture and this benchmark reached them by reflection. That was deliberate — no custom C# extension could build against something this report might delete, which is why deleting it broke nothing — but it meant productionizing it would also have meant deciding what it looks like from outside, starting with a supported setting in place of an environment variable.

## Does ahead-of-time compilation of whole operators deserve more than a paragraph?

No. The whole wall clock of preparing a statement is about 0.9 ms, the engine's own compile time for one is between 0.007 and 0.28 ms, and the plan cache already takes a repeat prepare down to 14 µs. There is no room in those numbers for precompiling whole operators to be worth a build step.

The plan's own position was that this idea is attractive only if expression compilation shows a large gain, and the section above says what that gain turned out to be: large for a long scan, but mostly from removing a name lookup rather than from generating code — and bought with a prepare-time cost of its own, which is the quantity ahead-of-time compilation would have to remove. So this is where the idea stops. Nothing in WS14 found a cost that precompiling an operator ahead of time would take away: the catalog's `create` scripts are parsed and compiled lazily for a second or two per deployment, a statement compiles in under a millisecond, and the plan cache already removes the repeat of that.

## The recommendation

**Revert the prototype, and take the column-index memo on its own.**

For a newcomer, the whole of WS14 in five sentences. Compiling the catalog into an assembly would remove one to two seconds of lazily paid, one-off work per deployment, against a second source of truth for the catalog and an invalidation story for every DDL statement; the measurement does not support building it. Precompiling whole operators ahead of time would remove a cost that is already under a millisecond and already cached; there is nothing there either. Compiling small scalar expressions into .NET delegates **does** make a long scan nearly twice as fast, which is a real result — but most of that gain — between three fifths and four fifths of it, run to run — is one small thing inside it: the engine looks a column up by name, taking a lock and making four allocations, once per column per row, and the prototype remembers the answer instead. The part that actually needs generated code is worth tens of nanoseconds a node, which on this machine class is inside the noise of the measurement that found it. So the thing to keep is the idea, not the code.

What that means concretely:

- **The prototype is reverted.** Carried out by `ws14-precompilation-decision`: `CompiledScalarNode`, `CompileScalarExpressionVisitor`, the gated call in `Compiler.OptimizeNode`, the equivalence fixture, the benchmark class of this report and the `System.CompiledScalarNode` row of the registered-class inventory. (No project-file lines, though this bullet once named two: `build-globbing-cleanup` had replaced the explicit file lists the prototype added to with globs by the time the decision was taken.) The numbers above are the part worth keeping, and this page keeps them; the implementation stays in the branch's history (`ticket(implement): research-scalar-expression-compiler` and the two commits after it) for anyone who wants to resurrect it.
- **A follow-up ticket memoizes the column index in `StackColumnReferenceNode` itself**, which needs no code generation, no second evaluation path, no prepare-time cost and no wrapper between an error and its locator. It is filed as `remember-a-columns-position-per-row-type`, with the revert as its prerequisite. What it has to cover: the memo is per node instance and a plan node is shared by every execution of a cached plan, including concurrent ones, so it has to be a single reference assignment whose benign race recomputes the same answer (the prototype's own memo is written that way for the same reason); a site fed rows whose type is built per row would miss every time and pay an allocation, so it owes either a measurement of that case or a fallback after a miss; the saving measured here was measured *inside* the compiled path, so the ticket owes its own before-and-after on the interpreter, which the benchmark program is the place for; and it changes a per-row path of the shipped engine in a public class, so it owes a characterization test for a column read whose row type changes between executions. **It has landed**: its before-and-after on the interpreter is in [perf-baseline.md](perf-baseline.md), under what remembering a column's position was worth, and it puts half of the same scan's expression time at 0.29 to 0.33 microseconds a column read - inside the 0.28 to 0.36 above, measured with none of the same code. Of the four requirements it took the first, the third and the fourth; the second it declined, recording the per-row row type case as an unmeasured tripwire at the site rather than building a second mechanism for it, because that case costs one small allocation and a reference comparison on top of the lookup the memo removes.

Keeping the prototype was the alternative, and it was declined. Had it been kept, keeping it **switched off** would have been the only defensible form of that — it was a measurement artifact, and this page is its record. What productionizing it would have had to cover, recorded here so that a reopening of the question starts from it rather than from scratch: a supported setting in place of the `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` environment variable, and a decision about what `ShouldEmitIL` — a column of the `Sessions` table, and today inert — means then; a deliberate widening of the node set, starting with the conversion nodes so that a cast does not end a subtree, and the `Long`, `Decimal` and `String` comparison families; the locator question settled, with the differential test it owes; the equivalence fixture widened from twelve coverage scripts to the whole corpus; and an answer to the prepare-time cost for an application that prepares constantly and reads few rows.

The decision was one decision for all of WS14, and the owner took it on 2026-12-17: accept, as recommended. [The plan's WS14 section](modernization-plan.md#ws14-research-compiled-catalog-and-precompilation) and decision D13 record it.

## What these numbers do not mean

**They are Release.** The timing-script numbers at the top of [perf-baseline.md](perf-baseline.md) are Debug and must never be compared with these.

**They are one machine class.** Four runs of the same build were taken within the hour, three of the whole program and one with `CatalogLoadBenchmarks` filtered. The two long measurements moved by at most 11 % across them — warm start by 2–4 % at the two smaller sizes and 11 % at the largest, first use by 0.5–6 % — and the second sweep by at most 6 %. The three short ones are noisier in relative terms, as a measurement of twenty or fewer milliseconds on this machine class is: the parse moved by up to 24 %, the cache-off prepare by up to 16 % and the cached one by up to 23 %. That is why the conclusions above turn on these numbers' order of magnitude and not on their third digit. Across machine classes nothing here transfers at all.

**BenchmarkDotNet says the four short measurements are below the time it likes to measure.** It warns, once per case, that the minimum observed iteration is “very small” and recommends raising it to at least 100 ms — against 49 to 77 µs for the cached prepare, 4.4 to 4.7 ms for the uncached one, and 11 to 20 ms for the parse and the second sweep. That warning cannot be answered here and is not a defect: the job runs one invocation per iteration on purpose, so that an iteration is exactly one engine's life or one sweep of the whole catalog, and BenchmarkDotNet's own remedy — batching more operations into an iteration — would change what is being measured. It is the same fact as the spreads above, said by the tool, and it is why the conclusions here turn on factors of sixty and a hundred rather than on the third digit of anything.

**The sweeps are a ceiling, not a workload.** Touching every object in the catalog is not what an application does; it is the measurement that bounds what a catalog assembly could win.

**The expression measurement is one plan shape, and a favourable one.** A 25-node predicate and a 7-node extend over 30,000 rows of an in-memory table is the shape that shows a per-row evaluation cost most clearly, which is why it was chosen; a statement that touches three rows, or one whose expressions a device translates into SQL, compiles nothing or gains nothing and pays the prepare cost either way. The per-node and per-column figures derived from it are divisions of two measured means, not measurements of their own, and the per-node one is an upper bound: some of the difference between the two scans is the restriction and extend nodes' own per-row work.

**The dispatch saving is inside the noise and the memo is not.** That asymmetry is the reading that matters, and it is why this page quotes the split as a range over seven runs rather than as a ratio from one.

**`Script()` emits an object together with what the in-memory catalog holds about it.** Two consequences worth knowing if these numbers are re-measured: the sweep is the handle that forces a load, but its own emit work is in both sweeps' numbers (which is why the pair is subtracted rather than read separately), and the text it returns can grow as the rest of the catalog comes into memory — compiling the statement set gives `BenchData1` a generated order, and every sweep after that emits 34 characters more for that one object. The benchmark's self-check is a floor plus equality between a case's own iterations for that reason, and `CatalogLoadBenchmarks` says so where it checks.

**Nothing here gates.** Like the benchmark numbers in `perf-baseline.md`, these have no machine-readable copy and no comparison step. They are a decision record, not a tripwire.

## How to regenerate these numbers

```
dotnet build Dataphor.slnx -c Release
artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*CatalogLoadBenchmarks*'
```

Release, not Debug — the program says so on standard error if it was built in Debug. The catalog-load run takes about three and a half minutes (210 to 220 s measured); with no arguments the whole program takes about six minutes and measures `EngineBenchmarks` and `ColumnReferenceBenchmarks` as well, whose numbers go into [perf-baseline.md](perf-baseline.md) instead. **The expression-compilation half of this page cannot be regenerated as the tree stands**: its benchmark class went with the prototype, so reproducing those numbers means restoring both from the branch's history first. A filter that matches only one of the three classes makes BenchmarkDotNet print `The filter '<the one given>' that you have provided returned 0 benchmarks.` once per class it did not match, and list that class's cases; the run is still a success and exits zero.

Each run writes an export per class under `artifacts/benchmarks/results/` — `DAE.Benchmarks.CatalogLoadBenchmarks-report-github.md`, and `DAE.Benchmarks.ExpressionCompilationBenchmarks-report-github.md` while that class existed — and those are the markdown tables carried into this document by hand, the way [coverage-report.md](coverage-report.md) carries the coverage tool's output in by hand. The tables above are not those exports verbatim: they are the exports' means with the derived columns — the load, the cost per object, the parse's share, the expressions' share of a scan — worked out beside them, and with the object counts, the template build cost, the per-statement plan statistics, the compiled-subtree counts and the memo's hit rate taken from the lines the program prints to standard output during its setup. Leave BenchmarkDotNet's environment header out, as above. [tests/Dataphor.Benchmarks/README.md](../tests/Dataphor.Benchmarks/README.md) says what each benchmark does, what a run costs and why the program is configured as it is.
