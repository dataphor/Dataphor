description: Adding a uniqueness rule that the server is told not to check to an existing table or view always failed with an internal error, and left the rule in the definition. It now works, and rolling the transaction back removes the rule.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
----
# Attach a key that has no constraint

An *unchecked key* is one tagged `DAE.Enforced = "false"`. The engine compiles no constraint for it, so `Schema.Key.Constraint` is nil.

## What changed

`CatalogDeviceSession.AttachKey` now returns after adding the key to `tableVar.Keys` when the key has no constraint. It used to dereference the missing constraint after the key was already in the table variable and before `CreateKey` recorded the undo instruction. `DetachKey` needed no change, because `SafeRemove` ignores nil.

## Tests added, all in the coverage script `Orders`

- `TestAlterCreateUncheckedKey`: creates an unchecked key on a table that holds rows, then restricts by it and reads in its order. This is the reproduction: without the correction the script fails at its `alter table` with *A nil was encountered where a value was expected*.
- `TestAlterCreateUncheckedKeyRolledBack`: creates one over two rows that share a value, rolls back, then creates the same key checked and expects 104150 (the rows break it). If the key were still there the statement would answer *Duplicate object name "key { B }"* instead, which was confirmed with a separate script.
- `TestAlterCreateUncheckedClusteredKey`: creates one tagged `DAE.IsClustered` over rows that tie, expects 104241, rolls back, and finds both rows.

The last two were not run separately against the uncorrected engine: the script stops at the first. The fix stage measured both failures by hand.

## Run in this stage (Debug)

- `Name=Orders|Name=Tables|Name=Transaction.RolledBackDrop`: 3 passed. `Orders` was run again after the manifest note was extended.
- `FullyQualifiedName~AlteredKeyEnforcementTest`: 7 passed.
- `dotnet build Dataphor.slnx`: no errors. `check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py`: no findings.

## Not covered by a test

- `alter view`, a key created on a SQL Server table, and the recorded dependencies after a restart. The fix stage measured all three by hand on 2026-12-25 with the same one-line change, and they worked.
- Rolling back the drop of an unchecked key. Its result was already right; the only symptom was an error in the server log, which no script can see.
- PostgreSQL was not measured. The migration note claims the loss of the transaction only for SQL Server.

## Documents

K88 in `known-defects.md`, and a new last entry in `docs/migration-notes/d4-language/keys.md` with its line in `pages.tsv`.

## Related, not part of this

A refused `alter table` whose error is caught and whose transaction commits keeps part of the change. That is an accepted tradeoff, recorded at `AlterTableNode.InternalExecute`; `feat-a-failed-alter-table-undoes-its-own-changes` is the alternative.
