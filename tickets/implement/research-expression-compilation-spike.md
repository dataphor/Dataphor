description: Measure how much faster queries run with the compiled-expression prototype switched on, write up what it buys and what it costs, and put a recommendation in front of the owner.
prereq: research-scalar-expression-compiler
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
difficulty: medium
files: tests/Dataphor.Benchmarks/EngineBenchmarks.cs, tests/Dataphor.Benchmarks/README.md, docs/precompilation-research.md, docs/perf-baseline.md, docs/modernization-plan.md
----
## What this is

The last of the three WS14 research tickets. It measures the prototype that `research-scalar-expression-compiler` built, finishes `docs/precompilation-research.md` with a recommendation covering all three of WS14's ideas, and files the one decision ticket the owner has to answer. After it, WS14 is done and nothing in it is waiting on anything.

The decision is the deliverable. WS14 exists to answer a question, not to ship an optimization, and D13 says so: the research is time-boxed, it comes last, and it produces a recommendation rather than production code. Whatever the numbers say, this ticket ends with the owner holding a clear proposal.

## What to measure

Add benchmarks to `tests/Dataphor.Benchmarks` that measure the two arms — the prototype's switch off, and on — on the same work in the same process. Scalar expression evaluation is a **per-row** cost, so the work has to be shaped to show it: a table on the in-memory device large enough that the per-row cost dominates everything else, scanned once with

- a restriction whose predicate is several of the prototype's sixteen node types (`X > 10 and Y <> Z` and larger), and
- an `extend` whose column expression is arithmetic over two columns,

read to the last row through a cursor, with the row count checked so an iteration that quietly did less work fails instead of publishing a faster number — the pattern `DdlDmlMix` already follows.

Flip the switch in the iteration setup, **before** the statements are prepared: the prototype reads it at prepare time, and a cached plan keeps whichever arm compiled it. The compiled-subtree count the prototype exposes is what proves the on arm actually compiled something; a run where it is zero measures nothing and must fail rather than publish.

Three numbers the report needs beyond the pair of means:

- **How much of the gain is the dispatch saving and how much is the column-index hoist.** `research-scalar-expression-compiler` hoisted `StackColumnReferenceNode`'s per-execution column-name lookup out of the per-row path, and that hoist would be worth taking on its own, without any delegate compilation at all. Separate them — a third arm with the hoist alone is the clean way — because if the hoist is most of it, the recommendation is a small ticket rather than a redesign.
- **What it costs at prepare time.** Delegate compilation lands in `PlanStatistics.OptimizeTime`; report that statistic for the measured statements in both arms. A plan prepared once and executed over a thousand rows is the good case; one prepared per call and executed over three rows is the bad one, and a server with a 100-plan cache and an application that prepares constantly may sit nearer the bad case than the good.
- **What the interpreter's own floor is.** Put the result beside the `Timing` script's number in `docs/perf-baseline.md` — about 1.8 microseconds per loop iteration in Debug — so a reader can see what share of the interpreter's per-node cost the prototype actually removed.

Release, under a machine-class label, and in the same table as nothing else: these are prototype numbers and they go in `docs/precompilation-research.md`, not in `docs/perf-baseline.md`, which is a tripwire on the shipped engine. Keep a no-argument run of the whole program inside the budget `research-catalog-load-profile` set; if these benchmarks push it past about five minutes, give them their own job with fewer iterations and say why.

## What the report must say

Finish `docs/precompilation-research.md`. The document then has, in one place, the answer to each of WS14's four questions:

- **Startup and load cost** — already written by `research-catalog-load-profile`.
- **The catalog as an assembly** — already answered by `research-catalog-load-profile`. Carry its answer into the recommendation; do not re-measure it.
- **Expression compilation** — the numbers above, and then, plainly, what it costs to have: a second evaluation path that every future change to those sixteen node types has to keep correct; a coarser error locator for anything raised inside a compiled subtree, which is why division is excluded; a prepare-time cost on every plan-cache miss; and a measurement that is only as trustworthy as the equivalence fixture, so say which coverage scripts ran in the compiled arm and which did not.
- **Ahead-of-time plans** — one honest paragraph. The plan's own position is that precompiling whole operators is attractive only if expression compilation shows a large gain; say whether it did, and if it did not, say that this is where the idea stops.

Then a recommendation, naming one of three outcomes for the prototype and the reason:

- **Productionize it.** The prototype stays and a follow-up ticket makes it real: a supported setting instead of an environment variable, the node set widened deliberately, the locator question settled, and the equivalence fixture widened to the whole corpus. State what that ticket would have to cover; do not file it — the owner decides first.
- **Keep it switched off** as a measurement artifact, with the report as the record.
- **Revert it.** One commit; the report keeps the numbers, which is the part worth keeping.

Say which one you recommend, and why, in words a reader with none of this context can follow.

## The decision ticket

File one ticket into `tickets/blocked/` — the owner's inbox — carrying the recommendation as a proposal, not a question. One decision for all of WS14, because the owner should not be asked three times about one time-boxed piece of research. It leads with the category and the exact thing that unblocks it (the owner choosing one of the three outcomes), and it carries:

- the recommended default, written out, ready to accept or edit;
- the alternatives considered and why they were rejected;
- what happens if nothing is decided — which is that the prototype sits switched off and the next person to touch those node types has a second path to keep correct;
- how reversible the call is, with the honest answer that a revert is one commit today and gets dearer the longer the prototype sits in the tree;
- a link to `docs/precompilation-research.md` for the numbers, and no numbers restated in the ticket beyond the headline one.

No `architecture:` guesswork: the anchor is this same WS14 section.

## Edge cases & interactions

- **A zero compiled-subtree count publishes a lie.** The off and on arms would then be the same measurement reported as two. Fail the run on it. *Verified by:* the benchmark body's own check.
- **The plan cache crosses the two arms.** A plan prepared in the off arm and reused in the on arm measures the off arm twice. Every iteration gets a server of its own, as every existing benchmark does, so no plan survives into the next arm. *Verified by:* `BenchmarkServerInstance` per iteration, and by the compiled count being zero in one arm and positive in the other.
- **The in-memory device's row cap.** `System.Temp` holds at most 1,000 rows per table by default, and a per-row measurement wants more. `EngineBenchmarks` already lifts it with an `alter device` statement outside the measured region; reuse that, do not raise the engine's default. *Verified by:* the row-count check — the fill fails with error 114113 if the cap is still on.
- **Row count against iteration time.** BenchmarkDotNet warns below about 100 ms an iteration, and `MixRowCount` is 3,000 for exactly that reason, measured. Pick the row count the same way and record the reasoning beside the constant. *Verified by:* the absence of a `MinIterationTime` warning in the run's output.
- **A gain inside the noise is not a gain.** `docs/perf-baseline.md` records run-to-run spread of 12 to 16 per cent on this machine class for the benchmark program's existing means, and wider between iterations. A difference smaller than that is "no measurable gain", and the report says so rather than quoting a ratio. *Verified by:* reporting both arms' standard deviation and confidence interval beside the means, which BenchmarkDotNet's export already carries.
- **Measuring a Debug build.** The program says so on standard error; the numbers would be meaningless here for the usual reason. *Verified by:* building and running in Release, as the README requires.
- **Privacy.** No machine name, no processor model, no customer detail — a label, as every other table in this repository's measurement documents uses. *Verified by inspection.*
- **The plan document.** WS14's work-item table lists two items; the work was cut as three, and the third keeps this item's slug. Nothing in `docs/modernization-plan.md` needs rewriting for that, but if the recommendation closes an idea out — says the catalog assembly is dead, say — a sentence in the WS14 section pointing at the report is worth more than leaving the question reading as open. *Verified by:* re-reading the section after the report is written.

## Tests

**No new NUnit test.** The behaviour this ticket depends on is characterized by the equivalence fixture `research-scalar-expression-compiler` added; this ticket adds a benchmark and a document and changes no engine behaviour. The benchmark's own checks — the row count, and the compiled-subtree count — are what keep its numbers honest.

Run, for the handoff: `dotnet build Dataphor.slnx -c Release`, the benchmark program (all benchmarks, and the new filter on its own), and the equivalence fixture from the previous ticket by name, to confirm the prototype still answers correctly at the commit the numbers were taken on. Name the filters and the measured wall clock in the handoff.

## TODO

- Read `docs/precompilation-research.md` as `research-catalog-load-profile` left it, and the previous ticket's handoff, before measuring anything: the compiled-subtree count, the excluded node types and the column-index hoist all change what the numbers mean.
- Add the three arms — switch off, hoist only, switch on — on a scan with a restriction and an `extend`, with the row count and the compiled count checked.
- Report `OptimizeTime` for the measured statements in each arm.
- Finish `docs/precompilation-research.md`: the expression-compilation numbers, the costs, the ahead-of-time paragraph, and the recommendation naming one of the three outcomes.
- Update `tests/Dataphor.Benchmarks/README.md` (the benchmark table and the run's cost) and, if the recommendation closes an idea out, the WS14 section of `docs/modernization-plan.md` with a sentence pointing at the report.
- File the one decision ticket into `tickets/blocked/`, in the form above.
- Run `python tools/docs-size-check/check_size.py` if anything under `docs/architecture/` or `docs/migration-notes/` was touched. No migration-notes entry is expected: the prototype stays switched off and nothing an application, a deployment script or an extension can notice changes. Check that before handing off rather than assuming it.
