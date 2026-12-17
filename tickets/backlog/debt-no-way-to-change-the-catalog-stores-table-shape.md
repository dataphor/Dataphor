description: Once a Dataphor database exists, the product has no way to change the shape of the private tables it keeps its own bookkeeping in — so a column that turns out to be too narrow stays too narrow for every database already in the field, and a design that needs a wider one has to work around it instead.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Store.SQLite/SystemStoreCatalog.sql, src/engine/Store.MSSQL/SystemStoreCatalog.sql, src/engine/Store.PGSQL/SystemStoreCatalog.sql, src/engine/DAE/Device.Catalog/CatalogStore.cs
severity: edge-case
likelihood: unusual
tradeoffs: Nothing needs it today — the one design that hit the wall took a tighter limit instead and lost nothing a real deployment would notice — and building it means inventing a version marker, a migration step and a failure story for three different database products, which is a large change to buy a capability no reported problem is waiting on.
----
## What is missing

A Dataphor server keeps its own bookkeeping — accounts, objects, devices, libraries — in a set of private tables inside a database it creates for itself. Those tables are created once, from a script that ships with the product, the first time a server starts against an empty database. There are three such scripts, one for each database product the bookkeeping can live in.

**There is nothing that ever changes those tables afterwards.** No `alter table` appears anywhere in the code that manages them, and no table carries a version marker that would let a later build tell which shape it is looking at. So the shape a database was created with is the shape it keeps for its whole life, and a later release that needs a column to be wider, or needs a new column, can only have it in databases created after that release ships.

## Why it came up

The design pass for how passwords are stored (`security-password-storage-design`, 2026-12-02; its decision landed on 2026-12-17 and it became the five implement tickets `security-connect-as-trusted`, `security-stored-secret-notes`, `security-password-hash`, `security-instance-key` and `security-password-storage`) found that the column holding a stored password is 200 characters wide in all three scripts, and that the mechanism the modernization plan had named for protecting those passwords produces a value 308 characters long at minimum — measured. With no way to widen the column for a database that already exists, that design had to be changed: it now stores a shorter value and accepts a shorter maximum password than the product effectively allows today.

That was the right call for that design and it costs nothing a real deployment would notice. But the next change that wants a wider or extra column will hit the same wall, and whoever hits it should find this written down rather than rediscover it.

## What a fix would have to answer

Not a design — the questions a design would have to settle, so that whoever picks this up knows the size of it:

- How a build tells which shape a database it has just opened is in. There is no version marker today, so the first version of any such mechanism has to be able to recognise a database that predates the marker.
- What happens when the change cannot be made: the bookkeeping can live in SQLite, SQL Server or PostgreSQL, the account the server runs as may not be allowed to change a table in the latter two, and a server that cannot finish the change must refuse to start rather than run against a half-changed shape.
- Whether the change is made in place or by rebuilding, given that the product's documented upgrade route for a database is already a rebuild from a script — which may make "rebuild" the honest answer and this ticket a documentation change rather than a mechanism.
- How it interacts with a rebuild script taken from an older release, which is the thing customers actually hold.

## What to do instead, today

Fit the shape that exists, and say in the migration note that the limit comes from the table rather than from choice. That is what the password design did.
