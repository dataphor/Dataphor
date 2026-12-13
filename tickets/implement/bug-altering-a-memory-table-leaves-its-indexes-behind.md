description: Adding a uniqueness rule or a sort order to a table kept in Dataphor's own memory, after the table has already been used, leaves the table without the internal index that addition needs. Reading the table in that order then stops with an internal error that names nothing, and goes on failing until the server is restarted.
prereq: bug-memory-device-offers-an-index-it-does-not-keep
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-13T16:40:19.650Z (agent: claude)
  Log file: C:\Projects\DataphorModernized\modernization\tickets\.logs\bug-altering-a-memory-table-leaves-its-indexes-behind.implement.2026-12-13T16-40-19-650Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
## What is wrong

A table on the in-memory device (`System.Temp`, or any device of class `System.MemoryDevice`) keeps one internal index - a tree - for each way its rows can be looked up: one for each key, one for each declared `order`. Those trees are built once, when the table is first touched. An `alter table` that **adds** a key or an order afterwards is accepted, changes the table variable, and leaves the trees as they were. Reading the table in the new order then fails, because the device offers an access path no tree keeps.

Measured 2026-12-13 on `modernization` at `3d54af91`, through an in-process engine with no database server. Two tables, each `{ A : Integer, B : Integer, key { A } }` in `System.Temp` and each holding one row before the alteration:

| What was run | Result |
|---|---|
| `alter table K1 { create key { B } }` | succeeds; the row is still there (`Count(K1) = 1`) |
| `alter table K2 { create order { B } }` | succeeds; the row is still there |
| `cursor(K1 order by { B })` afterwards | *Runtime error: Index was outside the bounds of the array* |
| `cursor(K2 order by { B })` afterwards | *Runtime error: Index was outside the bounds of the array* |
| `insert` of a row with a duplicate `B` into `K1` afterwards | correctly refused: *The table K1 already has a row with B (10).* - so the new key is enforced, and this is not an integrity hole |
| either ordered read in a **fresh server process** | works: the trees are rebuilt from the whole table variable when the table is next created |

The read has to be compiled *after* the alteration to fail - a statement compiled before it was planned against the table variable as it then was, so the engine sorts for the order itself and nothing goes wrong. In the measurement each read was run through `Execute('...')` after the alteration for that reason.

The error names no table, no order and nothing a reader could act on, and it persists for the life of the server process.

## Why

`MemoryDevice.InternalExecute`'s `AlterTableNode` arm (`src/engine/DAE/Device.Memory/MemoryDevice.cs`) is:

```csharp
else if (planNode is AlterTableNode)
{
    // TODO: Memory device alter table support
    return null;
}
```

So nothing reaches the `NativeTable`. `InternalPrepare`'s own `AlterTableNode` arm refuses only *column* additions and removals (`UnimplementedCreateCommand`, `UnimplementedDropCommand`) and accepts every other alteration, including a key or an order. The compiler then plans reads against the altered table variable, the device offers the new access path, and `NativeTable.IndexFor` finds no tree for it.

This is the remaining arm of the invariant `bug-memory-device-offers-an-index-it-does-not-keep` states: **the memory device may advertise only an access path some tree of the table can actually be read in.** That ticket makes the *derivation* of those paths one thing, shared between the device and the table; this one keeps a table that already exists in step with its own table variable after an alteration. It needs that ticket's `NativeTable.AccessPaths` to say which trees the altered table should have, which is why it is chained behind it.

A removal is the mirror image and is not an error: `alter table ... { drop order { B } }` leaves a tree nothing reads, which every insert, update and delete still maintains. Waste, not a defect, and the same reconciliation is where it stops.

## What a fix has to do

Reconcile the table's trees with its table variable when the alteration executes, keeping the rows:

- In the `AlterTableNode` arm, find the native table the way the `DropTableNode` arm does (`GetTables(tableVar.Scope)`, then `IndexOf(tableVar)`) and do nothing where the table has not been touched yet - there is no `NativeTable` to fix, and the one built later is built from the altered variable.
- Ask the table to reconcile itself, under its own write lock: a new `NativeTable` method beside `Truncate`, which holds that lock the same way. Re-derive `AccessPaths(manager, TableVar)`, then
  - **drop** each non-clustered tree whose order is no longer derived,
  - **build and populate** a tree for each derived path that has none, by reading the rows out of the clustered tree,
  - and where the **clustered** path itself changed - which an alteration that moves the `DAE.IsClustered` tag can do - rebuild everything: the clustered tree's key and data row types both change with it, so read the rows out, `InternalDrop`, `Create`, and insert them again. `Truncate` already does the drop-and-create half of that.
- An alteration that leaves the derived paths unchanged must do nothing at all. `alter table` on a memory table is also how an application changes constraints and metadata, and those arrive through the same node.

NOTE for the implementer, not a separate ticket: the memory device's own rollback is a no-op (the engine's undo log drives it, see the accepted-tradeoff `NOTE:` in `MemoryDeviceSession`), so an alteration that is rolled back leaves whatever trees the reconciliation built. An extra tree is maintained and never read, which is the removal case above - waste, no wrong answer. Say so in a `NOTE:` at the reconciliation site rather than growing the ticket.

## Tests

The reproduction goes in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, which already owns the access paths an in-memory table keeps, and whose manifest entry is `Orders` in `tests/DAE.Server.Tests/coverage-manifest.json`. Two cases, each on a table holding a row before the alteration, with the read compiled after it (through `Execute('...')`, as the measurement above did - a read compiled earlier does not exercise this):

- `alter table ... { create order { B } }`, then an ordered read by `{ B }` gives the rows, and `TestSearchable` holds the sequence against the engine's own answer (`browse by`) the way the script's other blocks do.
- `alter table ... { create key { B } }`, then the same.

One more case is worth its two lines because it is the half this fix could silently get wrong: `alter table ... { drop order { B } }`, then an ordered read by `{ B }` still gives the rows - from the engine's sort now, not from a tree - and `CheckSupported` is **not** asserted for it, because the device is no longer expected to offer that path.

Never edit an expected value in an existing D4 test script to make it pass. A coverage script runs from the layout, so `dotnet build Dataphor.slnx` after editing the `.d4`, or the run uses the previous copy.

Build first, then the targeted set for this stage:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=SessionTables|Name=LibraryAdministration"
```

`Name=Tables` and `Name=SessionTables` are the scripts that alter tables; `Name=LibraryAdministration` alters catalog-held ones. Name the filters used in the handoff, and leave the wider ring to review.

## Documentation

- A row in `docs/modernization-plan/known-defects.md`, after the one `bug-memory-device-offers-an-index-it-does-not-keep` adds.
- A migration-notes entry on `docs/migration-notes/d4-language.md`: an application that alters a memory-device table at run time and then reads it in the new order used to fail until the server restarted, and now does not. Its `Look for` terms are the literal strings such an application contains - `alter table`, `create order`, `create key`, `System.Temp`. That page is at its 4,000-word limit; the prereq ticket splits it, so re-measure before writing (`python tools/docs-size-check/check_size.py --limit 0`) rather than assuming either state. Add the `pages.tsv` line and run `python tools/docs-migration-notes/check_notes.py`.
- If the prereq's architecture page (`docs/architecture/devices/the-memory-device.md`) states the invariant without saying when the trees are derived, add the one sentence that says an alteration re-derives them. Run `check_size.py` after.

## TODO

- Add the reconciliation method to `NativeTable`, under the write lock, over `AccessPaths` from the prereq ticket: drop the trees no longer derived, build and populate the ones newly derived, and rebuild everything where the clustered path changed.
- Call it from `MemoryDevice.InternalExecute`'s `AlterTableNode` arm, for the table variable's own scope, doing nothing where no native table exists yet; delete the `// TODO: Memory device alter table support` comment, or narrow it to the column alterations that are still refused.
- Add the `NOTE:` about a rolled-back alteration at the reconciliation site.
- Append the three cases to `Orders.d4` and widen its `coverage-manifest.json` note.
- `dotnet build Dataphor.slnx`, then the targeted filter above.
- Known-defects row; `d4-language` migration-notes entry and its `pages.tsv` line; the architecture sentence if it is missing. Run `check_size.py`, `check_notes.py` and `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt`.
