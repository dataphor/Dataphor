description: Creating a table in a SQL Server or PostgreSQL database by copying the rows of a query still fails when the query has a picture or document column in it, saying the database cannot compare that column. The same statement written out column by column works.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/TableVar.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/migration-notes/d4-language.md, docs/architecture/devices.md
repro: verified
----
## What a user sees

D4 has two ways to write a table into a device. One names the columns:

```
create table T in MSSQLDevice { ID : Integer, Payload : Binary };
```

The other takes its columns, and its rows, from an expression:

```
create table T in MSSQLDevice from (SomeQuery);
```

Neither says which columns identify a row, so the engine works that out. Since `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device` the first form works again: the engine identifies the table by the columns the device itself can compare, leaves the picture column out, and the table is created. The second form is still refused:

```
Table "MSSQLDevice.ProbeCreateFromKeyless" cannot be stored in device "MSSQLDevice.GoldenDevice"
because the device does not support comparison for the type "System.Binary" of key column "PPayload".
```

Measured on 2026-12-09 against the MSSQL device translation golden fixture (no database server involved), by adding one statement case to it:

```
create table ProbeCreateFromKeyless in GoldenDevice from (table of { PID : Integer, PPayload : Binary } { });
```

That is the same error, for the same reason, as the ticket that has just landed - on the other half of the same statement. Before `bug-binary-comparison-needs-the-mssql-device` taught the engine to order `Binary` and `Graphic`, both forms worked.

## Why

The two forms take different routes to a key.

The column-naming form infers one, and `Compiler.InferKey` now narrows that inference to the columns the device can compare.

The `from` form never infers: `Schema.TableVar.CopyTableVar` copies the expression's own keys onto the new table verbatim, and those are whatever the *engine* inferred for the expression - which, since the engine learned to order `Binary`, includes the picture column. `Schema.Device.CheckSupported` then refuses the copied key, at `Compiler.CompileCreateTableStatement`'s `from` arm (the `CheckSupported` call that follows `CopyTableVar`, around `src/engine/DAE/Compiling/Compiler.cs:4404`). That one place - a copied key reaching a device that cannot hold it - is the site to change; `CopyTableVar` itself is used for views and inferences that are never stored and should keep copying faithfully.

## What it should do, and the thing to settle

Before the regression the engine could not order `Binary` either, so the expression's own key already excluded the picture column and the copy was one the device could hold. Reproducing that means the created table is identified by the columns the device can compare - `{ PID }` in the example above, and no column at all where every column is a picture, exactly as the column-naming form now behaves.

One question the implementer has to answer rather than assume: **a narrowed key is a stronger constraint than the one it replaces.** If the expression yields two rows with the same `PID` and different payloads, a table keyed on `{ PID }` refuses the second while the statement is still inserting them, and the create fails with a key violation instead of a translation error. Decide, and say in the handoff, whether that is the right answer (it is what the pre-regression engine did) or whether such a statement should be refused up front with a message that says the key is the problem. An explicit `key` clause over a picture column must keep being refused with Dataphor error 113221 either way - that part is settled and already covered by `ExplicitKeyOverBinary` in the golden fixture's shared unsupported cases.

Also check the sibling forms of the same statement while you are in there: `create table ... from` with a `key` clause of its own, and whether a `create view` over the same expression is affected (it should not be - a view is not stored).

## Records to update

- `docs/migration-notes/d4-language.md` - the `Binary`/`Graphic` entry's *What to do* cell currently tells an application owner that a `create table ... from` in a SQL device "still needs an explicit clause". Once this lands, that sentence comes out, which also gives the page back a little of the headroom it is short of (it was at 3,961 of 4,000 words on 2026-12-09).
- `docs/architecture/devices.md` - the paragraph on what key a device table infers says it of "a declaration with no `key` clause", which the reader will read as covering both forms. It should say which form infers and which copies. The page was at 1,485 of its 1,500-word cap when this line was written and had no room for the sentence; `bug-pgsql-device-boolean-column-is-an-integer` split it later the same day - the PostgreSQL-device paragraph moved to `docs/architecture/devices/postgresql-device.md` - and the parent is at 1,082, so the sentence fits as it stands and no split is needed first.

## Reproduction to keep

The probe above belongs in the golden corpus as a statement case beside `Table.KeylessWithBinary` and `Table.KeylessBinaryOnly`, with its golden - it is the reproduction, it needs no database server, and the corpus is shared so both SQL devices get it.
