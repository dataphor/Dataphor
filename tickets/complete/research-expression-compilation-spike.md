description: Measured how much faster queries run with the switched-off expression-compilation experiment turned on, wrote up what it buys and what it costs, and put one decision in front of the owner.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/BenchmarkServerInstance.cs, tests/Dataphor.Benchmarks/CatalogLoadBenchmarks.cs, tests/Dataphor.Benchmarks/EngineBenchmarks.cs, tests/Dataphor.Benchmarks/README.md, src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs, docs/precompilation-research.md, docs/perf-baseline.md, docs/modernization-plan.md, AGENTS.md, tickets/blocked/ws14-precompilation-decision.md
----
## What landed

The last of WS14's three research tickets, implemented in `ticket(implement): research-expression-compilation-spike` and reviewed here. It measured the prototype that `research-scalar-expression-compiler` built, finished [docs/precompilation-research.md](../../docs/precompilation-research.md) with a recommendation covering all four of WS14's questions, and filed the one decision into `tickets/blocked/ws14-precompilation-decision.md`. **WS14's research is done; one owner decision is open and nothing waits on it.**

| File | What |
|---|---|
| `tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs` | New, the measurement: two benchmarks (`ScanWithARestrictionAndAnExtend`, `BareScan`) across three arms as a `[Params]` enum, one shared server with a 30,000-row table, the C# that works out what the predicate keeps, the compiled-subtree and hit-rate checks, and the reflection accessor the prototype's internal switches need. |
| `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs` | Two measurement switches added to the prototype (`HoistColumnIndex`, `CountColumnBindings`) with hit/miss counters, and the emitted column read split into a plain form and a memoizing one, chosen at emit time. No change to the shipped path: with `Enabled` off nothing new is read, and `HoistColumnIndex` defaults to the behaviour the prototype already had. |
| `tests/Dataphor.Benchmarks/Program.cs` | The third class registered with its own iteration count; the class order now `EngineBenchmarks`, `ExpressionCompilationBenchmarks`, `CatalogLoadBenchmarks`, with the measured reason; the prototype's switches turned off around every class and the new class's shared server disposed after each one. |
| `tests/Dataphor.Benchmarks/EngineBenchmarks.cs` | One constant (`LiftTheMemoryDeviceRowCapScript`) made public so the new class shares the device setting rather than copying it. |
| `tests/Dataphor.Benchmarks/BenchmarkServerInstance.cs`, `CatalogLoadBenchmarks.cs` | Review: the benchmark user and password now live once, on `BenchmarkServerInstance`, instead of in a literal there plus a copy per benchmark class. |
| `docs/precompilation-research.md` | The second half of the page: what was measured, the three arms, the memo's hit rate, the prepare-time cost, the comparison with the interpreter's own floor, what the prototype costs to have, and **the recommendation**. The ahead-of-time question is answered in place, and the catalog-assembly section points at the recommendation. |
| `docs/modernization-plan.md`, `docs/perf-baseline.md`, `AGENTS.md`, `tests/Dataphor.Benchmarks/README.md` | WS14 marked answered with the result and the recommendation; the three documents that describe the benchmark program brought up to three classes and about six minutes. |
| `tickets/blocked/ws14-precompilation-decision.md` | The one decision, as a proposal: revert / keep switched off / productionize, with the recommended default written out. |

## The result, in three lines

On one scan of a 30,000-row in-memory table through a 25-node predicate and a 7-node `extend`, in Release on the slow machine class: **interpreted 393 ms, compiled 216 ms, and the cursor's own cost (the same scan with no expression in it) 124 ms of either.** So the prototype removes about two thirds of the expression time and makes the scan about 1.8 times faster.

**But 61 to 83 per cent of that removal is the column-index memo, not the generated code.** The middle arm — compiled, reading columns by name per row the way the interpreter does — isolates the two: the per-node `Execute` saving is 28 to 68 ms across seven runs, against an interpreted arm whose own standard deviation is 21 to 55 ms, while the memo is 108 to 139 ms and well outside any run's spread. Against that, delegate compilation adds 2.5 to 6 ms of `OptimizeTime` per plan-cache miss, so the compile pays for itself somewhere around 400 to 1,000 rows for this plan.

**The recommendation is therefore to revert the prototype and take the memo on its own**, in `StackColumnReferenceNode`, as a small follow-up that is described but deliberately not filed — the owner decides first.

## Review findings

Read the implement diff before the handoff. The whole diff is a measurement apparatus plus a report, so most of the review went into checking the report's arithmetic against the code that produced it and against two fresh runs, rather than into control flow.

### Reproduced, independently

Two fresh runs of `--filter '*ExpressionCompilationBenchmarks*'` (32 s each). Every conclusion reproduced; the published absolute means did not exactly, which the page's own ±11 to 15 per cent margins already allow for.

| | published | review run 1 | review run 2 |
|---|---|---|---|
| interpreted scan | 392.8 ms | 367.7 ms | 373.5 ms |
| compiled, no hoist | 324.6 ms | 326.2 ms | 320.8 ms |
| compiled | 216.4 ms | 208.5 ms | 209.5 ms |
| bare scan, mean of three arms | 124.4 ms | 116.0 ms | 116.2 ms |
| total saving | 176.4 ms | 159.2 ms | 164.0 ms |
| the memo's share of it | 61–83 % | 74 % | 68 % |
| speed-up | 1.8× | 1.76× | 1.78× |
| `OptimizeTime`, compiled arms | 2.5–6 ms | 2.7–3.0 ms | 2.6–4.9 ms |
| compiled subtrees per arm | 0 / 2 / 2 | 0 / 2 / 2 | 0 / 2 / 2 |
| memo, one scan | 388,922 / 13 | 388,922 / 13 | 388,922 / 13 |

The interpreted arm came out 5 to 6 per cent below the published mean in both runs — inside the published ±56.6 ms margin, and it is the noisiest arm in every run (one outlier above 500 ms each time, which is where its 46 to 53 ms standard deviation comes from). Nothing turns on it: the report's conclusions are the split and the order of magnitude, and both reproduced. The memo's hit rate is identical across runs, and 388,922 + 13 is exactly the 388,935 column reads the report derives from the two expressions, so that figure is arithmetic rather than a sample.

Re-derived from the source by hand and confirmed: 957,515 node executions (25 × 30,000 + 7 × 29,645, D4's `and` not short-circuiting), 388,935 column reads (10 per row in the predicate, 3 per surviving row in the extend), 13 compiled column-reference sites, the 29,645-row and 890,897,990-checksum expectations, `BareScanChecksum`, 0.28 µs a node, 0.28 to 0.36 µs a column read, 5.9 µs a row and the 400-to-1,000-row break-even.

### Fixed in this pass

- **The report described an isolation the measurement does not have.** "Three arms, each with a server, a catalog and plans of its own" — the class shares one server, one catalog and one filled table between all six cases, and only the plans are per-arm. The sentence was written before the class was changed to share a server (the same section says so two paragraphs later) and was the one place a reader could be misled about what the three arms are. Rewritten to say what is shared, what is not, and why that is sound.
- **A per-node figure rounded the wrong way.** 68 ms over 957,515 node executions is 71 ns, not 80; 28 ms is 29 ns. The report and the plan's work-item row both said "30 to 80 nanoseconds" and "about 0.08 µs". Corrected to 29 to 71 nanoseconds and 0.07 µs, in all three places. It does not move the conclusion — the point is that the figure is tens of nanoseconds — but this is a page whose whole argument is that magnitudes were measured rather than guessed.
- **An exact claim the review's runs falsify at the margin.** "The total saving came out between 160 and 178 ms every time"; review run 1 gave 159.2 ms. Hedged to "between about 160 and 180 ms". The seven-run record itself was left as the implement stage measured it — a review rewriting someone else's measured range from two runs of its own makes the record worse, not better.
- **Three documents still described a two-class benchmark program.** `AGENTS.md` (the project-layout page every agent reads first) said "in two classes with a document each", named only the other two classes and quoted five and a half minutes; `docs/perf-baseline.md` said the same in the two places that state what a run costs and how to regenerate the tables, having been updated only in its opening paragraph; and `docs/precompilation-research.md`'s own first head table said "both classes" and five and a half minutes, which contradicted the six minutes in its second head table a hundred lines later. All four brought to three classes and about six minutes, with the catalog half's figure kept as the record of the run it was measured in.
- **A warning claim that is run-dependent.** The benchmark README said flatly "No case of the other two classes warns". Review run 1 produced no warnings; run 2 produced a `MultimodalDistribution` warning on the interpreted scan. The sentence is about BenchmarkDotNet's `MinIterationTime` warning, which is genuinely absent and which the row count was chosen against — scoped to that warning, with what the class does draw on a busy machine.
- **Stale comments the diff left behind in `Program.cs`.** "One switcher over both classes", "the two benchmark classes want different ones", and a `<see cref>` pointing at `CatalogLoadBenchmarks.IterationCount` as "the one class that states a different one" when there are now two.
- **The benchmark user and password had a third copy.** `BenchmarkServerInstance.Connect()` held the pair as literals, `CatalogLoadBenchmarks` held it as two constants, and the new class added a third copy — three in one small assembly. Given one owner on `BenchmarkServerInstance`, which is where connecting lives, and both benchmark classes point at it. This is the same move the diff itself made for `LiftTheMemoryDeviceRowCapScript`, so it follows the convention the file set already has.

### Checked and found sound

- **The engine change is inert in the product, verified by reading the emit site.** `HoistColumnIndex` is read only inside `EmitStackColumnReference`, which runs only under `Enabled`; both switches would have to be set against their defaults for the new plain read to execute, and `Enabled` defaults off with no product code setting it. `CountColumnBindings` is read only in the memoized read, and both measured arms were taken with it off.
- **The plain emitted read is the interpreter's own lines.** Compared line by line against `StackColumnReferenceNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:2207`): the same nil check, the same `Columns.IndexOf`, the same `CompilerException` on a missing name, the same by-reference-or-copy tail. The shared tail `ColumnValue` is a faithful extraction of what both forms end with — the kind of extraction the review guidance asks for, done by the implementer rather than left as two copies.
- **No arm can measure another arm's plan.** Each case prepares its own plans in its own global setup with its arm's switches already set, on a session with `UsePlanCache = false`, and unprepares them in its cleanup; the compiled-subtree count is reset immediately before those prepares and asserted afterwards (nought / positive). Both review runs printed 0 / 2 / 2. The hit-rate scan and the twenty prepare-cost samples deliberately run *before* that reset, so they cannot inflate the count.
- **Resource cleanup.** `EnsureTheSharedServer` disposes the instance and rethrows if any step after the server start fails; `DisposeTheSharedServer` nulls its three statics before unwinding and nests its three teardown steps in `finally` blocks, so one failure does not strand the rest; `ReleaseThePlan` releases the row before unpreparing the plan, also in a `finally`; `Scan` opens the cursor before its `try` and closes it in the `finally`. `DisposeTheSharedServer` runs after every class and is a no-op for the two that never built a server. No leak found.
- **The ordering and disposal changes to `Program.cs` do not touch the other classes' numbers.** The implement run confirmed `EngineBenchmarks` and `CatalogLoadBenchmarks` inside their recorded spreads in a whole-program run; the only new cost they pay is the prototype type's static initialization, which now happens *before* a class rather than inside its first prepare, and which the class's own `NOTE:` measures at tens of microseconds against a 950 ms warm start.
- **`MinIterationTime` is clear.** Neither review run warned for any of the six cases, which is what the 30,000-row count was chosen for and what the class's own comment says is the check.
- **Documentation gates.** `check_size.py` 42 files, 0 over; `check_links.py` 543 files, 3,975 links, 0 errors; `check_notes.py` 243 entries on 18 pages, 0 errors. `docs/precompilation-research.md` is 6,723 words and in no gated set.
- **No migration note is owed**, re-checked rather than taken from the handoff: both new switches are internal statics on an internal type behind a default-off switch, the only visibility changes are two constants in a benchmark program that nothing ships, and no file format, catalog column, wire contract, error code, assembly name, D4 class name, operator signature or default port is touched. Nothing an application, a deployment script or a custom C# extension could notice.
- **Privacy.** The published tables carry a machine-class label and no processor model, machine name or path; BenchmarkDotNet's environment header stays in the git-ignored log. The review's own runs were checked the same way.

### No new test, and why

The ticket asked for one and the implementer flagged the gap honestly. **The review agrees with the decision not to add one**, for a reason the handoff stops short of: the new engine code path — the plain, un-memoized emitted column read — is unreachable unless *two* internal switches are both set against their defaults, is read only by the benchmark program, and the report recommends deleting the whole prototype that contains it. Its only consumer checks itself on every one of fifteen iterations in three arms, against a row count and a checksum computed in C# from the arithmetic rather than from the engine. A suite case would be a characterization test of a measurement switch on code slated for removal, and it would be maintenance charged to every later ticket. The project's testing rule asks for a characterization test where behaviour is being ported or changed; no shipped behaviour changed here.

The existing equivalence fixture was reviewed as code and left alone: its twelve-script subset, its nil case and its device-support case each carry a stated reason, and none of them restates the implementation or verifies a mock. Nothing was cut.

### Tripwires parked

No new tripwire was added — the diff already parked the three it owed, and the review confirmed each is at a site a future reader meets:

- The `NOTE:` on `ColumnBindingCache` now carries the measured hit rate and what the hoist was worth, and states which half is still open (a site fed a row type built per row, which would miss every time and pay an allocation). Correctly rewritten rather than deleted: a stale "the hit rate is not measured" instruction would be worse than none.
- The remark on `EmitStackColumnReference` names the whole per-read cost — a lock, about four allocations and a dictionary lookup per namespace depth, with the measured figure.
- The benchmark program's class-ordering finding (the same untimed setup costs about 11 s in a fresh process and about 155 s after the catalog class) is on `Program.EveryBenchmarkClass` and in the benchmark README, with the cause stated as unchased and the ordering as the fix.

### Observed, not acted on

- **The report reads the two compiled arms' `OptimizeTime` as "one figure with a range", on the grounds that the spread inside an arm was as wide as the gap between them.** Across the review's four observations per arm the two separate cleanly (4.36–4.92 ms without the hoist, 2.61–3.00 ms with it) and do not overlap — but in the direction the report already explains, since the without-hoist arm runs first in the process and pays the first-compile cost. The conclusion the page draws from it (which arm ran first is worth more than the hoist, so read the cost as 2.5 to 6 ms) is the right one, and two runs are not grounds to overturn a seven-run record. Left as measured.
- **No ticket was filed, and that is deliberate for each candidate.** The unmeasured "row type built per row" case is a stated condition on a follow-up the owner has not yet authorised — it is in the `NOTE:`, the report's recommendation and the blocked ticket, which is where it belongs rather than in a ticket that presumes the decision. The benchmark program's 14× setup slowdown is avoided by an ordering the diff adopted and is recorded at the site, and it concerns the benchmark program's wall clock rather than the engine. Neither clears the filing bar, and no accepted-tradeoff `NOTE:` at any site touched had its revisit condition trip.

### Not reviewed

- **The recommendation itself is a judgement, not a defect surface.** Its numbers were all re-derived and reproduced; whether the conclusion drawn from them is the right one is the owner's call in `tickets/blocked/ws14-precompilation-decision.md`, which states the three outcomes and the case against each.
- **The arm the ticket originally asked for — the memo with no delegate compilation at all — was not built**, and the report and the blocked ticket both say so plainly: the memo's saving was measured *inside* the compiled path, so "a memo in the interpreter would save about the same" is an inference from the removed work being identical, not a measurement. The follow-up owes its own before-and-after, which the recommendation states. Building that arm would have meant changing the shipped interpreter's per-row path for a measurement, which is a worse trade than the inference; the review accepts the implementer's choice and the fact that it is disclosed.

## What was run

`dotnet build Dataphor.slnx -c Release` — 0 errors. `dotnet build tests/Dataphor.Benchmarks/DAE.Benchmarks.csproj -c Release` after the review's edits — 0 errors, 0 warnings.

| What | Why | Result |
|---|---|---|
| `dotnet test tests/DAE.Server.Tests -c Release --filter "FullyQualifiedName~CompiledScalarExpressionTest"` | the fixture that covers the one engine file the diff changed; the implement stage's targeted set | 15 cases: 14 passed, 1 skipped (`Exceptions`, the recorded known failure). 35 s |
| the same project with `--filter "Name=ScanTable\|Name=Tables\|Name=Views\|Name=NodeOptimization\|Name=Conditionals\|Name=NilLibrary\|Name=IntegerLibrary\|Name=BooleanLibrary"`, prototype **off** | one ring wider: the coverage scripts that compile the most and the three that compile nothing, in the shipped arm | 16 passed. 41 s |
| the same filter with `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS=1` | the same scripts in the compiled arm, since the diff changed a file in that path | 16 passed. 39 s |
| `DAE.Benchmarks.exe --filter '*ExpressionCompilationBenchmarks*'` | the ticket's deliverable, twice: once to reproduce the published numbers and once after the review's refactor | both exited 0, all six cases, all fifteen iterations each; figures in the table above |
| `check_size.py`, `check_links.py`, `check_notes.py` | the documentation gates, after editing four tracked documents | 0 errors each |

About two minutes of test time and about two minutes of benchmark wall clock. This is the review tier the project rules ask for — the implement stage's targeted set plus the neighbouring coverage scripts for the one engine area the diff touches, in both arms. The whole-suite part commands were not run: the diff touches no build or test infrastructure, no `Directory.*.props`, no coverage runner or manifest, and no lexer, parser or compiler path that every script goes through, and CI runs everything in Debug and Release on the push.

**No pre-existing failure surfaced** and `tickets/.pre-existing-error.md` was not written. The review's logs are in `tickets/.logs/research-expression-compilation-spike.review-*.log` (git-ignored, pruned).

## What is open

One thing: `tickets/blocked/ws14-precompilation-decision.md`. Revert the prototype (recommended), keep it switched off, or productionize it. Nothing else in WS14 waits on anything.
