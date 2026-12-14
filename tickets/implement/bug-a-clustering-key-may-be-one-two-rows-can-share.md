description: A table can say that one of its uniqueness rules does not apply to rows that leave a column empty, and can also say that rule is the one its rows are physically kept in. Such a table then refuses a second row that leaves the column empty, which the rule was supposed to permit, and reports an internal error naming neither the table nor the column.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, docs/architecture/devices/the-memory-device.md, docs/migration-notes/d4-language/tables-in-memory.md, docs/modernization-plan/known-defects.md
repro: verified
difficulty: easy
----
## What is wrong

A D4 key may carry `DAE.IsSparse = "true"`, which says the uniqueness it declares does not apply to rows that leave one of its columns nil: any number of rows may have nil there. A key or a declared `order` may also carry `DAE.IsClustered = "true"`, which names it as the one the table's rows are physically kept in. Put both tags on one key and the table refuses the second row that leaves the column nil:

```
create table T in System.Temp { A : Integer nil, B : Integer, key { A } tags { DAE.IsSparse = "true", DAE.IsClustered = "true" }, key { B } };
insert table { row { nil as Integer A, 1 B } } into T;
insert table { row { nil as Integer A, 2 B } } into T;   -- Internal Index Error: "Duplicate key violation."
```

Measured 2026-12-14 at `06463dc4` through an in-process engine with no database server (`dataphor d4 run --in-process` over a copied library folder). The `create table` and the first `insert` both succeed; the second fails. The error names no table, no column and no constraint, and is raised from inside a storage structure rather than by the constraint checker.

Nothing in `libraries/`, `samples/` or `tests/` declares either tag, so no shipped library or sample is affected.

## Where it comes from

`Compiler.FindClusteringKey` (`src/engine/DAE/Compiling/Compiler.cs:3486`) answers "which key are this table's rows kept in". It answers in two steps. A key tagged `DAE.IsClustered` is returned whatever else is true of it - **sparse included**; otherwise the smallest key that is not sparse is returned. So the first step hands back a key the second step was written to refuse.

Every consumer then treats the answer as a key that tells any two rows apart, because that is the only thing a clustering key is for. The in-memory device keys the tree that holds the rows on it, so two rows the key cannot separate collide inside the tree and the insert fails with the tree's own error. `NativeTable.AccessPaths` derives that key (`src/engine/DAE/Runtime.Data/NativeTable.cs:220` carries the `NOTE:` that filed this ticket) and its remarks state the requirement the answer does not meet: "its key has to tell any two of them apart". `Compiler.EnsureOrderUnique` appends the same key's columns to a partial order to make it unique, so an ordered read of such a table claims a sequence that is not actually determined - read from the code, not measured.

## The fix, measured

One condition, at the one site: a key tagged `DAE.IsClustered` is the clustering key only where it is not sparse.

```csharp
if (!key.IsSparse && Convert.ToBoolean(MetaData.GetTag(key.MetaData, "DAE.IsClustered", "false")))
	return key;
```

That is the whole change to the engine. Measured on 2026-12-14 with exactly that edit built into `Alphora.Dataphor.DAE.dll`: the script above holds both rows and `Count(T) = 2`, a restriction by the other key (`Count(T where B = 2)`) answers 1, and ten neighbouring coverage scripts pass (`--filter "Name=Orders|Name=Tables|Name=KeyAffectingUpdate|Name=JoinKeyInference|Name=DeferredConstraintsWithKeys|Name=CreateTableFrom|Name=Browse|Name=DML|Name=Devices"`, 10 passed in 42 s).

**The tag's physical ordering is kept, not given up.** `Compiler.FindClusteringOrder` is deliberately left alone: it goes on answering the tagged sparse key, so the clustering *order* is still that key and the clustering *key* is now the smallest non-sparse one. `NativeTable.AccessPaths` keys the clustered tree on the clustering order completed with the clustering key, so the tree is keyed on the sparse key's columns followed by the other key's - the rows are still kept in the order the tag asked for, and the tree can now tell two of them apart. That is the same shape the engine already uses for a tagged declared `order` that two rows can share, which is what makes this the conservative answer rather than a new rule.

Which is also why the two functions are now allowed to name different keys. [The memory device's architecture page](../../docs/architecture/devices/the-memory-device.md) says today that `FindClusteringKey` answers "the tagged key, or the smallest non-sparse one"; that sentence needs the sparse case added. The page is at 1,351 words against a 1,500-word cap (measured 2026-12-14), so adjust the sentence that is there rather than adding a paragraph.

## What this ticket is deliberately not

The ticket this came from also carried two shapes built on `DAE.Enforced = "false"` - a table whose only key is unenforced, and a clustered unenforced key beside an ordinary one - and proposed one condition covering both tags. **That half is not settled and is not in scope here.** `src/engine/DAE/Schema/SystemCatalog.d4` declares every key of every catalog table with `DAE.Enforced = "False"` and relies on each of them identifying a row, so a `FindClusteringKey` that skips unenforced keys makes the engine refuse its own catalog: measured 2026-12-14 with that edit built in, the coverage template instance failed to build with *Unable to determine a clustering order for table variable "System.TableVars" because it has no non-sparse keys defined*. What the tag promises about duplicate values is therefore a decision for a human, filed as `decide-what-an-unchecked-uniqueness-rule-promises` in `tickets/blocked/`, with the measurements behind it. Both unenforced shapes stay as they are until that comes back; the `NOTE:` in `NativeTable.cs` has to be narrowed to say so rather than deleted.

## TODO

- Add the `!key.IsSparse` condition to the `DAE.IsClustered` arm of `Compiler.FindClusteringKey`, with a remark saying why a sparse key cannot be the clustering key and that `FindClusteringOrder` still answers it so the tag's ordering is kept.
- Narrow the `NOTE:` above `NativeTable.ClusteringKeyOrder` to the unenforced half only, pointing at the blocked ticket rather than at this slug, and correct the remark on `ClusteringKeyOrder` that says a table with no non-sparse, non-tagged key "cannot be created" - with the sparse arm fixed, the tagged sparse key no longer reaches that shape either.
- Add the reproduction to `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, as a block beside `TestClusteredOrderNotUnique`: the declaration above, both nil rows inserted, `CheckCount` of the whole table and of a restriction by the other key, and `TestSearchable` against the `browse by` equivalent, in the style the blocks around it use. No manifest change - `Orders` is already a `pass` entry.
- Update the `FindClusteringKey` sentence in `docs/architecture/devices/the-memory-device.md`, and re-run `python tools/docs-size-check/check_size.py`.
- Add a migration-note entry to `docs/migration-notes/d4-language/tables-in-memory.md`, whose existing entry already covers `DAE.IsClustered` on a table in memory: a key carrying both `DAE.IsSparse` and `DAE.IsClustered` now takes the rows the sparse key permits. `Look for` names `DAE.IsSparse`, `Storage.IsSparse`, `DAE.IsClustered` and `Storage.IsClustered`. Run `python tools/docs-migration-notes/check_notes.py` after.
- Add a row to `docs/modernization-plan/known-defects.md` (next free number is K60), naming the site, the measurement and this slug, in the form K58's row uses.
- Tests: build, then run the fixtures and coverage scripts that cover the files changed - the nine script names above are what was measured, and `Name=Orders` is the one that must now exercise the new block. Name the filter in the handoff.
