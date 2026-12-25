description: Adding a uniqueness rule that the server is told not to check to an existing table or view always fails with an internal error. The rule is left in the definition anyway, and rolling the transaction back does not take it out.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/AlteredKeyEnforcementTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
----
# Attach a key that has no constraint

An *unchecked key* is one tagged `DAE.Enforced = "false"`. The engine compiles no constraint for it, so `Schema.Key.Constraint` is nil.

## Cause

Confirmed by a stack trace: a `NullReferenceException` in `CatalogDeviceSession.AttachKey`. The method adds the key to `tableVar.Keys` and then looks up and adds `key.Constraint` in three constraint lists without checking it for nil. The code was the same in 3.1.

Three things follow from that one line:

- `alter table` and `alter view` with `create key ... tags { DAE.Enforced = "false" }` always fail.
- The key stays, because it was added before the failure, and `CreateKey` logs its undo instruction only after `AttachKey` returns.
- `DetachKeyInstruction.Undo` calls `AttachKey`, so rolling back the drop of an unchecked key fails there too. The ticket expected that rollback to fail visibly. It does not: `InternalRollbackTransaction` logs an undo error and carries on, and the key had already been put back. The result is right, and the only trace is an error in the server log.

`DetachKey` needs no change: `SafeRemove` ignores nil.

## Correction

In `AttachKey`, after `tableVar.Keys.Add(key)`, return if `key.Constraint` is nil. Add a short comment saying that an unchecked key has none.

## Measured 2026-12-25

`dataphor d4 run --in-process`, Debug. "Corrected" is the engine with only that change, built outside the tree. Tables are `{ A : Byte, B : Byte, key { A } }` in `System.Temp` with two rows, unless stated.

| Case | Before | Corrected |
|---|---|---|
| create unchecked `key { B }` in a transaction, roll back, `Script` | error; key still there | no error; key gone |
| create it, error caught, then `Count(W2 where B = 5)` | error 104199, *keeps no access path that can be read in order { B asc include nil, A asc }* | 2, after a second row with that `B` was accepted |
| create it where two rows share a `B` | internal error | accepted, as inserting them into a table declared that way is |
| then `drop key { A }` | 104241 | 104241 |
| two rows sharing a `B`, create it with `DAE.IsClustered = "true"` too, error caught, roll back | **the rollback itself fails** with 104241 and ends the script | 104241 from the statement; the rollback works, both rows and the original definition are back |
| `drop key { A }, create key { B }` (unchecked) in one statement, empty table; then switch the check on | internal error | works; a duplicate `B` is then refused with 104232 |
| drop a declared unchecked key, roll back | key back, error in the log | key back |
| switch a checked key's check off, drop the key, roll back | key back and checked | the same |
| `alter view V { create key { B, A } tags { DAE.Enforced = "false" } }` | internal error; key stays | works |
| recorded dependencies against a table declared that way, plain and with `DAE.IsClustered`; read after a restart | not run | the same in both directions; reads |
| SQL Server 2016 LocalDB, rows that fit | *A nil was encountered where a value was expected* | works |
| the same, two rows sharing a `B` | the same error | the database refuses its unique index, and the transaction is lost |

The last row is expected. A SQL device builds a unique index for an unchecked key, and SQL Server loses the transaction when it refuses one.

With the corrected engine swapped into a copy of the test binaries, these passed: scripts `Orders`, `Tables`, `Transaction.RolledBackDrop`, `ScanTable`, and all 7 cases of `AlteredKeyEnforcementTest`.

## Related, not part of this

A refused `alter table` whose error is caught and whose transaction commits keeps part of the change. That is an accepted tradeoff, recorded at `AlterTableNode.InternalExecute`; `feat-a-failed-alter-table-undoes-its-own-changes` is the alternative.

## TODO

- Make the correction in `CatalogDeviceSession.cs` (CRLF, byte-order mark).
- Add blocks to `Orders.d4`, beside the other alterations and rolled-back alterations: create an unchecked key, then read by it and in its order; create one and roll back, checking that the key is gone (a table with `B` values that tie and a later checked `create key { B }` being refused, or the text of `Script`); create a clustered one over rows that tie, expecting 104241, then roll back and count. Extend the script's note in `coverage-manifest.json`. Add no case to `AlteredKeyEnforcementTest`: nothing is compiled for such a key, and the dependencies were measured the same.
- Confirm the first new block fails without the correction.
- Add the next free K number to `known-defects.md` (K88 on 2026-12-25), and an entry to `docs/migration-notes/d4-language/keys.md` (3,002 words, limit 4,000) with its line in `pages.tsv`.
- Build `Dataphor.slnx`. Run `Name=Orders|Name=Tables|Name=Transaction.RolledBackDrop` and `FullyQualifiedName~AlteredKeyEnforcementTest`, side by side. Run `check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py`.
