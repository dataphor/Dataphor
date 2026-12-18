description: Make the engine remember where a column sits in the rows it is reading, instead of looking the name up again for every single row. Finished research measured that one lookup as most of the time a long query spends evaluating its expressions.
prereq: ws14-precompilation-decision
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Schema/Schema.cs, src/engine/DAE/Runtime.Data/RowValue.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4, tests/Dataphor.Benchmarks/Program.cs, tests/Dataphor.Benchmarks/README.md, docs/perf-baseline.md, docs/precompilation-research.md, AGENTS.md, tools/docs-size-check/README.md
difficulty: hard
----
Decided `the owner, 2026-12-17`: revert the experiment, and store the column index where we can. `ws14-precompilation-decision` is the revert and has landed; this is the second half - the one part of the experiment that pays for itself, taken on its own.

## The finding this is built on

`StackColumnReferenceNode` is the plan node that reads one column out of a row sitting in a stack slot - the node behind `Amount` in `where Amount > 0` and behind every column name in an `extend`. Its `InternalExecute` resolves that column **by name on every execution**, because the `USECOLUMNLOCATIONBINDING` branch that would have bound a position at compile time is compiled out of this engine (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs`, the `StackColumnReferenceNode.InternalExecute` `#else` branch).

The lookup is not a dictionary probe. `Schema.Columns.IndexOf(string)` (`src/engine/DAE/Schema/Schema.cs`, around line 1500) takes `lock (this)` on the column list, allocates a `List<string>` for the ambiguity report and an `IntegerList` for the matches, and does a dictionary lookup per namespace depth. That is a lock and about four allocations **per column read per row**, measured at 0.28 to 0.36 µs a read by `research-expression-compilation-spike` and written up in [docs/precompilation-research.md](../../docs/precompilation-research.md).

The reverted prototype got most of its headline speed-up from remembering the answer rather than from the code it generated: of about 268 ms of expression time in a 30,000-row scan whose predicate reads thirteen columns a row, remembering the index was worth 108 to 139 ms and the generated code 28 to 68 ms - the second figure being the same size as that measurement's own standard deviation. Remembering the index needs no code generation, no second evaluation path, nothing at prepare time and no wrapper between an error and its locator. That is why this is a ticket and the prototype is not.

## The design, settled

A memo of **one entry per node instance**, keyed on the row type the index was resolved in, matched by reference:

- A private sealed immutable pair class nested in `StackColumnReferenceNode` holding two readonly fields: the `Schema.IRowType` the index was resolved in, and the `int` index.
- A private field on the node holding one instance of that pair, or null.
- `InternalExecute` keeps its nil-row short-circuit first, then reads the field **once** into a local, uses the index when `ReferenceEquals(pair.RowType, row.DataType)`, and otherwise resolves by name, builds a new pair and stores it back with **one reference assignment**.

Three properties make that correct with no locking:

- **The race is benign.** A plan node is shared by every execution of a cached plan, concurrent ones included. Two threads racing both compute the same answer for the same row type and one assignment wins; a reader can never see a half-written pair, because the pair is immutable and installed whole. This is exactly how the prototype's own memo was written, for the same reason.
- **Reference identity of the row type is enough; the index needs no second check.** A `Row` sizes its storage from its type at construction - `new NativeRow(DataType.Columns.Count)`, `src/engine/DAE/Runtime.Data/RowValue.cs` - so a row type instance whose column list changed while rows of it were alive would already have broken the row itself, independently of any memo. Do not add a name or position re-validation: comparing the resolving identifier with the column's name would be wrong in both directions, because a resolving identifier may be unqualified where the column it resolves to is qualified, which would silently stop the memo ever hitting.
- **The error paths are unchanged because nothing but a found index is ever stored.** `IndexOf` throws `SchemaException` (`AmbiguousObjectReference`) when more than one column matches, and returns -1 when none does, which this node turns into `CompilerException.Codes.UnknownIdentifier`. Store only a non-negative index, so an ambiguous or unknown name takes the identical path on every execution, as often as it does today.

What is deliberately **not** in the design: any fallback, self-disabling or multi-entry cache. The worst case - a site fed rows whose type is a fresh instance every time, which is what the native CLI's per-call row marshalling and the browse tables' per-seek key rows build - costs one small allocation and a reference comparison on top of the lookup it was meant to remove, against a lookup that already takes a lock and allocates about four objects. That is not worth a second mechanism, and a self-disabling memo would need a thrash signal that nothing here can measure. Record it as a tripwire `NOTE:` at the site instead, with the remedy named (a memo keyed on the column object, or a fall back to the plain lookup after repeated replacement) and the revisit condition: a profile in which the replacement path shows up.

## Edge cases & interactions

- **Concurrent execution of one cached plan.** Covered by the single-assignment design above; verified by inspection and by the pair being immutable with readonly fields - there is no test that can show a benign race, and a mock would be at the wrong layer.
- **A nil row, or a nil column value.** The `#if NILPROPOGATION` short-circuit stays ahead of the memo and the `HasValue`/`ByReference` tail after it stays byte for byte as it is; the memo sits between them and nowhere else. Verified by `Name=NilLibrary` and by reading the diff.
- **A row type instance that arrives once and never again.** Described above; verified by inspection, with the `NOTE:` saying it is unmeasured.
- **The dead `USECOLUMNLOCATIONBINDING` branch.** It is compiled out (`DAE.csproj` sets `USENATIVE;NATIVEROW;USEOBJECTVALIDATE;NILPROPOGATION` and nothing else). Edit the live `#else` branch only and leave the dead one exactly as it is - it is the historical record of the positional binding this memo is the careful version of. Verified by inspection.
- **`InternalClone`.** A cloned node must start with an empty memo. It copies `Identifier`, `_resolvingIdentifier`, `Location` and `ByReference` today; do not add the memo to it. Verified by inspection.
- **Qualified reads (`parent.`, `left.`, `right.`, `source.`).** The node resolves through `_resolvingIdentifier`, which the `Identifier` setter derives and nothing changes afterwards. The memo keys on the row type, not on the identifier, so a qualified read behaves exactly as before. Verified by `Name=Explode` and `Name=TransitionConstraintWithNamedRowVariables`.
- **Nothing about device translation, plan XML or the node's public surface changes.** No node type is added, `DeviceSupported` is untouched, `WritePlanAttributes` gains no attribute, and the memo is a private field and a private nested type, so no extension can see it. That also means **no migration note is owed**; say so in the handoff rather than leaving the reviewer to derive it.
- **One other open ticket names the same file.** `backlog/bug-passing-one-variable-to-two-by-reference-operands-leaks-a-value` touches `ImperativeNodes.cs` too, but at a different site and for a different cause - how a by-reference operand hands over the value a slot owns, in `StackReferenceNode` and `InstructionNode`. Nothing to coordinate; it is named here so that a second diff in this file is not a surprise.
- **A vestigial statement in the same class.** `DetermineCharacteristics` opens with `var column =` immediately followed by `IsLiteral = false;`, which parses as an assignment to an unused local and is a half-written line left behind long ago. Remove the `var column =` prefix while in the file, and list it in the handoff so it does not read as drive-by churn.

## Tests

One characterization test, in D4, at the lowest layer that shows the behaviour: `tests/libraries/TestFramework.Coverage.Scripts/Documents/RowParameterColumnOrder.d4` already proves that passing a row to an operator respects column order rather than position - which is precisely the invariant a positional memo can break. Add cases to it: one operator called **more than once in the same session**, so that the same compiled body and the same node instances serve both calls, with rows whose columns are written in different orders, asserting the right column comes back every time; and the same shape with rows coming from two different sources (a row selector and a row read out of a table), so that a node sees more than one row type instance across executions. Add cases only - **never edit an expected value already in that script**; there is no reference runtime, so those assertions are the record of correct behaviour.

No other new test. The change adds no new public behaviour, and the rest of what it touches - every column read in the engine - is what the coverage corpus already runs on every build.

Targeted run for the implement stage (name the filters in the handoff):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=RowParameterColumnOrder|Name=RowLibrary|Name=RowAllocation|Name=ScanTable|Name=Tables|Name=Views|Name=Explode|Name=TableCallsWithStackReferences|Name=TransitionConstraintWithNamedRowVariables|Name=NilLibrary|Name=NodeOptimization"
```

Those are the script that owns the new cases plus the scripts that most exercise column reads out of a row in a slot: row values and allocation, scans, views, explode's parent columns, table calls with stack references, named row variables in transition constraints, nil propagation and the node-optimization shapes.

## The measurement, and the order it has to be made in

The report's figure for this memo was measured *inside* the compiled prototype, which is gone, so this ticket owes its own before-and-after on the interpreter. It is the engine's own speed now rather than a prototype's, so it is published in [docs/perf-baseline.md](../../docs/perf-baseline.md), in a short section of its own following that page's existing conventions (Release, the `dev-slow` machine-class label, no environment header, no comparison with the Debug timing-script figures), with a one-line pointer from the recommendation in `docs/precompilation-research.md`.

`ws14-precompilation-decision` removed the benchmark class that measured the prototype, so add one: `ColumnReferenceBenchmarks` in `tests/Dataphor.Benchmarks`, with the same shape the report's numbers were taken against so the two are comparable - one 30,000-row in-memory table with an integer key and three integer columns, scanned to the last row through a cursor with the report's 25-node predicate and 7-node `extend` in the plan, plus the bare scan of the same table as the control. Recover the table, the fill script, the expressions and the self-check that proves an iteration did the work from the deleted class rather than writing them again:

```
git show 49d1ea44:tests/Dataphor.Benchmarks/ExpressionCompilationBenchmarks.cs
```

Keep only what a single-arm interpreter measurement needs: no arms, no switches, no compiled-subtree count, no hit-and-miss counters. Register it in `Program.EveryBenchmarkClass` with its own iteration count and the ordering reason the removed class recorded (it goes before the catalog-load class, whose heap makes its untimed setup an order of magnitude dearer).

**The order matters and cannot be recovered afterwards** - the "before" run has to happen while the engine is still unchanged, and `git stash`, `git restore` and `git checkout --` are forbidden here:

- Add the benchmark class and its registration **only**. Build Release, run it, keep the export. That is *before*.
- Then make the engine change. Build Release, run it again. That is *after*.
- Record both in `docs/perf-baseline.md`, as means with their spread, and say plainly how many column reads a row the measured plan does, so the per-read figure can be derived rather than asserted.

Run it in the foreground with no redirection; the class is about half a minute and a Release build a minute or two, so this is comfortably inside what a ticket may run. If the difference comes out inside the run-to-run spread, say that and keep the change on its merits - a lock and four allocations removed from a per-row path - rather than quoting a figure the measurement cannot support.

## TODO

### Phase 1 - measure the engine as it is

- Add `ColumnReferenceBenchmarks` and its registration in `Program.cs`, recovering the table, fill script, expressions and self-check from `49d1ea44` as above.
- `dotnet build Dataphor.slnx -c Release`, run `artifacts/bin/DAE.Benchmarks/release/DAE.Benchmarks.exe --filter '*ColumnReferenceBenchmarks*'`, and keep the numbers. Do not touch the engine yet.

### Phase 2 - the memo

- In `StackColumnReferenceNode`: the private immutable pair type, the private field, the read-once-and-compare in `InternalExecute`, and the `NOTE:` tripwire at the site.
- Remove the vestigial `var column =` in `DetermineCharacteristics`.
- Build, then re-run the benchmark in Release for the *after* numbers.

### Phase 3 - the test

- Add the repeated-call and two-row-type cases to `RowParameterColumnOrder.d4`, adding only.
- Run the targeted filter above.

### Phase 4 - the documents

- `docs/perf-baseline.md`: the new section with before and after, and how to regenerate it.
- `docs/precompilation-research.md`: one line in the recommendation saying the follow-up landed and where its numbers are.
- `tests/Dataphor.Benchmarks/README.md` and `AGENTS.md`: the program has a third class again, with what it measures and what it costs to run.
- Re-measure the rows for both edited pages in `tools/docs-size-check/README.md`.

### Phase 5 - hand off

- Report the filters run, both benchmark figures with their spread, the conclusion that no migration note is owed, and the tripwire's wording and location.
