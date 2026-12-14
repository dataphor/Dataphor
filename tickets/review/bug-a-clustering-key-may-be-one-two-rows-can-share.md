description: A table can say that one of its uniqueness rules does not apply to rows that leave a column empty, and can also say that rule is the one its rows are physically kept in. Such a table used to refuse a second row that leaves the column empty, which the rule was supposed to permit; it now takes it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, docs/architecture/devices/the-memory-device.md, docs/migration-notes/d4-language/tables-in-memory.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
----
## What changed

One condition, at one site. `Compiler.FindClusteringKey` (`src/engine/DAE/Compiling/Compiler.cs:3501`) returned a key tagged `DAE.IsClustered` whatever else was true of it, sparse included, and every consumer treats the answer as a key that tells any two rows apart. A tagged key is now the clustering key only where it is not sparse:

```csharp
if (!key.IsSparse && Convert.ToBoolean(MetaData.GetTag(key.MetaData, "DAE.IsClustered", "false")))
	return key;
```

`Compiler.FindClusteringOrder` is deliberately untouched, so the tag's physical ordering is kept rather than given up: it goes on answering the tagged sparse key, and `NativeTable.AccessPaths` keys the clustered tree on the clustering order completed with the clustering key - the sparse key's columns followed by the smallest non-sparse key's. That is the shape the engine already uses for a tagged declared order two rows can share. A doc remark on `FindClusteringKey` says this, so the next reader does not "fix" the two functions into agreement.

Supporting edits:

- `NativeTable.cs`: the `NOTE:` above `ClusteringKeyOrder` is narrowed to the unenforced half, pointing at `decide-what-an-unchecked-uniqueness-rule-promises` in `tickets/blocked/` and saying why narrowing the same condition to unenforced keys is not available (the catalog's own keys are all `DAE.Enforced = "False"`). The `ClusteringKeyOrder` remark that spoke of "keys of which none is either non-sparse or tagged `DAE.IsClustered`" now says "all of whose keys are sparse", since the tag no longer exempts a sparse key.
- `Orders.d4`: new block `TestClusteredSparseKey`, beside `TestClusteredOrderNotUnique`.
- `docs/architecture/devices/the-memory-device.md`: the `FindClusteringKey` sentence now states the sparse case and why the two functions may name different keys. `check_size.py`: 0 over the limit (the page is still under the 1,500-word cap).
- `docs/migration-notes/d4-language/tables-in-memory.md`: new entry, `Look for` naming `DAE.IsSparse`, `Storage.IsSparse`, `DAE.IsClustered`, `Storage.IsClustered`. It needed a `tools/docs-migration-notes/pages.tsv` line too (key `da9f01828d19`) - `check_notes.py` reports a filled `Look for` cell with no page assignment as an error. `check_notes.py` now: 353 entries on 35 pages, 0 errors.
- `docs/modernization-plan/known-defects.md`: row K60.

## Use cases, and how the fix was validated

The ticket's reproduction, now in `Orders.d4` as `TestClusteredSparseKey`:

```
create table T in System.Temp { A : Integer nil, B : Integer, key { A } tags { DAE.IsSparse = "true", DAE.IsClustered = "true" }, key { B } };
insert table { row { nil as Integer A, 1 B } } into T;
insert table { row { nil as Integer A, 2 B } } into T;
```

Both rows are now held; `CheckCount` of the whole table answers 2 and `where B = 2` answers 1; `TestSearchable` compares `order by { B }` with `browse by { B }`.

**The block was confirmed to be a reproduction, not just a passing script.** With the `!key.IsSparse` condition taken back out and the solution rebuilt, `Name=Orders` failed on 1 of 1 run with `RuntimeException: Runtime error: Internal Index Error: "Duplicate key violation." (doc:Coverage.Scripts:Orders@268:0)` - line 268 being the second insert of the new block. The condition was then restored, rebuilt, and `Name=Orders|Name=Tables` passed.

### Tests added

| Test | What it verifies |
|---|---|
| `TestClusteredSparseKey` block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` | A key carrying both `DAE.IsSparse` and `DAE.IsClustered` takes the second row with a nil in the sparse column, counts it, and still answers a restriction by the other key and a `browse by` seek. Fails with the tree's `Duplicate key violation` without the fix (measured, above). |

No manifest change - `Orders` is already a `pass` entry.

### Test runs

Build: `dotnet build Dataphor.slnx` - 0 errors (203 warnings, all pre-existing).

`dotnet test tests/DAE.Server.Tests --filter "Name=Orders|Name=Tables|Name=KeyAffectingUpdate|Name=JoinKeyInference|Name=DeferredConstraintsWithKeys|Name=CreateTableFrom|Name=Browse|Name=DML|Name=Devices"` - 10 passed, 0 failed, 47 s. These are the coverage scripts the ticket measured, plus the `Tables` fixture; they are what covers key inference, the in-memory device and the scripts that declare keys and orders. No pre-existing failures surfaced.

Doc checks: `python tools/docs-size-check/check_size.py` - 65 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 0 errors.

## Known gaps, for the reviewer

- **The unenforced half is out of scope and still broken**, by design of the source ticket: `FindClusteringKey` can still name a key tagged `DAE.Enforced = "false"`, and such a table still refuses a second row with the tree's own error. The decision sits in `tickets/blocked/decide-what-an-unchecked-uniqueness-rule-promises`; the narrowed `NOTE:` in `NativeTable.cs` is what keeps it findable. Please do not re-file it.
- **The ordered-read arm was never measured, only read.** `Compiler.EnsureOrderUnique` completed a partial order with the clustering key, so an ordered read of such a table claimed a sequence that was not determined. The fix removes the cause, but no test pins the sequence the way `TestClusteredOrderNotUnique`'s cursor block pins the declared-order case. A reviewer who wants that arm covered would add a cursor block to `TestClusteredSparseKey`; it was left out because the two nil rows differ only in `B`, so the sequence the clustering key gives is the obvious one and the block would mostly restate `CheckCount`.
- **Only the in-memory device was exercised.** `FindClusteringKey` is read by SQL device reconciliation as well; whether a SQL device ever saw this shape was not investigated, and no shipped library declares either tag, so there is no existing data to go wrong.
- Regression breadth is review's: the run above is the targeted set. The diff touches the compiler's key inference and the in-memory device's remarks only, so the neighbouring ring is the rest of the `Orders`/key/device coverage scripts rather than the whole suite.

## Review findings from implement

- Nothing parked as a tripwire this ticket; the one conditional concern (the unenforced key) was already a filed decision, and its `NOTE:` is narrowed rather than added.
