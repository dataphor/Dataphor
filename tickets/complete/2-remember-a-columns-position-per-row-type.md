description: The engine now remembers where a column sits in the rows it is reading instead of looking the name up again for every row, which makes a scan with expressions in it about one and a half times faster.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ExtractionNodes.cs, tests/Dataphor.Benchmarks/ColumnReferenceBenchmarks.cs, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/README.md, tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4, docs/perf-baseline.md, docs/precompilation-research.md, docs/modernization-plan.md, docs/contributing/build-and-test.md, AGENTS.md, tools/docs-size-check/README.md
----
# A column's position is remembered per row type — landed

WS14's second half. `ws14-precompilation-decision` reverted the scalar expression compilation prototype; this is the one part of it that paid for itself, taken on its own. `StackColumnReferenceNode` — the plan node behind every bare column name in a restriction or an `extend` — used to call `Schema.Columns.IndexOf(string)` on every execution, which takes a lock on the column list and allocates about four objects. It now remembers where the column was found, keyed on the row type by reference, and resolves the name again only when it is handed a row of a different row type instance.

## What landed

**The engine.** A private immutable `ColumnOfARowType` pair (the row type and the index), a `volatile` field holding one instance or null, and a private resolver that does the lookup, raises `UnknownIdentifier` when the name does not resolve, and otherwise installs a new pair in one reference assignment. `InternalExecute`'s live branch keeps its nil-row short-circuit first, reads `row.DataType` and the field once each into locals, uses the remembered index when `ReferenceEquals` says the row type is the one it was resolved in, and otherwise calls the resolver. The dead `USECOLUMNLOCATIONBINDING` branch is untouched. `InternalClone` deliberately does not copy the memo — a clone starts with none, the memo being per node instance — and the remarks on the field say so. `DetermineCharacteristics` lost a vestigial `var column =` prefix that parsed as an assignment to an unused local.

**The measurement.** `tests/Dataphor.Benchmarks/ColumnReferenceBenchmarks.cs`: one scan of a 30,000-row table through a restriction whose predicate is 25 plan nodes and an `extend` whose column expression is 7, with a bare scan of the same table as the control, fifteen measured iterations a case. Registered in `Program.EveryBenchmarkClass` ahead of `CatalogLoadBenchmarks`, whose heap makes a later class's setup ten times dearer, and its shared server disposed after the class rather than at the end of the run.

**The test.** Three cases appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4` (four as the implement stage left them; see the findings). No expected value already in that script was edited, and the coverage manifest entry stays `pass`.

**The documents.** A new section in `docs/perf-baseline.md` carrying both halves of the before-and-after; the landing recorded in `docs/precompilation-research.md`'s recommendation and in the plan's WS14 row; the third benchmark class described in `tests/Dataphor.Benchmarks/README.md`, `AGENTS.md` and `docs/contributing/build-and-test.md`; and the re-measured word counts in `tools/docs-size-check/README.md`.

## What it was worth

Release, `dev-slow` machine class, 2026-12-18, two runs of each state, fifteen measured iterations a case. One iteration is 388,935 column reads.

| | the scan with the restriction and the extend | the bare scan (control) |
|---|---|---|
| Before | 364.3 ms, 365.3 ms | 114.8 ms, 120.2 ms |
| After | 238.5 ms, 253.0 ms | 116.4 ms, 120.1 ms |

The control did not move. Subtracting it, the expressions' share went from 249.5 and 245.1 ms to 122.1 and 132.9 ms: **112 to 127 ms removed, about half this plan's expression time**, which over 388,935 reads is 0.29 to 0.33 µs a read — inside the 0.28 to 0.36 µs `research-expression-compilation-spike` measured from inside the compiled prototype, with none of the same code in the two measurements. The whole scan is about 1.5 times faster. `docs/perf-baseline.md` carries the full tables, the cautions and the regeneration procedure, and records that the "before" half cannot be re-taken without an engine from before this change.

## Review findings

**Read the implement diff first** (`ticket(implement): remember-a-columns-position-per-row-type`), then the handoff. Two findings, both minor and both fixed in this pass; one tripwire recorded; no tickets filed.

### Fixed — the memo's publication was not a release store

`_rememberedColumn` was a plain reference field, and the remarks argued no reader could see a half-written answer "because `ColumnOfARowType` is immutable and installed whole". Immutability is not enough on its own: C#'s `readonly` is not Java's `final`, so on a weak memory model a plain reference store can be observed ahead of the constructor's writes to the object it points at. A reader would then match on the row type and read an `Index` of zero — the wrong column, silently, with nothing to see afterwards.

Made the field `volatile`, which makes the store a release, and rewrote that paragraph to say why rather than claiming immutability settles it. This is not a novel pattern here: `LoadedLibrary._nameResolutionPath` (`src/engine/DAE/Schema/Library.cs:607`) is the one other lazily-published memo of this shape in the engine and is already `volatile`, read once into a local on its fast path in exactly the same way. The published figures stand — on x64 a volatile reference read is an ordinary load — and the comment says so where a later reader will ask.

### Fixed — the new D4 cases claimed to reach something they do not, and one was pure repetition

The four cases were explained as running the same node instances "over rows whose columns are written in different orders and over rows from two different sources". Measured rather than argued: the resolver was temporarily made to print a line per resolution, and the four calls produced **two resolutions, both on the first call**. Every call presents the node the same row type instance. A row selector does keep the order it was written in, but a row handed to a parameter of a declared row type is reordered to that type before the body runs — checked on its own, with a two-statement script whose output shows a selector printing `Name, ID` and the same selector assigned to a declared `row { ID, Name }` printing `ID, Name` — and the row context the node reads from is built from the body's own compile-time row type either way.

So the fourth case went: its stated purpose, "a call after one whose row came from a table", rests on the table-sourced call having disturbed the memo, and it does not. Three remain, with the comment rewritten to state the measurement: the first call (the lookup, which must answer by name and not by position), a repeat (the first call that reads a remembered answer rather than resolving one — the only thing in the script that covers the hit path), and a row the engine built out of a table. The trimmed script was re-checked for non-vacuity by repeating the implement stage's positional-scramble mutation against it: it still fails on the first case, and the mutation was removed and both configurations rebuilt afterwards.

### Tripwire — the same per-execution lookup is still in `ExtractColumnNode`

`src/engine/DAE/Runtime.Instructions/ExtractionNodes.cs` resolves `row.DataType.Columns.IndexOf(Identifier)` on every execution at two sites. One already carries a `NOTE:` saying it is unreachable from the compiler; the reachable one is what `ID from ARow` compiles to — which is, incidentally, why the pre-existing cases of `RowParameterColumnOrder.d4` never reached the node this ticket changed. The same memo would fit there unchanged.

Not filed as a ticket, and deliberately: it is not a defect, WS14's measurement and the recommendation the owner accepted were about the bare column name only, and nothing measures a row extractor as hot — D4 warns about row extractors in the first place. A `NOTE:` at the reachable site names the memo, says why it was not applied there and gives the revisit condition.

### Checked, nothing found

- **The reference-identity key.** `Identifier` — and so `_resolvingIdentifier` — is set only in the constructors and in `InternalClone`, which runs on a fresh node with an empty memo. Nothing re-points an executing node at a different column name, which is the one thing that would make a remembered index stale without the row type changing. Every `new Schema.RowType()` whose `Columns` are added to in the engine (`Compiler.cs`, `NativeTable.cs`, `NativeMap.cs`, `RestrictTables.cs`, `TableValue.cs`, `ProjectNode.cs`, `ExtendNode.cs`, `AggregateNode.cs`, `OrderNodes.cs`, `RenameTable.cs`) is populated before it is published, so no row type instance has its column list changed under live rows of it.
- **The error paths.** Only a non-negative index is ever remembered, so the ambiguous-name `SchemaException` and the unknown-name `CompilerException` are raised on every execution exactly as often as before. By inspection of the resolver; D4 cannot make the same compiled node's name become ambiguous mid-plan, so there is nothing to assert in a script.
- **Retention.** A cached plan node now holds one row type reference. It is replaced on the next miss, and in the common case it is the same instance the plan already holds through its own nodes, so the incremental retention is at most one object per node. Not a leak and not worth a tripwire.
- **`row.DataType` read into a local** — the handoff asked. `DataValue.DataType` is a field read and `Row.DataType` a cast of it, so the local is a field read plus a cast, evaluated once per execution before the change and once after. Right as written.
- **`[MethodImpl(MethodImplOptions.NoInlining)]` on the resolver** — the handoff asked. Declined: the measured win was taken without it, and adding it on reasoning alone is tuning with no evidence behind it. Recorded here rather than as a `NOTE:` in the source, because it is a suggestion and not a finding a later reviewer would re-discover at the site.
- **Whether the new cases belong in `RowParameterColumnOrder.d4`** — the handoff asked. They do. The script's subject is exactly "a read answers by the column's name, not by its position", and its pre-existing cases go through `ExtractColumnNode` rather than this node, so the two sets do not overlap.
- **The tripwire's wording.** Kept as written. It says what the miss case costs, why no fallback was built, that the cost is unmeasured, and what the remedies are. Its two examples are loose about frequency — `RestrictTables.CreateKeys` builds a fresh row type per open rather than per seek — but the class of site it names is real and nothing in the tripwire turns on how often it happens.
- **The benchmark's arithmetic**, re-derived by hand rather than trusted. At these magnitudes the predicate reduces to `X > 10 and Y <> Z`, which keeps 29,645 of 30,000 rows, so 30,000 × 10 + 29,645 × 3 = **388,935** column reads an iteration, as published; and `BooleanAndNode` derives from `BinaryInstructionNode`, which evaluates both operands, so the "D4's `and` does not short-circuit" premise behind that count holds. The bare scan's checksum constant is the sum of 1 to 30,000. `DisposeTheSharedServer` is a no-op when called after a class that never built the server, which is what the unconditional call in `Program.Main`'s per-class `finally` relies on.
- **Migration note**, re-checked rather than taken on trust. Nothing public changed: a private nested type, a private field and a private method on a public class, no signature moved, no node type added, no D4 semantics, class name, file format, error code, contract shape, port or on-disk layout involved. `volatile` on a private field does not change that. An application, a deployment script or a custom extension sees only a faster scan.
- **The documents.** The three word counts quoted in `tools/docs-size-check/README.md` re-measure exactly with the checker's own `prose_words` (70,689, 4,860, 7,044). The three edits outside the ticket's file list that the handoff offered to cut are kept: each one corrects a figure this change made wrong.
- **Source hygiene.** Line endings, tabs and byte-order-mark state preserved in every file edited. `ImperativeNodes.cs` is 2,427 lines, large but pre-existing; this change added 86 of them and no size rule in this repository covers source files.

### Empty categories, and why

- **No major findings, so no tickets filed.** Both findings were single-site and were fixed here. The one class-level observation — the sibling lookup in `ExtractColumnNode` — is below the filing bar: no current-release anchor asks for it, it names no invariant, and it is a performance improvement rather than a defect, so it is a tripwire at its site.
- **No accepted-tradeoff `NOTE:`s added.** Nothing came up that a human had already weighed and declined, and the one thing this review declined is a tuning suggestion, recorded above.
- **No new tests.** The two findings were a memory-model hazard, which no test can demonstrate, and a test's own explanatory comment. The project's characterization rule is met by the three cases that remain, whose non-vacuity was re-proved by mutation.

### Known gaps carried forward

- **Nothing exercises the replacement path**, and this review established why rather than leaving it as a claim: the instrumented run shows every call in the new cases presenting the same row type instance. The replacement path is covered by the first execution of every one of these nodes in the coverage corpus and by nothing else, and its cost in the worst case is the unmeasured figure the `NOTE:` at the site records.
- **Two runs of each benchmark state, not the three the other tables quote.** The scan's own standard deviation is 50 to 90 ms, so the 112-to-127 ms figure reads as "about half, well outside the spread" rather than as three digits. A third *before* run is no longer obtainable.
- **`ColumnReferenceBenchmarks` has never been measured inside a whole-program run.** The "about six minutes for everything" now quoted in four documents is derived — 322 to 328 s for the two older classes plus about 16 s — not measured as one run.

## What was run

Build: `dotnet build Dataphor.slnx` and `dotnet build Dataphor.slnx -c Release`, 0 errors both, after the last edit.

Tests, one ring wider than the implement filter and run once — the implement set plus the rest of the row, column, table and expression scripts, and the two L0 fixtures that read every `.d4` in the tree because a `.d4` changed:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=AggregateOperators|Name=Aggregates|Name=Conditionals|Name=CreateTableFrom|Name=DML|Name=Exceptions|Name=Explode|Name=JoinKeyInference|Name=MaximumRowCount|Name=MinMaxOperators|Name=NilLibrary|Name=Operators|Name=Orders|Name=RowAllocation|Name=RowInsert|Name=RowLibrary|Name=RowParameterColumnOrder|Name=ScanTable|Name=SemiTables|Name=SessionTables|Name=TableAndRowValuedAttributes|Name=TableCallsWithStackReferences|Name=TableIndexer|Name=TableLibrary|Name=Tables|Name=TestAdornedConstraints|Name=TestProject|Name=TransitionConstraintWithNamedRowVariables|Name=_3VLProofs|Name=Views|Name=NodeOptimization|FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~MetadataTagNameTest"
```

733 passed, 0 failed, 21 skipped (the `legacy/` allow-list), 1 m 18 s. After the later comment-only edit, the five fixtures covering the sites it touched were re-run (5 passed, 12 s) and both configurations rebuilt; the engine change itself was re-verified by `Name=RowParameterColumnOrder|Name=RowLibrary|Name=RowAllocation|Name=ScanTable|Name=Explode|Name=TransitionConstraintWithNamedRowVariables|Name=NilLibrary|Name=NodeOptimization` (8 passed, 20 s). The seven part commands were not called for: the change touches neither the lexer, parser or compiler nor the build or test infrastructure.

Documentation gates, all 0 errors: `check_size.py` (74 files, 0 over), `check_links.py --index-coverage` (4,425 links), `check_notes.py` (383 entries on 42 pages), `check_d4.py --classes tests/goldens/registered-classes.txt` (1,095 class names), `check_quotes.py` (6 quoted statements), `check_paths.py` (4,154 files).

No pre-existing failure was met, and `tickets/.pre-existing-error.md` was not written.
