description: Updating or deleting a row in a SQL Server or PostgreSQL table does nothing, and reports no error, when one of the row's key columns has no value; reading a large value from such a row fails.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md, AGENTS.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A SQL device cannot find a row again when its key has a nil in it

A key column may be nilable, and D4 treats a nil there as one more value. The SQL devices find a row again with `column = @P` for each column of the clustering key, and pass a null parameter where the row has no value. In SQL nothing equals null, so the condition is never true.

This is more common than it looks. A table adopted from a database that declares no unique index is given a key of *all* its columns, so any row with a null anywhere in it is affected.

## The three places

All in `libraries/SQLDevice/Source/SQLDevice.cs`, and nowhere else in the devices:

- `SQLDeviceSession.InternalUpdateRow`: the row's old key.
- `SQLDeviceSession.InternalDeleteRow`.
- `SQLTable.GetDeferredStatement`: the second query that fetches a `Storage.Deferred` column (`text` and `bytea` on PostgreSQL; `text`, `ntext` and `image` on SQL Server). This one does report an error: *Unable to open deferred read stream for column "D"*.

Two places were checked and are right already. The concurrency check and the re-read before a change go through `TableNode.CompileSelectNode`, whose condition has an arm for nil. `SQLDeviceCursor.EnsureRestrictedWhereClause`, which restarts a cursor, has one too.

## The correction

Decide per row, not per column. Where the key value is present, keep today's `column = @P` and its parameter. Where it is absent, write `column is null` (`new UnaryExpression("iIsNull", ...)`) and add no parameter.

- A row whose key has every value gets the statement it gets today, so index use does not change.
- Leaving the parameter out matters: the statement does not name it. The names of the others (`P{index}`) can keep their gaps.
- In `GetDeferredStatement` it also avoids `scalarType.ToLiteral(Manager, key[index])` over an absent value, which runs when `UseParametersForCursors` is off.
- A sparse key (one that ignores nils) is never the clustering key (`Compiler.FindClusteringKey`), so `is null` addresses one row of the table variable.

One small shared helper that adds the condition, and the parameter where there is one, would serve all three places.

## Measured

2026-12-25, `dataphor d4 run --in-process`, SQL Server 2016 LocalDB and PostgreSQL 16, with and without a trial of this correction. The two servers gave the same answers throughout. Without it, every line below left the rows with a nil unchanged; with it, every line matched `System.Temp`.

- Update and delete, of one row and of all rows, over `key { A, B }` with `B` nilable.
- An update that gives the key column a value, and one that takes it away. The second failed before with *already has a row with A (1) and B (<no value>)*, because the delete ahead of it had done nothing.
- Keys of one nilable `String`, and of a nilable `Guid`, `Boolean` and `DateTime` together, two of them nil at once.
- An update through a rename and a restriction.
- `Update` and `Delete` on a cursor, at the default, `browse` and `isolated` isolation.
- A row that also has a deferred column: update, delete, and `Length(D)` over a deferred `Binary`.
- An adopted table with no unique index, holding rows with a null and one duplicated row.

## Related tickets, not part of this one

- `bug-an-application-transaction-leaves-out-rows-whose-key-has-a-nil`: the engine's half, which form edits go through.
- `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key`: PostgreSQL lets several rows share a null in a unique index. After this correction a change to one of them changes them all.
- `bug-a-deferred-text-column-cannot-be-read-by-the-engine`: reading a deferred *text* value in D4 fails whatever the key holds. Use a `Binary` column to test the deferred read here.
- Whether a statement by key that changes no row should be an error stays a separate question. It would change what happens when another session has deleted the row.

## TODO

- Correct the three places.
- Add one shared probe for the two live fixtures, on the pattern of `DeviceSequenceProbe`: run each change over a device table and over a `System.Temp` copy and compare the rows. Cover an update, a delete, giving and taking away the key value, two nils at once, a cursor update, and `Length` of a deferred `Binary`. Add one `[Test]` to `LiveDeviceTest` and one to `LivePGSQLDeviceTest`.
- See the new cases fail without the correction.
- Run both live fixtures' new cases, plus `ABrowseOverADeviceSequenceKeepsOneSequence`, `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` and `TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn`, by `--filter`. Set `DATAPHOR_TEST_MSSQL` to LocalDB. For PostgreSQL, a throwaway cluster from the installed PostgreSQL 16 binaries works; Docker does not answer on this machine.
- Add the next free K row to `known-defects.md` (K81 on 2026-12-25).
- Add a migration note. An application will notice: changes that were silently lost now happen. `devices-and-connections.md` was at 3,775 of its 4,000 words and `operators-pushed-into-a-device.md` at 4,000, so keep it short or use a child page with room, such as `the-key-an-adopted-table-gets.md` (2,696). Run `check_notes.py` and `check_size.py`.
- Update the case counts of the two live fixtures in the root `AGENTS.md`.
