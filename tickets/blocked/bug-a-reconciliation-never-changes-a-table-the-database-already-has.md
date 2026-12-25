description: Dataphor's guide says that asking it to bring a database into step with its own definitions updates the tables that are already there. It does not, and it does not say so. The owner needs to say whether it should.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Schema/Device.cs, libraries/SQLDevice/Source/SQLDevice.cs, docs/developers-guide/storage-integration-architecture.md
repro: verified
severity: wrong-result
likelihood: unusual
needs: decision
question: Should `Reconcile` change a table that is already in the database, when Dataphor's definition is the master copy?
options:
  - A: No. Keep what 3.1 did, correct the guide, and log a warning when a table differs. → implement
  - B: Yes, but only add missing columns, keys and orders, and never drop anything. → plan
  - C: Yes, in full, dropping columns and indexes that Dataphor's definition does not have. → plan
recommend: A — 3.1 never did it, and the operator `DeviceReconciliationScript` already gives the statements to review and run.
if-nothing: `Reconcile` goes on leaving such tables as they are without saying so, and the guide stays wrong.
reversible: yes — it is a paragraph of the guide and a log line.
confidence: high
checked: 2026-12-25
----
Blocked: the specification contradicts itself. The Developer's Guide says one thing and 3.1 did another. Choosing A, B or C unblocks it.

# `Reconcile` leaves an existing table in the database as it is

## What happens

A device has a *reconciliation master*: the side whose definitions win. The Developer's Guide (`docs/developers-guide/storage-integration-architecture.md`) says that with the server or both as the master, a table that exists in the database "is updated to match the table definition in the Dataphor Server".

`Device.ReconcileServerTableToDevice` works out the `alter table` statement for that. It then sets the device's reconciliation mode to none before running it, so that the statement is not sent twice. But the SQL devices send such a statement only where the mode includes *command* (`SQLDeviceSession.InternalExecute`), so it is not sent at all. No error is returned and nothing is logged. A table that is missing from the database is created, which works.

## Measured

2026-12-25, on SQL Server 2016 LocalDB, with `master = both` and `mode = { command }`. A table was created with `key { A }` and `key { V }`, and the index for `A` was then dropped in the database. `Reconcile` with the table's name returned no rows, and the index was still missing. `DeviceReconciliationScript` returned the `create unique index` statement. The PostgreSQL device shares the code and was not measured. The 3.1 source has the same lines.

## The options

**A.** Item 1 of "Reconciliation for a device proceeds as follows" becomes: "If the reconciliation master setting is server or both, each table in the DAE catalog is reconciled against the device. If a table does not exist in the device, it is created. A table that exists is not changed: where it differs from the definition in the Dataphor Server, a warning is written to the instance log. Use the `DeviceReconciliationScript` operator to get the statements that would bring it into step." The code stops compiling and running a statement that is never sent, and logs instead.

**B.** `Reconcile` sends the statement, without the parts that drop anything. A column or an index that only the database has stays there.

**C.** `Reconcile` sends the whole statement. It is worked out with `ReconcileOptions.All`, so it drops every column, key and order that the D4 table does not have, with the data in those columns. A deployment whose master is `server` or `both` would lose them the first time it reconciles after the upgrade, which with `mode = { startup }` is the first start.

`bug-a-reconciliation-cannot-see-the-columns-of-a-table-the-device-created` is about the other direction, where the database is the master, and does not wait on this.
