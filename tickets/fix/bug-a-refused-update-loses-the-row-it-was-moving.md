description: When an in-memory table refuses an update because the new values collide with a row that is already there, the row being changed disappears instead of staying as it was. The refusal is reported, so an application that catches the error carries on over a table that has silently lost a row.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeRowTree.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Schema/Device.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json
difficulty: medium
repro: verified
----
## What happens

A table in the in-memory device carrying a uniqueness rule the server was told not to check - `key { A } tags { DAE.Enforced = "false" }` - holds two rows. An `update` moves one of them onto the other's value of `A`. The storage structure holding the rows refuses it, which is correct and is now reported as such (error 104241, from `ticket(implement): name-the-key-a-duplicate-row-breaks`). What is not correct is the state left behind: the row being moved is **gone**. Not moved, not left as it was - removed from the table.

Measured 2026-12-18 through an in-process engine with no database server, over `create table LossT in System.Temp { A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" } }` holding `(1, 10)` and `(2, 20)`. With the `update LossT set { A := 1 } where B = 20` in a `try ... except` of its own statement, so that the error is caught and the statement's own transaction commits, the table afterwards holds one row, `(1, 10)`. The row `(2, 20)` is not in it, and nothing says so beyond the refusal the application just swallowed.

Let the error out instead and the loss is still there, now with a second report on top of it: the enclosing transaction's rollback tries to undo the operations of the statement and fails with *Internal Index Error: "Key not found."*, raised out of `ServerProcess.InternalRollbackTransaction`, because the row it is compensating for is already gone.

This is not new with the error-message work - the same mutation happened when the refusal was the storage structure's own *Internal Index Error: "Duplicate key violation."* - but that work is what makes the refusal a message an application is invited to catch and continue from, which is the path on which the loss is worst.

## Where it comes from

`NativeRowTree.Update` (`src/engine/DAE/Runtime.Data/NativeRowTree.cs`, the four-argument overload) mutates before it can know the operation will succeed. Where the new key differs from the old one it removes the old entry first, and only then searches for the new key and raises `DuplicateKey` if it is already held. By the time anything learns the update cannot be done, the entry it was going to move no longer exists.

The device's undo log does not make up for it. `Schema.DeviceSession.UpdateRow` adds the compensating entry *after* `InternalUpdateRow` returns, so a throwing update logs nothing to undo, and the memory device's own transaction logging is all inside `#if USEMEMORYDEVICETRANSACTIONS`, which nothing defines. So there is no layer above the tree that restores the row, and the rollback that does run is the one that then reports *Key not found* for the row the tree already dropped.

There is a second arm at the layer above. `NativeTable.InternalUpdate` moves the entries of the non-clustered trees before the clustered one, so even a tree that refused without mutating would leave the trees ahead of it already moved and the table internally inconsistent. No shape met in this work reaches that - at most one tree of a table is keyed on exactly the columns of an unchecked key, every other tree being keyed on an order completed with the clustering key and so able to hold the two rows - but the operation is not atomic across trees and nothing says it has to be.

The insert path does **not** have this problem, and was measured not to: on `create table InsW in System.Temp { A : Integer, B : Integer, key { A } tags { DAE.Enforced = "false" }, order { B } tags { DAE.IsClustered = "true" } }`, where the refusing tree is not the first one written, the refused insert leaves the table with its one original row by every read of it - the row count, a browse by the clustered order, and a restriction by the key all agree.

An **enforced** key does not reach any of this: its key constraint refuses the statement first (error 104232, *The table EnfT already has a row with A (1).*) and the table is untouched, measured the same day on the same shape. So what reaches the tree is a table whose application promised uniqueness it is not keeping.

## What has to be true when this is done

A storage operation that fails leaves the structure as it found it. Concretely: a `NativeRowTree.Update` that raises `DuplicateKey` has changed nothing, and a `NativeTable.Update` that raises has left every one of the table's trees as it was, so the row is still there with its old values and the reported refusal is the whole of what happened.

Worth weighing as part of the fix rather than assumed: checking for the new key before removing the old entry costs a third search on every update that moves an entry to a different key, which is every update that changes a clustering key column. That is the ordinary path, not the failing one, so the cost is paid by correct statements. Whether to pay it there, or to restore the entry on the failing path instead, is the design question this ticket carries.

The reproduction belongs in `Orders.d4` beside the blocks that already pin this family: the refused update, then an assertion of what the table still holds. It is the half the current block does not reach - that block asserts the error code of a refused *insert*, and no test in the tree reads a table back after a refused update.
