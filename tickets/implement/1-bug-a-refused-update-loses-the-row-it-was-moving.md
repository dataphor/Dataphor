description: When an in-memory table refuses an update because the new values collide with a row that is already there, the row being changed disappears instead of staying as it was. Make a refused update leave the table exactly as it found it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeRowTree.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md, docs/architecture/devices/the-memory-device.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
----
## What is wrong

A table in the in-memory device carrying a uniqueness rule the server was told not to check - `key { A } tags { DAE.Enforced = "false" }` - holds two rows. An `update` moves one of them onto the other's value of `A`. The storage structure holding the rows refuses it, which is correct and is reported as error 104241. What is not correct is the state left behind: the row being moved is **gone** - not moved, not left as it was, removed from the table.

Three shapes were measured on 2026-12-18 at `c1fd105a`, each through an in-process engine with no database server (`dataphor d4 run --in-process`), each over two rows `(1, 10)` and `(2, 20)` and the statement `update <T> set { A := 1 } where B = 20` caught in a `try ... except` of its own.

**One tree.** `create table T in System.Temp { A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }`. Before the update the table holds two rows; the update is refused with 104241; afterwards the table holds **one** row, `(1, 10)`. The row `(2, 20)` is not in it, and nothing says so beyond the refusal the application just swallowed.

**A declared order beside it.** The same table with `, order { B }`, which gives the table a second tree keyed on `{ B, A }` besides the clustered one keyed on `{ A }`. The refusal is the same, and now the two trees disagree about what the table holds: reading in the clustered order gives `(1,10)`, and reading `order by { B, A }` - which the device serves from the second tree, `DeviceSupported="True"` on that plan's order node - gives `(1,10)(2,20)` where the second tree was moved before the clustered one refused. Measured: `(1,10)(1,20)`. The row `(1,20)` was never in the table and is not in it now; it is what the moved entry of one tree and the surviving entry of the other read as together.

**A clustering order.** The same table with `, order { B } tags { DAE.IsClustered = "true" }`, which makes the clustered tree the one keyed on `{ B, A }` and leaves a non-clustered tree keyed on `{ A }` alone - so the tree that refuses is the first one written rather than the last. The refusal is the same, and the loss lands in the other tree: `order by { A }` gives `(1,10)`, `order by { B, A }` gives `(1,10)(2,20)`, and `Count(T where A = 2)` answers 0 for a row the clustered tree still holds. This shape is why the fix cannot be "update the clustered tree first": which tree refuses depends on the declaration, and both orders happen.

Let the error out of the statement instead of catching it and the loss is still there, now with a second report on top of it: the enclosing transaction's rollback tries to undo the operations of the statement and fails with *Internal Index Error: "Key not found."*, raised out of `ServerProcess.InternalRollbackTransaction`, because the row it is compensating for is already gone. That second report is a consequence of the first and should disappear with it.

None of this is new with the error-message work - the same mutation happened when the refusal was the storage structure's own *Internal Index Error: "Duplicate key violation."* - but that work is what makes the refusal a message an application is invited to catch and continue from, which is the path on which the loss is worst.

An **enforced** key does not reach any of this: its key constraint refuses the statement first (error 104232, *The table T already has a row with A (1).*) and the table is untouched, measured the same day on the same shape. So what reaches the tree is a table whose application promised uniqueness it is not keeping.

## Where it comes from

Two sites, one rule broken at each: **a storage operation that fails leaves the structure as it found it.**

`NativeRowTree.Update` (the four-argument override) mutates before it can know the operation will succeed. Where the new key differs from the old one it removes the old entry first, and only then searches for the new key and raises `DuplicateKey` if it is already held. By the time anything learns the update cannot be done, the entry it was going to move no longer exists. `NativeRowTree.Insert` beside it does it the other way round - it searches first and inserts only on a miss - which is the shape to copy.

`NativeTable.InternalUpdate` applies the trees one at a time with nothing holding them together, so even a tree that refused without mutating would leave the trees applied before it already moved. It walks the non-clustered trees first and the clustered tree last, which is the second and third shapes above.

The device's undo log does not make up for either. `Schema.DeviceSession.UpdateRow` adds the compensating entry *after* `InternalUpdateRow` returns, so a throwing update logs nothing to undo - which is right if the operation is atomic and is the reason the fix belongs in storage rather than in the log - and the memory device's own transaction logging is all inside `#if USEMEMORYDEVICETRANSACTIONS`, which nothing defines. So there is no layer above the trees that restores the row, and the rollback that does run is the one that then reports *Key not found* for the row the tree already dropped.

## The design to build

Decided here rather than left open: **check before mutating**, at both sites. The alternative - mutate and restore the entry on the failing path - was weighed and rejected: in the branch where the caller supplies new data, `InternalDelete` has already disposed the old data by the time anything could restore it, so the restoring path would have to rebuild values it no longer holds, and it is code that runs only in the rare case and is therefore the code most likely to be wrong.

**In `NativeRowTree`**, add a method that answers whether the tree holds a key, in the shape `NativeTable.InternalHasRow` already uses against the clustered index:

```csharp
/// <summary>Whether the tree holds an entry for the given key.</summary>
public bool ContainsKey(IValueManager manager, NativeRow key)
{
    using (RowTreeSearchPath rowTreeSearchPath = new RowTreeSearchPath())
    {
        int entryNumber;
        return FindKey(manager, KeyRowType, key, rowTreeSearchPath, out entryNumber);
    }
}
```

and in `Update`, inside the branch where the keys differ, search for the new key *before* anything is removed:

```csharp
if (ContainsKey(manager, newKey))
    throw new IndexException(IndexException.Codes.DuplicateKey);
```

Nesting a second search path inside the outer one is safe: `RowTreeNode` takes a lock only under `#if LOCKROWTREE`, which nothing defines.

That is one extra descent of the tree on every update that moves an entry to a different key - the update already makes two, one for the old key and one for the new - and it is paid by correct statements as well as refused ones. It buys the invariant for every caller of the tree, which is why it goes here rather than only in the table.

**In `NativeTable.InternalUpdate`**, add a check pass that runs before any tree is touched and raises for the first tree that already holds the new key. It needs only the keys, not the data, so it is much smaller than the pass that applies:

- run it from inside the existing `using (searchPath)` region, after `oldClusteredKey` and `oldClusteredData` are built and before the non-clustered loop, so it costs no extra descent for the old side;
- for each non-clustered tree where `GetIsIndexAffected(tree.KeyRowType, newRow)` - the trees whose key changes - build `oldIndexKey` and `newIndexKey` exactly as the loop below does and raise `DuplicateKeyError(tree, new IndexException(IndexException.Codes.DuplicateKey))` where `tree.ContainsKey(manager, newIndexKey)` and the two keys differ;
- then the same for `ClusteredIndex` where `isClusteredIndexKeyAffected`;
- run the pass only where at least one non-clustered tree will be mutated. Where none will be, the clustered tree's own check is already the table's atomicity and the pass would be a second descent for nothing. "Will be mutated" is wider than "key changes": a non-clustered tree whose data changes but whose key does not is still moved, and its data is the clustered key, so a clustered refusal after it leaves that tree pointing at a key the clustered tree no longer holds.

Three things to get right, each of which the current code already settles - preserve it rather than reinvent it:

- **The clustered tree is applied last, and must stay last.** `GetIndexData` copies native values by reference out of `oldClusteredKey` and `oldClusteredData`, and `oldClusteredData` wraps the clustered tree's own entry, so a key or data row built for another tree can reference values that the clustered tree's update disposes. Applying the clustered tree first would leave those references dangling.
- **The check pass disposes the rows it builds and hands none of them to a tree**, which is exactly what the existing `finally` blocks already do on the path where `IndexUpdate` throws. So it introduces no new question about `Row.ValuesOwned`; copy the existing `try`/`finally` shape.
- **The refusal keeps its inner exception.** `DuplicateKeyError` takes the tree's own `IndexException` as the inner one so that error 117105 stays in the chain for a handler that matches on it, which `docs/migration-notes/d4-language/keys.md` promises. The check pass has no exception to wrap, so construct one, as the snippet above does.

## What has to be true when this is done

A `NativeRowTree.Update` that raises `DuplicateKey` has changed nothing, and a `NativeTable.Update` that raises has left every one of the table's trees as it was - so the row is still there with its old values, every order the table can be read in agrees about what it holds, and the reported refusal is the whole of what happened. The rollback that follows an uncaught refusal compensates only the operations that succeeded and no longer reports *Key not found*.

This is statement atomicity for one table, not transaction isolation: the memory device still has none, which is `debt-memory-device-transaction-isolation`, and nothing here changes that.

The insert path has the same cross-tree arm, measured the same day, and is `bug-a-refused-insert-leaves-a-row-in-another-tree`, which follows this ticket and builds on the `ContainsKey` added here.

## The reproduction

Three blocks in `Orders.d4`, beside the blocks that already pin this family (after `TestUnenforcedSessionKey`, which is the last of the 104241 group). Each was run at `c1fd105a` through the registered coverage library and each fails there; the failure each one gives is noted so that a build which does not fail that way is reporting something else.

```d4
create table TestUnenforcedUpdateRefused in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" } };

insert table { row { 1 A, 10 B }, row { 2 A, 20 B } } into TestUnenforcedUpdateRefused;
CheckErrorCode('update TestUnenforcedUpdateRefused set { A := 1 } where B = 20;', 104241);
CheckCount('TestUnenforcedUpdateRefused', 2);
CheckCount('TestUnenforcedUpdateRefused where A = 2', 1);

drop table TestUnenforcedUpdateRefused;
```

fails at `c1fd105a` on the first `CheckCount` with *TestUnenforcedUpdateRefused failed.*

```d4
create table TestUnenforcedUpdateTrees in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" }, order { B } };

insert table { row { 1 A, 10 B }, row { 2 A, 20 B } } into TestUnenforcedUpdateTrees;
CheckErrorCode('update TestUnenforcedUpdateTrees set { A := 1 } where B = 20;', 104241);
begin
	var LRows : String := '';
	var LCursor : cursor(typeof(TestUnenforcedUpdateTrees)) := cursor(TestUnenforcedUpdateTrees order by { B, A });
	try
		while LCursor.Next() do
			LRows := LRows + '(' + LCursor.Select().A.ToString() + ',' + LCursor.Select().B.ToString() + ')';
	finally
		LCursor.Close();
	end;
	if LRows <> '(1,10)(2,20)' then
		raise Error('TestUnenforcedUpdateTrees order by { B, A } gave ' + LRows + ', not (1,10)(2,20).');
end;

drop table TestUnenforcedUpdateTrees;
```

fails at `c1fd105a` with *TestUnenforcedUpdateTrees order by { B, A } gave (1,10)(1,20), not (1,10)(2,20).*

```d4
create table TestUnenforcedUpdateClustered in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" }, order { B } tags { DAE.IsClustered = "true" } };

insert table { row { 1 A, 10 B }, row { 2 A, 20 B } } into TestUnenforcedUpdateClustered;
CheckErrorCode('update TestUnenforcedUpdateClustered set { A := 1 } where B = 20;', 104241);
CheckCount('TestUnenforcedUpdateClustered where A = 2', 1);
begin
	var LRows : String := '';
	var LCursor : cursor(typeof(TestUnenforcedUpdateClustered)) := cursor(TestUnenforcedUpdateClustered order by { B, A });
	try
		while LCursor.Next() do
			LRows := LRows + '(' + LCursor.Select().A.ToString() + ',' + LCursor.Select().B.ToString() + ')';
	finally
		LCursor.Close();
	end;
	if LRows <> '(1,10)(2,20)' then
		raise Error('TestUnenforcedUpdateClustered order by { B, A } gave ' + LRows + ', not (1,10)(2,20).');
end;

drop table TestUnenforcedUpdateClustered;
```

fails at `c1fd105a` on the `CheckCount` with *TestUnenforcedUpdateClustered where A = 2 failed.*, the clustered read beside it being the control that the tree which did not refuse kept both rows.

The three are not one test written three ways. The first is the loss itself; the second is the cross-tree arm, which the first cannot show because that table has one tree; the third is the shape in which the refusing tree is not the clustered one, which is what rules out "apply the clustered tree first" as a fix and so is the block that would catch a future change that tried it. Each is written in the style of the blocks above it: the error code is asserted rather than the message, and the ordered read is spelled out as a cursor loop because `Count`'s argument grammar does not accept an `order by` clause.

A reader's run that is not a test: the rollback half cannot be asserted from a coverage script, the rollback report being written to the server log and the console rather than raised. Confirm it by hand with the command under *How to measure this by hand* below, letting the error out instead of catching it, and say in the handoff what came back.

## How to measure this by hand

```
cp -r artifacts/layout/debug/Libraries <scratch>/Libraries
DATAPHOR_INSTANCE_DIRECTORY=<scratch>/instance artifacts/layout/debug/bin/dataphor.exe d4 run \
  --in-process --instance repro --library-directory <scratch>/Libraries \
  --instance-directory <scratch>/instance <script>.d4
```

Write the measurement as one `begin ... end` statement ending in `raise Error(...)`, which is how a value is read out of `d4 run`; `create`d objects persist in the instance directory, so a second run of the same script needs a fresh name. To run the coverage blocks above through their helper operators instead, register `Frontend`, `TestFramework` and `TestFramework.Coverage.Base` into the instance once and open the block with `SetLibrary('TestFramework.Coverage.Base')`.

## TODO

- Add `ContainsKey` to `NativeRowTree` and make `NativeRowTree.Update` search for the new key before removing the old entry, with a comment at the site saying why the order matters (a reader who reverses it for the saved descent must be told what it costs).
- Add the check pass to `NativeTable.InternalUpdate` as described above, keeping the clustered tree last and the existing row-ownership shape.
- Replace the `NOTE:` above `NativeTable.IndexUpdate` - which names this ticket and says the refusal arrives after the entry has gone - with what is true afterwards. Leave a `NOTE:` in its place for what is still not guaranteed: the trees are held together against the duplicate-key refusal only, and an operation that fails for another reason part-way through (a key's sort operator raising from D4, memory exhaustion) still leaves the trees as it found them in no sense at all. That is a tripwire, not a ticket - it is conditional on a library declaring a D4 sort that can raise - so it belongs at the site and in the review findings, not in `backlog/`.
- Add the three blocks to `Orders.d4` and extend that script's note in `tests/DAE.Server.Tests/coverage-manifest.json` with this ticket's slug and what the blocks pin, in the style of the slugs already named there.
- Add the migration-note entry to `docs/migration-notes/d4-language/tables-in-memory.md` - the page that owns what a table in the in-memory device does, where `keys.md` owns the declaration that reaches it; cross-refer the 104241 entry on `keys.md` rather than restating it. The entry says what an application sees: a statement refused with 104241 now leaves the table as it was, where it used to remove the row it was moving and could leave two reads of the same table disagreeing; and the rollback error that followed an uncaught refusal is gone. Quote the measurements above. Note in the entry that a custom device or other C# extension calling `NativeTable.Update` or `NativeRowTree.Update` sees the same change, with the `Look for` cell naming `DAE.Enforced`, `104241`, `Key not found` and `NativeTable`. Then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Add a row to `docs/modernization-plan/known-defects.md` for this defect, taking the next free `K` number (K62 is the last at `c1fd105a`; re-read before writing, the register being appended by other tickets), with the measurements and `fixed` against this ticket.
- Add at most a sentence or two to *Reading and writing a table* in `docs/architecture/devices/the-memory-device.md` stating the invariant the fix establishes - a write the storage refuses changes nothing, in any of the table's trees - and the one it does not (above). That page measured 1,409 words of its 1,500 cap at `c1fd105a`, so measure with `python tools/docs-size-check/check_size.py` after writing and, if it goes over, move text onto a new page under `docs/architecture/devices/` rather than raising the cap, adding it to the index in `docs/architecture/devices.md` that promises to list every page.
- Build and run the targeted tests: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=KeyAffectingUpdate|Name=TestSargabilityWithConversion|Name=DeferredConstraintsWithKeys|Name=Tables|Name=DML" --logger "console;verbosity=normal"`. The first three took 17 s together at `c1fd105a`. `KeyAffectingUpdate` is the existing characterization of an update that moves every row of a table onto a key another row currently holds, and `TestSargabilityWithConversion` is the 2009 script whose body swaps two rows' values for an unenforced key inside one transaction with a deferred transition constraint - the pattern the non-unique index for such a key exists for, recorded as an accepted tradeoff at `NativeTable.AccessPaths` - so both are the tests most likely to notice a check that refuses too early. Name the filter used in the handoff. Do not run a whole test project or a part command; the wider run is review's.
- Report in the handoff what the by-hand run gave for the uncaught refusal, with the statements used.
