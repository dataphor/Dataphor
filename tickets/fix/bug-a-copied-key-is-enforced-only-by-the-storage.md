description: A table created in a SQL Server or PostgreSQL database by copying a query is left relying entirely on the database to stop duplicate rows. In one case the database has nothing to stop them with, so the table ends up holding rows that break the uniqueness rule its own definition claims, with no error anywhere.
prereq: bug-a-table-copied-from-a-query-cannot-be-created-in-a-device
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: static
severity: corruption
likelihood: unusual
tradeoffs: Making the engine check a copied key costs one extra read per row inserted by every `create table ... from`, which is the bulk-copy statement where that cost is most visible, and the only configuration where nothing checks today needs a table identified by no columns at all - so a maintainer may reasonably say the honest fix is to stop a SQL device from accepting a table with no identifying columns, or to leave it until `feat-let-a-sql-device-key-a-binary-column` removes that case anyway.
----
## What is wrong

Every table in D4 declares which columns identify a row. Dataphor normally checks that itself, before each insert, as well as leaving the storage to check it: `Compiler.CompileTableVarKeyConstraints` compiles a constraint per key, and the statement that inserts a row validates it.

That does not happen for a table created by copying a query:

```
create table T in MSSQLDevice from (SomeQuery);
```

Two things stop it. The constraint is only compiled for a key that is not inherited, and `Schema.TableVar.CopyTableVar` marks every key it copies as inherited; and the `from` arm of `Compiler.CompileCreateTableStatement` never calls `CompileCreateTableVarStatement`, which is what would call the constraint compiler in the first place. So such a table's identifying columns are enforced by its storage alone.

For most tables the storage does enforce them: a SQL device creates a unique index per key. But it creates that index only for a key that *has* columns (`SQLDevice.TranslateCreateTable`), and a table whose every column is a picture or a document is identified by **no columns at all** in a SQL device - the device cannot compare those types, so the inference leaves them all out. Such a table is supposed to hold exactly one row. Copy one, and nothing anywhere holds it to that: the engine compiled no constraint, and the device created no index.

The result is a stored table whose own catalog definition is false of its data - and the definition is what a catalog rebuild replays and what every later restrict, join and cursor decision is derived from. Nothing re-validates a table's key when a catalog is loaded, so the contradiction is permanent and silent.

## How a user reaches it

Three ordinary statements, with no picture values needed beyond the column types:

```
create table A in MSSQLDevice { P : Binary };       -- identified by no columns; the engine does enforce this one
create table B in MSSQLDevice from (A);             -- B is identified by no columns, and nothing enforces it
insert ... into B;  insert ... into B;              -- both rows land; B now has two rows and claims to have one
```

The statement in the middle is the one that creates the hole. The first table is safe, because the column-naming form's key *is* compiled into a constraint.

## What was measured, and what was not

Measured 2026-12-10 on `modernization`, through the device translation golden fixture with no database server (probes, since reverted):

- **A copied key is not engine-enforced.** Inserting a duplicate into a table whose key was *declared* fails with the engine's own message, *The table ProbeDeclared already has a row with PID (1).* Inserting one into a table created `from` that same table - identical key, copied - fails only with the in-memory device's index error, *Internal Index Error: "Duplicate key violation."* Different error, from a different layer, which is the evidence that no constraint was compiled.
- **A key of no columns gets no index in a SQL device.** The create-table text the device handed its connection for a table of one `Binary` column copied from a query was `create table "ProbeDeviceFromEmptyKey" ( "Payload" image not null );` and nothing else - no index statement.
- **A key of no columns declared the other way *is* enforced**, engine-side: the second row of `create table T { PID : Integer, key { } };` is refused with *Violation of insert transition for constraint "Key" defined on table "T"*.

Not measured: the three statements above run end to end against a real database server. The in-memory device's index enforces a key of no columns (its own zero-column index refuses a second row), so the hole needs a SQL device and therefore a server. Confirming it means running that sequence against the local PostgreSQL server the `DATAPHOR_TEST_PGSQL` fixtures use.

## Why the specification says this is wrong

`tickets/backlog/feat-let-a-sql-device-key-a-binary-column.md` rests its argument on this exact premise: *"Skipping the index is not a correctness problem: the engine checks the identifying columns itself before every insert, with a select it sends to the database."* That is the ruling - the engine's own check is what makes an index the device cannot create safe to skip. For a table created by copying a query, the engine does not make that check, so the premise does not hold and skipping the index is a correctness problem after all.

## What done would look like

A table created by `create table ... from` has its identifying columns checked by the same thing that checks every other table's, so the sequence above fails on the second insert with the engine's own key-violation message rather than succeeding. Whatever route is taken, a test holds it: the shape needs a real database server, so `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is the likely home.

The obvious route is to call `Compiler.CompileTableVarKeyConstraints` for the table in the `from` arm with the copied keys no longer marked inherited - a small change, with a cost worth measuring first, because it adds one existence check per row to the statement people use to bulk-copy a query into a device. A second route worth weighing is refusing, in a SQL device, to store a table identified by no columns at all - which is a compatibility surface and a question for the feature ticket above rather than a quiet change.

## Where this sits

Same site as `bug-a-table-copied-from-a-query-cannot-be-created-in-a-device`, which lands the narrow slice of it: the key *that* ticket makes the engine infer there, because the device could not hold the source's, is compiled into a constraint, so the statement it fixes cannot create a table that contradicts itself. Every *copied* key is left as described here. Read that ticket's commit first.

## If nothing is done

A table copied into a SQL device keeps relying on the database's unique index, which is present for every key that has columns - so the only unprotected shape is a table identified by no columns, which `feat-let-a-sql-device-key-a-binary-column` would remove by giving such a table a real key. Until then the hole is reachable by the three statements above and leaves no error behind.
