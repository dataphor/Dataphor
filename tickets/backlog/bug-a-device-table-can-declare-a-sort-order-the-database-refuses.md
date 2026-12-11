description: A table in a SQL Server or PostgreSQL database can be told to keep its rows sorted by a picture or document column. Dataphor accepts that, then asks the database to build an index the database will not build, so creating the table fails with a message from the database instead of from Dataphor.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: Refusing a declaration that compiles today changes the error a script gets, and an `order` clause over a picture column is a strange thing to write - so a maintainer may reasonably say the database's own complaint is a good enough answer, or that this should wait until `feat-let-a-sql-device-key-a-binary-column` decides whether such a column can be sorted by at all.
----
## What is wrong

A D4 table says which columns identify a row (a `key` clause) and may also say which columns its rows should be kept sorted by (an `order` clause). When the table lives in a SQL Server or PostgreSQL database, both become indexes in that database.

Dataphor checks the first against what the database can do and not the second. `Schema.Device.CheckSupported` - overridden at `libraries/SQLDevice/Source/SQLDevice.cs:411` - walks the table's keys and refuses a key column whose type the device cannot compare, with *Table "T" cannot be stored in device "D" because the device does not support comparison for the type "System.Binary" of key column "B"*. It never looks at the table's orders. But `SQLDevice.TranslateCreateTable` emits a `create index` for every order exactly as it does for every key.

Neither SQL device can compare `System.Binary` or `System.Graphic` - a picture or a document - so such a column is kept out of every key. An `order` clause naming one is accepted, and the index statement goes to the database.

## What was measured

Measured 2026-12-11 on `modernization`, through the device translation golden fixture, with no database server (a probe, since removed). This statement

```
create table ProbeOrderOverBinary in MSSQLDevice { ID : Integer, Payload : Binary, key { ID }, order { Payload } };
```

compiles, and the SQL Server device hands its connection

```
create table "ProbeOrderOverBinary" ( "ID" integer not null, "Payload" image not null );
create unique clustered index "UIDX_ProbeOrderOverBinary_ID" on "ProbeOrderOverBinary"("ID");
create index "IDX_ProbeOrderOverBinary_Payload" on "ProbeOrderOverBinary"("Payload");
```

Not measured: what a real server answers to the third statement. SQL Server does not allow `image` (or `varbinary(max)`) as an index key column and PostgreSQL does not index `bytea` with the default operator class, so the expectation is that the statement is refused and the whole `create table` fails - with the database's message, naming a column and an index the script never wrote. Confirming that means running the statement against the local PostgreSQL server the `DATAPHOR_TEST_PGSQL` fixtures use, or the SQL Server instance the `DATAPHOR_TEST_MSSQL` ones use.

## How a user reaches it

Two ways, and the second is new:

- **Writing the clause.** The statement above. Nothing in `libraries/`, `samples/` or the test corpus does this, which is why it has gone unnoticed.
- **Copying a query.** `create table T in MSSQLDevice from (S)` copies the source's orders as well as its columns (`Schema.TableVar.CopyTableVar`), and nothing narrows the copy. Where `S` carries an order over a picture column, `T` gets one too. Until `bug-a-table-copied-from-a-query-cannot-be-created-in-a-device` landed, such a statement failed at compile anyway, because the *key* it copied also named that column; now the key is narrowed and the statement gets as far as the database. The three tables that ticket's tests create have no orders at all, so nothing in the corpus reaches this today.

## Why the specification says this is wrong

`docs/architecture/devices.md` states the principle for keys: *"The key a device table infers is over what the device can compare"*, and gives two reasons - a device refuses to store a key over a column it cannot compare, and every read of a device table is handed an order over its clustering key, which the device then has to be able to write. The second reason is about *orders*, so the principle is already stated in terms that cover them; only the enforcement stops at keys.

A declaration Dataphor accepts should either work or be refused by Dataphor, naming what the writer wrote. Letting it through to the database trades a D4 error that names the column for a vendor error that names a generated index.

## What done would look like

The seam checks a table's orders against the device the same way it checks its keys, so the statement above is refused at compile with an error naming `Payload`, and a copied order over a column the device cannot compare is left out rather than handed on. One test holds it; the device translation golden fixture is the natural home for the compile half, since it needs no database server.

Worth weighing before choosing a route: whether refusing the declaration is right at all, or whether the device should simply omit the index and let the engine sort those rows itself. The first is the stricter reading of the principle above and matches what keys get; the second keeps every existing script compiling. Either is a change to what a `create table` does, so it is a decision rather than a quiet repair.

## Where this sits

Same seam as `feat-let-a-sql-device-key-a-binary-column`, which would make a SQL device compare *and sort by* a picture column and so would remove the case entirely - but that ticket rests on an unanswered question of its own (`tickets/blocked/device-pushdown-comparison-and-order-semantics.md`) and is a capability, where this is a check that is missing. Found while reviewing `bug-a-table-copied-from-a-query-cannot-be-created-in-a-device`, which narrows copied *keys* to what the device can hold and deliberately leaves orders alone.

## If nothing is done

A script that writes an `order` clause over a picture column in a SQL device fails at the database rather than at the compiler, with a message naming an index the script never wrote. Nothing in the shipped libraries, the samples or the test corpus does that, so no existing application is affected; the second route above makes it reachable through `create table ... from` as well, and equally unlikely.
