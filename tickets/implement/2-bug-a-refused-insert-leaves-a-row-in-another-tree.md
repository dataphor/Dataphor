description: When an in-memory table refuses a new row because its values collide with a row already there, the refused row can still be left behind in one of the table's internal copies, so reading the table one way shows it and reading it another way does not.
prereq: bug-a-refused-update-loses-the-row-it-was-moving
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/NativeRowTree.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/tables-in-memory.md
difficulty: medium
repro: verified
----
## What is wrong

A table in the in-memory device keeps one tree per order it can be read in: a clustered one holding the rows themselves, and one more for each key and each declared order no earlier tree can be read in (`NativeTable.AccessPaths`). An insert puts the row into every one of them, one at a time, with nothing holding them together. Where a tree other than the first refuses the row, the trees written before it keep it - so the table holds a row it told the application it would not store, and which of the table's orders you read it in decides whether you see it.

Measured 2026-12-18 at `c1fd105a` through an in-process engine with no database server, over `create table T in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" }, order { B } tags { DAE.IsClustered = "true" } }` holding the one row `(1, 10)`. That declaration makes the clustered tree the one keyed on `{ B, A }` and leaves a non-clustered tree keyed on `{ A }` alone, so the clustered tree is written first and the tree that refuses is the second. Inserting `(1, 20)` is refused with error 104241, correctly - `A` already holds 1 and the application promised that `A` identifies a row - and afterwards `Count(T)` answers 1 and `order by { A }` gives `(1,10)`, while `order by { B, A }`, which the device serves from the clustered tree, gives `(1,10)(1,20)`. The refused row is in the table, reachable by one of its own orders.

The same declaration without the `DAE.IsClustered` tag does **not** show it: the clustered tree is then the one keyed on `{ A }`, so the tree that refuses is the first one written and nothing else has been touched. Measured the same day over `, order { B }` alone: the refused insert leaves `(1,10)` by every read of the table. Which tree refuses depends on the declaration, which is why ordering the writes is not a fix.

This is the insert half of `bug-a-refused-update-loses-the-row-it-was-moving`, which has the same root rule broken - **a storage operation that fails leaves the structure as it found it** - at the same two methods. It is a ticket of its own because the fix is a different shape: `NativeRowTree.Insert` already searches before it mutates, so the tree is atomic on its own and only the table is not.

An **enforced** key does not reach this: its key constraint refuses the statement before storage is asked, naming the table and the key. What reaches the trees is a table whose application promised uniqueness it is not keeping.

## The design to build

`NativeTable.InternalInsert` must know that every tree will accept the row before it puts the row into any of them. Two shapes do that; build the first.

**Find every insert point, then insert at each.** `NativeRowTree.Insert` is already a find followed by an insert at the position the find returned, and the two halves can be separated: nothing mutates a tree between its own find and its own insert, and the trees are independent of one another, so a search path found before the first insert is still valid when its turn comes. So `InternalInsert` builds each tree's key and data rows and finds each tree's insert point first, raising `DuplicateKeyError` for the first tree that already holds the key with nothing yet written, and then inserts into each tree at the position it found. This costs no extra descent of any tree - exactly the searches the current code makes, in a different order - which is why it is the one to build: insert is the device's hot path, and the catalog's own tables go through it.

It needs `NativeRowTree.InternalInsert` to be callable from the table. Add an overload rather than widening the existing one:

```csharp
/// <summary>Inserts the given key and data at a position a prior <see cref="FindKey"/> returned for them.</summary>
/// <remarks>
/// The two halves of <see cref="Insert(IValueManager, NativeRow, NativeRow)"/>, separated so that a caller holding several
/// trees can find every insert point before it writes to any of them - which is what makes an insert into a table atomic
/// across its trees. The search path must be one this tree returned for this key and nothing may have been written to this
/// tree since.
/// </remarks>
public void Insert(IValueManager manager, RowTreeSearchPath rowTreeSearchPath, int entryNumber, NativeRow key, NativeRow data)
```

and `Insert(manager, key, data)` becomes the find, the duplicate check and a call to it, so there is one insert path and not two.

In `NativeTable`, `IndexInsert` splits into the part that builds a tree's key and data rows from the source row and the part that writes them, with the rows and the search path held across the two passes. The ownership there is simpler than the update path's: `IndexInsert` sets `ValuesOwned = false` on both rows before filling them, so a row disposed on the refusal path disposes nothing the source row or another tree still references. Keep the clustered tree first, as it is today.

**The simpler fallback**, if the split proves hairier than it reads: keep `IndexInsert` as it is and precede the writes with a check pass that builds each tree's key, asks `tree.ContainsKey(manager, key)` - added by the ticket this one follows - and raises for the first tree that answers yes. It costs one extra descent per tree on every insert into a table that has more than one tree. Take this only with a measurement: time a bulk insert of at least 10,000 rows into a table with two or three trees, before and after, and record both numbers and the statements used. Run the pass only where `NonClusteredIndexes.Count > 0`; a single-tree table's insert is already atomic.

Either way the refusal keeps its inner exception: `DuplicateKeyError` takes the tree's own `IndexException` as the inner one so that error 117105 stays in the chain for a handler matching on it, which `docs/migration-notes/d4-language/keys.md` promises. A check that raises without one of its own in hand constructs it: `DuplicateKeyError(tree, new IndexException(IndexException.Codes.DuplicateKey))`.

## What has to be true when this is done

A `NativeTable.Insert` that raises has left every one of the table's trees as it was, so every order the table can be read in agrees about what it holds and the reported refusal is the whole of what happened. Together with the ticket this follows, that is both of the device's multi-tree write paths; `Delete` removes the same row from every tree and can only fail part-way through on a table that is already inconsistent, so it is not a third arm.

As there, this is statement atomicity for one table and not transaction isolation, which the memory device still has none of (`debt-memory-device-transaction-isolation`).

## The reproduction

One block in `Orders.d4`, beside the blocks the preceding ticket adds. Run at `c1fd105a`, where it fails on the ordered read with *TestUnenforcedInsertTrees order by { B, A } gave (1,10)(1,20), not (1,10).*; the `CheckErrorCode` and the `CheckCount` before it pass there, which is the point - the count and the refusal both look right and the table is still wrong.

```d4
create table TestUnenforcedInsertTrees in System.Temp { A : Byte, B : Byte, key { A } tags { DAE.Enforced = "false" }, order { B } tags { DAE.IsClustered = "true" } };

insert table { row { 1 A, 10 B } } into TestUnenforcedInsertTrees;
CheckErrorCode('insert table { row { 1 A, 20 B } } into TestUnenforcedInsertTrees;', 104241);
CheckCount('TestUnenforcedInsertTrees', 1);
begin
	var LRows : String := '';
	var LCursor : cursor(typeof(TestUnenforcedInsertTrees)) := cursor(TestUnenforcedInsertTrees order by { B, A });
	try
		while LCursor.Next() do
			LRows := LRows + '(' + LCursor.Select().A.ToString() + ',' + LCursor.Select().B.ToString() + ')';
	finally
		LCursor.Close();
	end;
	if LRows <> '(1,10)' then
		raise Error('TestUnenforcedInsertTrees order by { B, A } gave ' + LRows + ', not (1,10).');
end;

drop table TestUnenforcedInsertTrees;
```

One block and not two: the shape without the `DAE.IsClustered` tag passes at `c1fd105a` and would pin nothing this does not. It is worth one sentence of comment in the block saying that the tag is what puts the refusing tree second, so that a later reader does not simplify the declaration and quietly stop testing anything.

## How to measure this by hand

```
cp -r artifacts/layout/debug/Libraries <scratch>/Libraries
DATAPHOR_INSTANCE_DIRECTORY=<scratch>/instance artifacts/layout/debug/bin/dataphor.exe d4 run \
  --in-process --instance repro --library-directory <scratch>/Libraries \
  --instance-directory <scratch>/instance <script>.d4
```

Register `Frontend`, `TestFramework` and `TestFramework.Coverage.Base` into the instance once and open the block with `SetLibrary('TestFramework.Coverage.Base')` to reach `CheckErrorCode` and `CheckCount`. `create`d objects persist in the instance directory, so a second run of the same script needs a fresh table name.

## TODO

- Split `NativeRowTree.Insert` into the find and the insert-at-position halves as described, keeping one insert path, and document on the new overload what the caller must guarantee.
- Make `NativeTable.InternalInsert` find every tree's insert point before writing to any tree, raising for the first tree that already holds the key, with the clustered tree still written first. Fall back to the check pass only with the measurement named above.
- Add a `NOTE:` at the site saying that the trees are held together against the duplicate-key refusal only, and that an insert failing part-way through for another reason - a key's sort operator raising from D4, memory exhaustion - is not covered. That is the same tripwire the preceding ticket records on the update path; if that `NOTE:` already says it for the class rather than for one method, point at it rather than repeating it.
- Add the block to `Orders.d4` and extend that script's note in `tests/DAE.Server.Tests/coverage-manifest.json` with this ticket's slug and what the block pins.
- Extend the migration-note entry the preceding ticket adds to `docs/migration-notes/d4-language/tables-in-memory.md` - or add a second entry beside it - to say that a refused insert now leaves the table as it was, with the measurement above. Then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Extend the known-defects row the preceding ticket adds in `docs/modernization-plan/known-defects.md` with the insert arm, rather than taking a row of its own: it is the same defect at the same site.
- Build and run the targeted tests: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=RowInsert|Name=Tables|Name=DML|Name=MaximumRowCount|Name=SystemCatalog" --logger "console;verbosity=normal"`. `Name=Orders|Name=KeyAffectingUpdate|Name=TestSargabilityWithConversion` took 17 s together at `c1fd105a`, so this set should be a few minutes. `SystemCatalog` is in the set because every catalog table is a multi-tree table in this device and goes through the path being changed. Name the filter used in the handoff. Do not run a whole test project or a part command; the wider run is review's.
