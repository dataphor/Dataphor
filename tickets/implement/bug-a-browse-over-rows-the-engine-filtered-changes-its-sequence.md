description: Paging back and forth through a filtered list can skip rows, show some twice and change their order, when the list comes from a database table and the filter is one Dataphor has to apply itself.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/RenameNode.cs, src/engine/DAE/Language.D4/Language.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes.md
difficulty: hard
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A browse over rows the engine filtered mixes the device's sequence with the engine's comparison

A *browse* (`BrowseNode`, `BrowseTable`) serves a cursor that moves both ways and searches. It is a set of statements, called variants, each reading the source forward or backward from some row. Each variant is compiled from `(<source> where <after this row>) order by <order>`.

Where the engine has to evaluate the source, the three parts of a variant follow two different rules:

- The "after this row" filter is the engine's comparison.
- A forward variant is not sorted, because the source's order is already `Equivalent`. Its rows arrive in the database's sequence.
- A backward variant is sorted by the engine, into a copy of the whole source, because a descending order is not `Equivalent` to an ascending one.

So the direction and the starting row decide which sequence a user sees.

## Reproduction

Measured 2026-12-25 at `6ce28070`, with `dataphor d4 run --in-process`, on SQL Server 2016 LocalDB and PostgreSQL 16.2. `ES1` is `{ K : String, V : Integer, key { K } }` on the device, holding apple, Banana, cherry, Date. `Unsupp` is an operator with no device map. The cursor is `capabilities { Navigable, BackwardsNavigable, Bookmarkable, Searchable } type dynamic`. Both servers answer the same.

| Cursor over | `Next` to the end | then `Prior` to the start | from the 2nd row, `Prior` to the start |
|---|---|---|---|
| `ES1` | apple Banana cherry Date | Date cherry Banana apple | apple |
| `ES1 where Unsupp(V)` | apple Banana cherry Date | cherry apple Date Banana | **nothing** |

The last column is new since the bug was filed: rows are **lost**, not only repeated or reordered.

It is not limited to the capability path (`CursorNode.BindSourceNode`). `browse by`, which every derived form and `DataView` uses (`Compiler.CompileBrowseExpression`), does the same. So do these sources: `add { Unsupp(V) B }`, a left join to an in-memory table, `rename`, `over`, `adorn`, an inner join to an in-memory table, and a range the engine evaluates. A two-column key of text and Integer fails on both servers (on PostgreSQL, `Prior` from the 3rd row finds nothing). A `Guid` key fails on SQL Server and is right on PostgreSQL.

Consistent today, and to be left alone: `browse by { K desc }`, `browse by` a column the source is not ordered by, and `order by`. The engine sorts every variant there.

## The fix: put the filter and the sort underneath the engine's work

The engine's restriction does not have to be the innermost operation. `(T where Unsupp(V)) where K > x order by K` is the same rows as `((T where K > x) order by K) where Unsupp(V)`, and in the second form the device answers both the filter and the sort.

When the `BrowseNode`'s source is not device-supported and `Order.IsDeviceSequence(Order.Columns.Count)` is true, compile each variant from the source's expression with `(<inner> where <condition>) order by <columns>` inserted beneath the operators the engine evaluates, and keep the same `order by` on top. The top one then passes the rows through without sorting.

A prototype of this was run against both servers. Every source above except the three under *The fallback* walked in one sequence, the database's, in both directions and from any row. Two-column and `Guid` keys did too.

### Cost

200,000 rows, `BIG where Unsupp(V) browse by { K }`, SQL Server 2016 LocalDB, Debug, one run each, whole-process time. Starting the engine is 2.5 s of every figure.

| | Today | Pushed down | Sorted copy |
|---|---|---|---|
| Open and read 1 row | 4.1 s | 4.3 s | 16.7 s |
| Read 20 rows | 4.2 s | 4.5 s | 16.0 s |
| Read 20 rows, step back 1 | 18.4 s | 4.6 s | 15.7 s |
| `Last`, step back 1 | 13.2 s | 4.0 s | 14.1 s |

This is why the copy is only the fallback: it adds about 12 s before a form shows its first row. The push-down costs nothing measurable on opening, and stepping back stops reading the whole table.

### Which operators the insertion goes beneath

`RestrictExpression`, `ExtendExpression`, `AdornExpression`, `RenameExpression` and the left side of `LeftOuterJoinExpression`. Go as deep as these allow. `rename` is not optional: every derived form is `<query> rename Main … browse by { Main.K }`, so without it a form over a filtered query always takes the fallback.

- **Names.** `RenameNode.EmitStatement` lists every column, so follow each order column from alias to source name, one rename at a time. A column may keep its own name (`rename { K K, V VV }`), so substitute once per level. The prototype looped until no mapping was left and never ended. The inserted condition and `order by` use the inner names. The `origin` side and the outer `order by` keep the outer ones.
- **Do not alter a shared tree.** `_sourceExpression` is emitted once and reused for every variant. Emit the source again (`SourceNode.EmitStatement(EmitMode.ForCopy)`) for a variant that is spliced. The five classes above are created new by each emit, so setting their `Expression` is safe. `AdornNode` adds its own lists to the new expression, so do not touch those.
- **`order by` inside another expression has no D4 text.** The parser takes it only at the top of a cursor's expression. The compiler accepts the tree, which is all a variant needs, but the variant cannot be written out and parsed again.

### The fallback

Three of the sources measured still changed sequence with the push-down: `over`, an inner join the engine evaluates, and a range the engine evaluates. For the first two the insertion stops above an operator it cannot pass. For the range, `RestrictNode` asks for its source in ascending order (`EnsureSearchableNode`) and undoes a descending one. A column type the device cannot compare would be a fourth case.

There the whole source is read into a copy in the engine's sequence, and that copy serves the cursor.

**Decide by looking at the compiled variant, not at the shape of the expression.** A variant is sound when the inserted `order by` came out device-supported and the variant's own `Order.IsDeviceSequence` is still true over all its columns. An `OrderNode` that has to sort does not copy the flag, so a re-sort anywhere above the insertion shows up there. The range case passes forward and fails backward, so test one variant of each direction, anchored on the full order.

**Decide once, on first open, under the node's lock.** `BrowseNode.InternalExecute` can compile the two variants, which the cursor would mostly compile anyway, and return a `CopyTable` over its own source when either fails. `CopyTable` takes a `CopyNode` but uses only members of `BaseOrderNode`, so widening its constructor should be enough. Check that `SourceNode` can be executed there; today only the variants ever are. A variant compiled later that fails the test must raise an internal error, never answer.

### What must not change

- A source the device evaluates, and an order whose columns the device sorts as the engine does (numbers, dates), keep the plan and the variants they have.
- `BrowseNode.DetermineCursorBehavior` copies the flags from the source **by position** even where the two orders are unrelated, so `browse by { V }` over a source ordered by `K` is marked although the engine sorts it. Copy them only where `Order.Equivalent(SourceNode.Order)`. That keeps the consistent cases listed above on the plan they have.
- Known and left: over an engine-evaluated source, `browse by { K desc }` gives the engine's sequence where `browse by { K }` gives the database's. Each cursor is consistent in itself. Put a `NOTE:` at the condition: pushing it down as well would work (the prototype did so) and would change the order such a list shows today.

### Alternative weighed

Filtering by position in the device's sequence, by reading until the current row is met, needs that row to still exist, reads from the start each time, and has no answer for a search on a value that is not there.

## Expected behaviour, and the test

For any expression, with F the rows `Next` returns from the start:

- `Prior` from the end returns F reversed.
- From each row found by `FindKey`, `Next` returns the rest of F, and `Prior` returns the part of F before it, reversed.
- F holds exactly the rows of the expression.

Write that as one helper that takes a list of expressions, beside `DeviceSequenceProbe` and in its style, called by one case in each of `LiveDeviceTest` and `LivePGSQLDeviceTest`. No expected order is written down. The questions, over the probe's existing device tables (`SequenceText`, `SequenceGuid`, `SequenceGroup`, `SequenceInteger`): the unmapped restriction by capability and by `browse by`; `extend`; `adorn`; `rename Main`; `rename` that keeps a column's name; a left join; the fallbacks (`over`, inner join, engine range); the two-column key; the `Guid` key; descending; and Integer as the control. An in-memory table keeps no rows between processes, so fill it in the same run.

An instance of that helper must fail before the change on both servers.

## TODO

- Write the live test helper and its two cases, and see both fail.
- Correct the flag copy in `BrowseNode.DetermineCursorBehavior`.
- Build the pushed-down variant expression, with the column names followed through `rename`.
- Add the soundness test on a compiled variant and the copy fallback.
- Confirm that plans over a device-supported source and over an Integer key are unchanged.
- Update `docs/architecture/devices/whose-answer-a-device-gives.md`: add the browse to *What the engine does about it*, and drop its half of the closing `NOTE:`. Run `python tools/docs-size-check/check_size.py`.
- Add a row to `docs/modernization-plan/known-defects.md`. K72 was the next free number on 2026-12-25.
- Add a migration note: a list over an engine-evaluated filter no longer changes order when paged backward, and one that takes the fallback shows the engine's order from the first row and reads the whole source on opening. Run `python tools/docs-migration-notes/check_notes.py`.
- Re-measure the live fixtures' case counts quoted in `AGENTS.md`.
- Run `dotnet build Dataphor.slnx`, the two live fixtures, `DeviceTranslationGoldenTests`, and the coverage scripts for cursors, joins, orders and restrictions, by `--filter`.

`a-postgresql-key-search-reads-the-rest-of-the-table` (`plan/`) also names these two source files. It is about how many rows a variant's statement sends, not which sequence they come in, so neither waits for the other. Pushed-down variants on PostgreSQL will have the cost it describes.
