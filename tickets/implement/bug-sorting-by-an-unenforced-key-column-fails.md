description: A table may declare a uniqueness rule and tell Dataphor not to check it. If the data then breaks that rule, sorting the table by those columns stops with an internal error that names nothing. Make the sort work instead, and give it a stated row sequence.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, docs/migration-notes/d4-language.md
repro: verified
difficulty: medium
----
## What is wrong

A D4 key may carry the tag `DAE.Enforced = "false"`: the columns are unique, the application promises, and the engine is asked not to spend anything checking it. If the data in such a table does contain two rows sharing a value in those columns, sorting the table by them fails with

```
Internal Index Error: "Duplicate key violation."
```

naming no table, no column and no statement, out of a sort the application never asked for by name.

Re-measured on 2026-12-13 at HEAD of `modernization` (`936330ca`), through an in-process engine with no database server, over

```
create table T in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } };
```

holding `(1, 10), (2, 20), (3, 20), (4, 30)`, opening each cursor and stepping it three times:

| What was run | At HEAD | With the change below |
|---|---|---|
| `cursor((T where A > 0) order by { U })` | fails with the error above | succeeds |
| `cursor(T browse by { U })` | fails with the error above | succeeds |
| `cursor(T order by { U })` | succeeds | succeeds |

The third succeeds for an incidental reason: the table is on the in-memory device, which serves that one from a tree it keeps, and that tree is keyed on the order *completed* with the table's key. Anything the device cannot serve - the `where` in the first row is enough - makes the engine sort, and the sort is what fails.

## Why

Two pieces of the engine disagree about whether an unenforced key makes an order unique.

`Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs:3610`) answers yes if the order contains the columns of any key that is not sparse. It does not ask whether the key is *enforced*. So `order by { U }` is taken to be a total order already, and `Compiler.EnsureOrderUnique` - which exists to append the clustering key to a partial order, so that every order the engine works with is total - appends nothing.

`SortTableBase.InternalOpen` (`src/engine/DAE/Runtime.Data/OrderTables.cs:162`) is what every engine-side sort, copy and browse buffer is built on. It makes a table variable with the node's columns, **no keys** and one order - the node's - and hands it to `NativeTable`. With no keys, `Compiler.FindClusteringOrder` falls back to the first order, so the buffer's clustered tree is keyed on exactly that order; a tree's entries are keyed, so the second row with `U = 20` is a duplicate and the insert throws.

The invariant being broken is the one `EnsureOrderUnique` is named for: **an order a plan node carries is a total order over that node's table variable.** Every sort buffer depends on it, and nothing checks it.

## The decision this answers, and why it is not a specification question

The source ticket left open whether an unenforced key may be trusted for *uniqueness of an order*. It is settled, by the engine's own code and by what the change costs:

- `NativeTable.AccessPaths` (`src/engine/DAE/Runtime.Data/NativeTable.cs:202`) already holds that an unenforced key does **not** tell two rows apart - `(!key.IsSparse && key.Enforced) ? keyOrder : AccessPathOrder(...)` - and completes its order with the clustering key before keying a tree on it. That line landed deliberately, with remarks, in `bug-memory-device-offers-an-index-it-does-not-keep`. The compiler answering the same question the other way is the divergence, not a second valid reading.
- The engine *cannot* rely on an unchecked promise without a way to notice it broken; the tag's whole point is that nothing checks it.
- Where the application keeps its promise the completed order ranks the rows identically, because the appended columns only separate rows that tie - and rows cannot tie if the promise holds. So honest data sees no change of result, only a longer order; dishonest data gets a defined sequence instead of an internal error.

So: **do not trust it.** `IsOrderUnique` stops counting a key the engine does not police, and every partial order over such a key's columns is completed with the clustering key like any other partial order.

## What to change

### The one condition

`Compiler.IsOrderUnique` must require the key to be policed as well as non-sparse. **Read the key's `DAE.Enforced` tag, not `Schema.Key.Enforced`**, and read it without mutating:

```csharp
foreach (Schema.Key key in tableVar.Keys)
    if (!key.IsSparse && Convert.ToBoolean(MetaData.GetTag(key.MetaData, "DAE.Enforced", "true")) && OrderIncludesKey(plan, order, key))
        return true;
```

Two things make that shape necessary rather than preferred, both measured on 2026-12-13:

- **The flag is dropped by key inference; the tag is not.** `TableNode.CopyKey` (`src/engine/DAE/Runtime.Instructions/TableNode.cs:261`) and `Schema.TableVar.CopyTableVar` (`src/engine/DAE/Schema/TableVar.cs:2659`) both carry `IsSparse` and the key's metadata across, and neither carries `Enforced`, which defaults to `true`. Measured: patching `IsOrderUnique` to read `key.Enforced` fixes rows 2 and 3 of the table above - whose table variable is the base table, where the flag is right - and leaves row 1 failing, because the restrict node's inherited key claims to be enforced. Reading the tag fixes all three. That gap is a defect of its own and is filed as `debt-key-inference-drops-whether-a-key-is-policed`; when it lands, this condition should go back to `key.Enforced` and this remark with it.
- **`Compiler.GetEnforced` must not be called here.** It rewrites the deprecated `Storage.Enforced` spelling in whatever metadata collection it is handed and warns once per compile - it carries an accepted-tradeoff `NOTE:` saying so (`Compiler.cs:3170`). A predicate the compiler calls repeatedly, on live catalog keys, must not edit them; that is the class `tickets/plan/debt-compiling-a-statement-must-not-change-the-statement` is about. The translation has already happened by the time any key exists: `CompileKeyDefinition` calls `GetEnforced` on the key's own metadata as it builds it, so a plain `DAE.Enforced` read is sufficient. Confirm that with a probe (below) rather than taking it on trust.

Leave `!key.IsSparse` reading the flag: `IsSparse` *is* carried by inference. The asymmetry is worth one sentence of remark at the site so the next reader does not "tidy" one into the other.

### A remark at the seam, not a guard

Do **not** add a run-time uniqueness check to `SortTableBase.InternalOpen`. Re-deriving a compile-time answer there would mean asking `Compiler.IsOrderUnique` - and so `GetUniqueSort`, which can compile a sort - once per cursor open, for a condition that after this change has no known way to arise. Put the knowledge at the site instead, as remarks on `InternalOpen` saying what the buffer depends on: the node's order is a total order over the node's table variable, `Compiler.EnsureOrderUnique` is what establishes that, the buffer carries no keys of its own so `NativeTable` keys its clustered tree on that order alone, and an order that arrives partial therefore surfaces as the tree's own `Duplicate key violation` naming nothing. Name this ticket. (The existing `// TODO: Rewrite this...` stays; this is not that rewrite.)

### The reproduction

A block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, immediately after the existing `TestUnenforcedKey` block - which deliberately keeps the promise ("the values below are distinct, because an unenforced key is a promise the application makes and this script keeps it"). The new block is the same declaration with the promise *broken*, and it covers all three rows of the table above:

- the engine's own sort with no device access path involved: `TestSearchable('(TestUnenforcedKeyDuplicates where A > 0) order by { U }', ...)` or equivalent, which is the arm that fails at HEAD and involves no device path at all;
- `browse by { U }`, which fails at HEAD for the same reason through `CompileBrowseExpression`;
- plain `order by { U }`, which succeeds at HEAD off the device's tree and must keep succeeding.

`TestSearchable`/`TestNavigable` from `TestFramework.Coverage.Base` take two expressions as strings and walk both cursors, raising on the first disagreement; after the change the order and the browse complete to the same `{ U asc, A asc }`, so they agree. Add a `CheckCount` so a sort that silently dropped the duplicate row would fail too. Do not weaken the existing `TestUnenforcedKey` block - keep both, since the pair is what shows the promise kept and the promise broken.

### The migration-notes entry

An entry on `docs/migration-notes/d4-language.md`, in the same commit (`python tools/docs-migration-notes/check_notes.py` checks the shape). What an application can notice:

- the order an `order by` or `browse by` over an unenforced key's columns advertises now carries the clustering key's columns as well, which is what a cursor descriptor reports and what a SQL device emits in its `order by`;
- an order-dependent aggregate or an `explode` whose ordering is over such columns now gets the compiler's "order is not unique" warning, which it did not before (`Compiler.cs:14970`, `Runtime.Instructions/AggregateNodes.cs:72`) - a warning, not an error;
- the row sequence itself is unchanged wherever the application's promise holds.

`Look for`: `DAE.Enforced` (and the deprecated `Storage.Enforced`) in a `key` clause - that tag is the only way to reach any of this.

## What this is not

- Not `bug-a-clustering-key-may-be-one-two-rows-can-share` (`tickets/backlog/`), which is the same family at a different site: `Compiler.FindClusteringKey` may *name* an unenforced or sparse key as the one a table's rows are kept in. Fixing that does not fix this - `IsOrderUnique` would still call the order total and `EnsureOrderUnique` would still append nothing - and fixing this does not fix that. Leave it where it is; say in the handoff whether the condition here reads naturally as something `FindClusteringKey` could share later.
- Not `bug-a-memory-table-order-index-uses-a-random-key`, which fixed the in-memory device's own tree for a non-unique order and is what makes the third row above succeed today.
- Not sparse keys: `IsOrderUnique` already excludes those, which is why an order over a sparse key's columns is completed and sorts correctly (the `TestSparseKey` block of `Orders.d4` covers it).
- Not the `Schema.Key.Enforced` flag itself - `debt-key-inference-drops-whether-a-key-is-policed` owns that, and this ticket works around it on purpose.
- Not `bug-the-keys-of-an-expression-cannot-be-read` (`tickets/fix/`), met while measuring this one: `Keys(<expression>)` and `Orders(<expression>)` fail with the same opaque duplicate-key error for an unrelated reason. Nothing here depends on it.

## What was already measured

On 2026-12-13, at `936330ca`, with `IsOrderUnique` patched as above and the solution rebuilt:

- all three rows of the table at the top succeed;
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=JoinKeyInference|Name=DeferredConstraintsWithKeys|Name=KeyAffectingUpdate|Name=TestSargabilityWithConversion|Name=Cursors|FullyQualifiedName~CopiedKeyEnforcementTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~CursorTest"` passes - 29 tests, 37 s.

The patch was reverted; the tree is unchanged by that measurement. Treat the 29-test run as a starting point, not as the test pass this ticket owes.

## TODO

- Change the condition in `Compiler.IsOrderUnique` to require the key's `DAE.Enforced` tag, read non-mutatingly, and add the remark that says why the tag and not the flag, and why `IsSparse` still reads the flag.
- Probe that a key declared with the deprecated spelling reaches the new condition: a table whose key carries `tags { Storage.Enforced = "true" }` (which means *not* enforced) with duplicate values, sorted by that key's columns, must behave like the `DAE.Enforced = "false"` case rather than failing. `CompileKeyDefinition` should already have rewritten the tag; confirm it.
- Add the remarks at `SortTableBase.InternalOpen` stating the invariant the sort buffer depends on and where it is established.
- Add the reproduction block to `Orders.d4` beside `TestUnenforcedKey`, and leave that block as it is.
- Measure what a SQL device now emits for an order over an unenforced key's columns, with no database server, through the `TestFramework.SQLRecorder` route and `D4ToSQL` (the route is written up in the project's engine-by-hand notes; `DeviceTranslationGoldenTests` uses the same mechanism). Put the before/after in the handoff - the migration-notes entry claims the emitted `order by` gains columns and that claim should be measured, not reasoned.
- Add the migration-notes entry and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set: the `Orders` coverage script and the fixtures above, by `--filter`. Name the filters in the handoff.
