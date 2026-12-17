description: The research into making the database engine faster by generating code is finished; one decision is needed about the experiment it left in the source tree, which should be removed, kept switched off, or finished and shipped.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: docs/precompilation-research.md, src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs, src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs
decision: revert the experiment, store the column index where we can
----
**Blocked on a decision the specification cannot settle: which of three things happens to the expression-compilation prototype.** Pick one of the three below and this unblocks; nothing else is waiting on it, and no code changes until you do.

## What this is about, with no prior context

Workstream 14 of the modernization plan asked one question: would the engine be meaningfully faster if parts of it were compiled into .NET code instead of interpreted? It is research, so its output is numbers and a recommendation rather than a feature. The numbers are now all in [docs/precompilation-research.md](../../docs/precompilation-research.md), and they say that none of the three ideas is worth building as it stands.

Along the way the research built a working experiment inside the engine: it takes a small arithmetic or comparison expression out of a query plan and turns it into compiled .NET code. It is switched off — nothing in the product turns it on, and a normal build behaves exactly as it did before — but it is in the source tree, and that is the thing to decide about. The headline measurement, for scale: with it on, one long scan of a table ran about **1.8 times faster**. The report explains why most of that speed-up comes from something much smaller than code generation.

## The recommendation, ready to accept

**Revert the experiment, and file one small ticket for the part of it that actually pays.**

Two sentences on why. Most of the measured speed-up was not the compiled code at all: it was that the engine looks a column up *by name* every time it reads one — taking a lock and making a handful of memory allocations, for every column of every row — and the experiment happened to remember the answer instead. That remembering is a few lines of code in one place, needs no code generation, costs nothing when a query is prepared and carries none of the experiment's other costs; the part that genuinely needs generated code is worth a few tens of nanoseconds per plan node, which on the machine this was measured on is inside the measurement's own noise.

So, concretely:

- **Revert the experiment** — one commit: two engine files, one gated call in the compiler, two project-file lines, the test fixture that checks it answers correctly and the benchmark class that measured it. The report keeps the numbers, which is the part worth keeping, and the implementation stays in this branch's history for anyone who wants it back.
- **File one small ticket** for remembering the column index in the engine's own column-reference node. The report's recommendation section lists what that ticket has to cover — the thread-safety reasoning, the case where remembering would always miss and cost an allocation, its own before-and-after measurement, and the characterization test it owes. It is deliberately **not** filed yet, because it only makes sense once this decision is made.

## The alternatives, and why they were rejected

**Keep it, switched off, as a measurement artifact.** Defensible, and the cheapest thing to do today: nothing changes and the report stays reproducible. Rejected as the default because the cost is not nothing — it is a second way of evaluating sixteen kinds of expression, which every future change to any of them has to keep correct, and the review of the experiment already found one real defect where that second path meets the code that hands work to a back-end database. That cost is paid by whoever next touches those files, not by this decision.

**Finish it and ship it.** Rejected: the measurement does not support it. The share of the speed-up that needs generated code is the same size as the run-to-run variation of the measurement that found it, and it is bought with extra work every time a query is prepared — enough that a query would have to read something like a thousand rows before the compilation pays for itself. Applications that prepare many small queries would be slower, not faster. If you want this anyway, the report lists what finishing it would have to cover: a supported setting instead of an environment variable, a deliberately widened set of expressions, the error-reporting question settled, and the equivalence test widened from twelve scripts to the whole test corpus.

## What happens if nothing is decided

The experiment sits in the tree, switched off. Nothing breaks and no user notices. The standing cost is that the next person to change any of those sixteen expression types has a second code path to keep correct, and will not know that it is an undecided experiment unless they read the class remarks; the follow-up that would capture most of the available speed-up stays unfiled. Research-wise there is no loss: the report is complete and answers all four of the workstream's questions either way.

## How reversible is the call

**Reverting is cheap today and gets dearer the longer the experiment sits there.** It is one commit now, because nothing depends on it and it has no public surface — everything in it is internal to the engine assembly, deliberately, so that no customer's C# extension can have built against it. That stays true only while nobody widens it, moves it or builds on it. Deciding to keep it and reverting later costs whatever has accumulated by then; deciding to revert it now and wanting it back costs recovering two files from this branch's history.

## Where the numbers are

[docs/precompilation-research.md](../../docs/precompilation-research.md) — all of it, in one page: the catalog-load half, the expression half, what the experiment costs to have, and this recommendation written out at the end. No numbers are repeated here beyond the 1.8 times above, deliberately; the report is the record.
