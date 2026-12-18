description: A table can carry a uniqueness rule the server has been told not to check, because the application promises to keep the values unique itself. When the data breaks that promise anyway, the server refuses the row with an internal storage error that names nothing - not the table, not the rule, not the statement. It should say what it could not store and why.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/keys.md
difficulty: medium
----
Decided by the repository owner, 2026-12-18: a key tagged `DAE.Enforced = "false"` is a promise the server may rely on - "assume that the underlying uniqueness will be enforced, otherwise there is no point for the declaration". `docs/reference/tags.md` now says so, in the `Enforced` section. One consequence of that reading is this ticket: where the promise is broken, the server must **report** what it cannot store rather than answering from data that contradicts the declaration - and today it reports it as an internal error with no subject. The semantic half of the decision is `decide-what-an-unchecked-uniqueness-rule-promises`, which depends on this one.

## What happens now

Measured 2026-12-18 at `6b1c32d7` through `dataphor d4 run --in-process` over a copied library folder, with no database server:

```
create table S1 in System.Temp { A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } };
insert table { row { 1 A, 1 B } } into S1;   -- accepted
insert table { row { 1 A, 2 B } } into S1;   -- Runtime error: Internal Index Error: "Duplicate key violation."
```

The same with `DAE.IsClustered = "true"` added to that key and an ordinary `key { B }` beside it gives the same refusal. The message names no table, no column, no key and no statement; `Internal Index Error` reads as an engine fault rather than as the application breaking its own promise, which is what it is.

Why no better error exists today: the server compiles **no key constraint** for an unenforced key, so nothing above the storage is checking those columns. The only thing that refuses the row is the storage structure itself - `NativeRowTree.Insert` finds the key already present and raises `IndexException.Codes.DuplicateKey` (117105), whose message is the text above. A key the server *does* enforce never reaches that path: its constraint refuses the row first, naming the table and the key.

## Root cause, and the one site

`NativeTable` is the only thing between a row and the trees that refuse it, and it is the lowest layer that knows what the row was being stored *as*: it holds `TableVar` and each tree holds the `Schema.Order` it is keyed on. `NativeRowTree` itself knows neither, and should go on raising what it raises - it is a general structure with other callers.

So the catch belongs in `NativeTable`, at every place it performs a tree operation that can raise `DuplicateKey`:

- `IndexInsert` (`src/engine/DAE/Runtime.Data/NativeTable.cs:350`), reached from `InternalInsert` for the clustered tree and each non-clustered tree, and from `Reconcile` (line 795) when a tree is built for an access path the table has gained.
- the update path, `NativeTable.Update` (line 493): `NativeRowTree.Update` raises the same code from its own `FindKey` (`src/engine/DAE/Runtime.Data/NativeRowTree.cs:527`).

Confirm both by reading them; do not add a catch to a path that cannot raise it.

## What the message must say, and the one trap

`NativeTable` serves two different things, and a single message cannot address both:

- **A table variable with a name** - a base table in the in-memory device, an application-transaction table, a catalog table. Here the message names the table and the key's columns: *Row cannot be stored in table "Temp.S1" because another row already has the same values for key { A }. That key is declared `DAE.Enforced = "false"`, which promises that its values identify a row.* The last sentence is worth its length: it is the only thing that tells a reader this is their own declaration being broken rather than an engine fault.
- **A private buffer with no name** - what a sort, a browse, a union, an explode and a `copy` materialize into (`SortTableBase.InternalOpen` at `OrderTables.cs:205`, `UnionTable`, `ExplodeTable`, `TableValue`), each built as a `BaseTableVar` with columns and one order and **no keys**, so the clustered tree is keyed on the order alone. Naming a generated table there would be noise. The message instead names the order: *The rows cannot be kept in order { U asc } because two of them have the same values for its columns, so that order does not tell them apart.*

So: two new `RuntimeException` codes (104241 and 104242 are free - `ClassAttributeCannotBeDropped = 104240` is the highest today), chosen between by whether the table variable has a name. **Decide the test for "has a name" by reading what the buffer sites actually construct** rather than assuming: `new Schema.BaseTableVar(Program.Plan.GetNextObjectID(), tableType)` leaves the name to whatever that constructor defaults it to, and a catalog object with an empty name and one with a generated name need different tests. Whichever test you pick, a buffer must never report a name a user cannot find in their own schema.

Keep the `IndexException` as the inner exception of both, so the storage detail is still in `GetDetailedErrorDescription()` and nothing that reads error 117105 today stops seeing it.

Error codes are a compatibility surface: 117105 keeps its number and its text, and nothing renumbers. These are two additions.

## Edge cases & interactions

- **The clustered tree against a non-clustered tree.** Only the clustered tree of a table whose unenforced key is the clustering key refuses a duplicate; a non-clustered tree for an unenforced key is deliberately keyed on the *completed* order and tolerates duplicates, which is what makes the declaration useful (see the companion ticket). So a table with `key { A }, key { U } tags { DAE.Enforced = "false" }` accepts duplicate `U` values and refuses duplicate `A` values only if `{ A }` is unenforced too. Verify which tree raised before writing the key into the message - report the key of the tree that refused, not the table's first key. *Verified by: the coverage block below, which uses a table whose only key is the unenforced one.*
- **A sparse key.** K60 (`bug-a-clustering-key-may-be-one-two-rows-can-share`) fixed the shape where a *sparse* key became the clustering key, so the tree no longer refuses the nil rows a sparse key permits. The message must still be correct if some other route reaches a duplicate on a sparse key - do not word it as though `DAE.Enforced` were the only way to get here. *Verified by inspection: the message says which key and which columns, and mentions the tag only where the key carries it.*
- **A key with no metadata at all.** `Schema.Key.MetaData` is null for a key written without tags, and the message's last sentence must not be built from a null. *Verified by: an assertion-free read of the construction, plus the existing `TestClusteredKey` blocks in `Orders.d4`, whose keys carry no `DAE.Enforced` tag.*
- **`Reconcile` and `Truncate`.** `Reconcile` replays every row into a newly built tree, so one bad row surfaces there rather than at an insert, and the table variable *is* named. Check that the message reads sensibly for that path - it is the same sentence about a row that cannot be stored. *Verified by inspection.*
- **An application transaction's tables.** `ApplicationTransaction.cs:893` builds `NativeTable`s for a table map's table variable and its deleted-row twin; those are named, and the deleted twin's name is generated. If the twin can reach this path, check what it reports. *Verified by inspection.*
- **The catalog's own tables.** Every key of every catalog table in `src/engine/DAE/Schema/SystemCatalog.d4` is `DAE.Enforced = "False"`, and the catalog's store guarantees uniqueness, so none of them should ever reach this. If one did, the message naming `System.TableVars` and its key is exactly what a maintainer would want. *Verified by: the whole coverage suite, every case of which builds a catalog.*
- **The message is user-visible text and this repository is public.** No customer name, path or schema in it.

## Tests

One coverage block, in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, beside the existing unenforced-key blocks (they start at line 107). It is the reproduction of the defect at the lowest layer that shows it:

```
create table TestUnenforcedClusteringKey in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" } };
insert table { row { 1 A, 1 B } } into TestUnenforcedClusteringKey;
CheckErrorCode('insert table { row { 1 A, 2 B } } into TestUnenforcedClusteringKey;', <the new code>);
drop table TestUnenforcedClusteringKey;
```

`CheckErrorCode` (`tests/libraries/TestFramework.Coverage.Base/Documents/DiagnosticsLogic.d4:63`) asserts the code rather than the message, which is the project's idiom for an error, and it also fails if the code's resource string does not resolve - so it checks the new `.resx` entry is really there.

The **buffer** branch of the message has no reproduction at this commit: no statement reaches a private buffer whose order is not already total, because `Compiler.IsOrderUnique` counts an unenforced key as *not* telling two rows apart and so completes every such order. Implement the branch anyway - it is the other half of one `if` at one site - and say in the handoff that it is untested here; `decide-what-an-unchecked-uniqueness-rule-promises` makes it reachable and pins it.

Add nothing else. No test for the error codes being distinct, for the `.resx` entries, or for `NativeRowTree` still raising 117105 - the first two are what `CheckErrorCode` already checks and the third is unchanged code.

## Migration note

One entry on `docs/migration-notes/d4-language/keys.md`, which already owns three entries about `DAE.Enforced`. It is a changed error, which an application's `try ... except` can read: the `Look for` cell is `DAE.Enforced`, `Storage.Enforced` and the old message text. Say that error 117105 is still in the chain, so a caller matching on it is unaffected, and that the new codes are what a caller should match on from now. Run `python tools/docs-migration-notes/check_notes.py` afterwards, and `python tools/docs-size-check/check_size.py` - `keys.md` is one of the capped pages.

## TODO

- Read `NativeTable.IndexInsert`, `NativeTable.Update`, `NativeRowTree.Insert` and `NativeRowTree.Update`, and confirm which `NativeTable` methods can see `IndexException.Codes.DuplicateKey`.
- Read what each private-buffer site gives its `BaseTableVar` for a name, and settle the named/unnamed test on what they actually construct.
- Add two codes to `src/engine/DAE/Runtime/RuntimeException.cs` (104241, 104242) with their `.resx` strings; keep `IndexException` 117105 untouched and use it as the inner exception.
- Catch and report at the `NativeTable` sites. Preserve the file's tabs, CRLF and absent byte-order mark.
- Replace the `NOTE:` at `NativeTable.ClusteringKeyOrder` (`src/engine/DAE/Runtime.Data/NativeTable.cs:221`): it says what the tag promises "is a decision for a human, measured and filed as decide-what-an-unchecked-uniqueness-rule-promises". The decision is made - `FindClusteringKey` naming an unenforced key is *correct* under it, because such a key does identify a row, and the clustered tree refusing a duplicate is the promised report. State that, and cite `docs/reference/tags.md` rather than the ticket.
- Add the coverage block to `Orders.d4` and, if that script's `coverage-manifest.json` note mentions what the script covers, add a line to it.
- Add the migration-notes entry; run `check_notes.py` and `check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=TestSargabilityWithConversion|Name=Devices|Name=ScanTable"`. Name the filter in the handoff.
