description: Review the change that makes the engine remember where a column sits in the rows it is reading, instead of looking the name up again for every row, together with the benchmark that measures what it was worth.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, tests/Dataphor.Benchmarks/ColumnReferenceBenchmarks.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/README.md, tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4, docs/perf-baseline.md, docs/precompilation-research.md, docs/modernization-plan.md, docs/contributing/build-and-test.md, AGENTS.md, tools/docs-size-check/README.md
difficulty: hard
----
WS14's second half landed. `ws14-precompilation-decision` reverted the scalar expression compilation prototype; this is the one part of it that paid for itself, taken on its own: `StackColumnReferenceNode` - the plan node behind every bare column name in a restriction or an `extend` - now remembers where that column was found, per row type, instead of resolving the name on every execution.

## What changed

**The engine** (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs`, `StackColumnReferenceNode`, about 85 lines of which most is comment):

- A private sealed immutable `ColumnOfARowType` (two readonly fields: the `Schema.IRowType` the index was resolved in, and the `int` index), a private `_rememberedColumn` field holding one instance or null, and a private `ResolveTheColumnAndRememberIt` that does the lookup, raises `UnknownIdentifier` when the name does not resolve, and otherwise installs a new pair in one reference assignment.
- `InternalExecute`'s live `#else` branch keeps its nil-row short-circuit first, then reads `row.DataType` and `_rememberedColumn` **once each** into locals, uses the remembered index when `ReferenceEquals` says the row type is the one it was resolved in, and otherwise calls the resolver. The `HasValue`/`ByReference` tail after it is byte for byte as it was. The dead `USECOLUMNLOCATIONBINDING` branch is untouched, and the new members are inside a `#if !USECOLUMNLOCATIONBINDING` of their own, as `_resolvingIdentifier` already is.
- `DetermineCharacteristics` loses the vestigial `var column =` prefix that sat in front of `IsLiteral = false;` - a half-written line that parsed as an assignment to an unused local. Listed here so it does not read as drive-by churn; it was called for by the ticket.
- `InternalClone` is deliberately **not** touched: a clone starts with an empty memo, the memo being per node instance. The remarks on the field say so, so that the next reader does not add it.

**The measurement**: `tests/Dataphor.Benchmarks/ColumnReferenceBenchmarks.cs` is new, registered in `Program.EveryBenchmarkClass` between `EngineBenchmarks` and `CatalogLoadBenchmarks` (ahead of the catalog class because it builds the same server and 30,000-row table whose setup that class's heap made ten times dearer - the NOTE in `Program.cs` records it), with its own iteration count of fifteen. `Program.Main` disposes its shared server after each class, the way it disposes the catalog templates. The table, fill script, expressions and self-check are recovered from the removed `ExpressionCompilationBenchmarks` at `49d1ea44`; the arms, switches, compiled-subtree count, hit-and-miss counters and prepare-cost report are not, there being one evaluation path again.

**The test**: four cases appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4`. No expected value already in that script was edited, and the coverage manifest entry stays `pass`.

**The documents**: a new section in `docs/perf-baseline.md` with both halves of the before-and-after; the landing recorded in `docs/precompilation-research.md`'s recommendation and in the plan's WS14 row; the third class described in `tests/Dataphor.Benchmarks/README.md`, `AGENTS.md` and `docs/contributing/build-and-test.md`; and the two re-measured rows in `tools/docs-size-check/README.md`.

## What the numbers came out as

Release, `dev-slow` machine class, 2026-12-18, `--filter '*ColumnReferenceBenchmarks*'`, fifteen measured iterations a case, **two runs of each state**. One iteration scans 30,000 rows of which 29,645 pass the predicate, which is **388,935 column reads**.

| | the scan with the restriction and the extend | the bare scan (control) |
|---|---|---|
| Before, run 1 | 364.3 ms (Error 94.80, StdDev 88.68) | 114.8 ms (40.25, 37.65) |
| Before, run 2 | 365.3 ms (56.21, 52.58) | 120.2 ms (26.71, 24.98) |
| After, run 1 | 238.5 ms (62.03, 58.02) | 116.4 ms (47.43, 44.36) |
| After, run 2 | 253.0 ms (77.17, 72.19) | 120.1 ms (32.02, 29.95) |

The control did not move. Subtracting it, the expressions' share went from 249.5 and 245.1 ms to 122.1 and 132.9 ms: **112 to 127 ms removed, about half this plan's expression time, which over 388,935 reads is 0.29 to 0.33 µs a read**. That lands inside the 0.28 to 0.36 µs `research-expression-compilation-spike` measured from inside the compiled prototype, with none of the same code in the two measurements. The whole scan is about 1.5 times faster.

## Use cases to test, and how to see it working

- **The characterization test is the first thing to check, and it was checked by mutation rather than by assertion alone.** With `ResolveTheColumnAndRememberIt` temporarily returning `rowType.Columns.Count - 1 - columnIndex` - a positional scramble - the script fails on the first new case with `A column read respects column order on the first call: Carlos-CAR`, and the mutation was then removed and the build re-verified. Worth knowing: **the script's pre-existing cases did not catch that mutation at all** - `ID from ARow` compiles to an `ExtractColumnNode`, not to this node - so the four new cases are the only thing in the script that reaches it. Repeat the mutation if you want to see it; the diff of this ticket does not contain it.
- **By hand, with no test project**: `artifacts/bin/Dataphor.Cli/release/dataphor.exe d4 run tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4 --in-process --instance Probe --instance-directory <a throwaway folder> --library-directory <an empty folder>` runs the whole script in about ten seconds and exits 0. It prints deprecation and row-extractor warnings; the script already produced four of the latter before these cases, so they are not new.
- **The benchmark**: `dotnet build Dataphor.slnx -c Release` then `artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*ColumnReferenceBenchmarks*'`, about 16 seconds. The "before" half cannot be reproduced without an engine from before this change; `docs/perf-baseline.md` says so and records both halves for that reason.
- **The error paths are the same as often as they were**: only a non-negative index is ever remembered, so an ambiguous column name (`SchemaException`, `AmbiguousObjectReference`, raised by `Columns.IndexOf`) and an unknown one (`CompilerException`, `UnknownIdentifier`) take the identical path on every execution. Nothing in the corpus asserts that; it is inspection.
- **Qualified reads** (`parent.`, `left.`, `right.`, `source.`) resolve through `_resolvingIdentifier`, which the memo keys nothing on - the key is the row type. `Name=Explode` and `Name=TransitionConstraintWithNamedRowVariables` pass.
- **Nil propagation** is ahead of the memo and unchanged; `Name=NilLibrary` passes.

## Tests added

| Test | What it verifies |
|---|---|
| Four cases in `RowParameterColumnOrder.d4` (one operator, four calls) | That a column read inside a plan that runs more than once comes back with the column its **name** says, not the one a position would say: two calls with the row's columns written in opposite orders, one call with the row read out of a table rather than written as a row selector, and a fourth call after that one. Proved non-vacuous by the mutation above. |

No other test. The change adds no public behaviour, and the rest of what it touches - every column read in the engine - is what the coverage corpus already runs on every build.

## No migration note is owed

Checked against the rule rather than assumed: the new type and field are **private** and nested, the new method is private, no public member was added, removed or changed signature, `InternalExecute` keeps its own, no node type is added, `DeviceSupported` is untouched, `WritePlanAttributes` gains no attribute, no D4 semantics or operator signature moves, no class name reaches `DAERegister`/`GetClasses()`, and no file format, error code, contract shape, port or on-disk layout is involved. An application, a deployment script or a custom C# extension can see nothing of it except that a scan is faster. `python tools/docs-migration-notes/check_notes.py` passes unchanged (383 entries on 42 pages, 0 errors).

## The tripwire, and where it is

One, at the site - `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs`, on the `_rememberedColumn` field, immediately under its remarks:

```
// NOTE: one entry, matched by reference, so a site handed a row whose type is a fresh instance every time - the
// native CLI's per-call row marshalling and the browse tables' per-seek key rows build rows that way - misses every
// time and pays one small allocation and a reference comparison on top of the lookup this removes. That is against a
// lookup which already takes a lock and allocates about four objects, so no fallback and no self-disabling second
// mechanism is warranted and none is here; the cost of that case is unmeasured. If the replacement path ever shows up
// in a profile, the remedies are a memo keyed on the column object, or a fall back to the plain lookup after repeated
// replacement.
```

## Known gaps, stated plainly

- **Nothing exercises the replacement path.** D4 cannot say which *instance* of a row type a node is handed, so no coverage script can force a remembered answer to be replaced mid-plan; the new cases run the same nodes over rows from two sources and in two column orders, which is the most the language reaches. The replacement path is therefore covered by the first execution of every node in the corpus and by nothing else, and its cost in the worst case is the unmeasured figure the tripwire records. The ticket's design declined to measure or guard it and said why; this is that decision, visible.
- **The benign-race claim is inspection only.** No test can show a benign race, and mocking a module this repository owns to make one would be a test at the wrong layer. What it rests on: the pair is immutable with readonly fields and installed in one reference assignment, the field is read once into a local, and two racers compute the same answer for the same row type. The reverted prototype's own memo was written the same way for the same reason.
- **Two runs of each benchmark state, not three.** `docs/perf-baseline.md`'s other tables quote three. The scan's own standard deviation is 50 to 90 ms, so the 112-to-127 ms figure is "about half, well outside the spread" rather than three significant digits; what makes it more than a hunch is that it is four to five times the whole movement of the control beside it and that the per-read figure agrees with a measurement taken a different way. A reviewer who wants a third run of the *after* state can take one; a third *before* run is no longer obtainable.
- **`ColumnReferenceBenchmarks` was measured on its own, never inside a whole-program run.** Its 16 s is four standalone runs. The "about six minutes for everything" now quoted in `AGENTS.md`, the program's README, `docs/perf-baseline.md`, `docs/precompilation-research.md` and `docs/contributing/build-and-test.md` is **derived** - 322 to 328 s measured for the two older classes plus about 16 s - not measured as one run. Say so if you would rather it were measured; it is five and three-quarter to six minutes of near-silence to find out.
- **The benchmark class has no test**, being a console program rather than a test project. What guards it is its own per-iteration self-check (row count and checksum against C# that transcribes the same arithmetic), which is what the removed class relied on too.
- **Three documents outside this ticket's list were edited** because the change made a figure in each of them wrong: the plan's WS14 row (the two follow-up tickets have landed), `docs/contributing/build-and-test.md` (the benchmark bullet quoted 100 seconds beside an unfiltered command) and `docs/precompilation-research.md`'s head table (which said removing the expression class brought the whole-program cost back to five and a half minutes). Each is a one-clause edit; cut them if you judge them out of scope.

## What was run

Build: `dotnet build Dataphor.slnx` and `dotnet build Dataphor.slnx -c Release`, 0 errors both.

Targeted tests, the filter the ticket named:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=RowParameterColumnOrder|Name=RowLibrary|Name=RowAllocation|Name=ScanTable|Name=Tables|Name=Views|Name=Explode|Name=TableCallsWithStackReferences|Name=TransitionConstraintWithNamedRowVariables|Name=NilLibrary|Name=NodeOptimization"
```

11 passed, 0 failed, exit 0, 26 s. `StatementChangeCheck: 0 statement(s) changed, 0 skipped as not round-trippable, 1827 compared`, so the check was alive.

And, because a `.d4` file changed, the two L0 fixtures that read every `.d4` in the tree:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~MetadataTagNameTest"
```

704 passed, 19 skipped (the `legacy/` allow-list), exit 0, 3 s.

Documentation gates, all 0 errors: `check_size.py` (74 files, 0 over), `check_links.py --index-coverage` (4,425 links), `check_notes.py` (383 entries), `check_d4.py --classes tests/goldens/registered-classes.txt` (1,095 class names), `check_quotes.py` (6 quoted statements), `check_paths.py` (4,153 files).

No pre-existing failure was met, and `tickets/.pre-existing-error.md` was not written.

## Suggested ring for the review run

The engine change is on the path of every column read, so one ring wider than the implement set means the fixtures and scripts around row and column handling rather than the whole suite. A single run of the implement filter plus the engine-side neighbours - for example adding `Name=DML|Name=Operators|Name=Conditionals|Name=Exceptions|Name=_3VLProofs|Name=TableOperators|Name=RowOperators` and the `Row*`/`Scan*` fixtures - should stay inside a few minutes. The change does not touch the lexer, parser, compiler, build or test infrastructure, so the seven part commands are not called for.

## Things worth a second pair of eyes

- Whether reading `row.DataType` into a local before the comparison is right, given it is an interface property that casts (`RowValue.cs`) - it was read once before this change and is read once after it.
- Whether `ResolveTheColumnAndRememberIt` should be `[MethodImpl(MethodImplOptions.NoInlining)]` so that the hot path's inlining cannot be spoiled by the allocation and the throw in it. It was left plain: the fast path is in `InternalExecute` already and the figures above are what the plain form measured.
- Whether the new D4 cases belong in `RowParameterColumnOrder.d4` at all, or in a script of their own. They were put there because the invariant they pin is the one that script is about, and because a new script needs a manifest entry for a case the corpus already covers.
- The wording of the `NOTE:` tripwire, which is the only record anywhere of the replacement path's cost.
