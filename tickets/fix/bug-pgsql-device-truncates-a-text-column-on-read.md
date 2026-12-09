description: Reading a long text column from a PostgreSQL database through Dataphor cuts the value off at eight thousand characters, with no error. A note or document longer than that comes back missing its end.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs
repro: static
difficulty: easy
----
## What is wrong

The PostgreSQL device declares a D4 `SQLText` column as PostgreSQL's `text`, which has no length limit (`PostgreSQLText.InternalNativeDomainName` in [libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs](../../libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs)). Reading such a column, though, goes through a translation the device's own catalog script sets up:

```
create operator SQLDevice.SQLText.ReadValue(SQLDevice.SQLText) static tags { Storage.TranslationString = "cast({0} as varchar(8000))", ... }
```

in [libraries/PGSQLDevice/Source/SystemCatalog.d4](../../libraries/PGSQLDevice/Source/SystemCatalog.d4) (line 620). So every read of an `SQLText` column pushes a cast to `character varying(8000)` into the server. An explicit cast to a length-bounded character type in PostgreSQL truncates rather than raising, so a value longer than 8,000 characters comes back with its tail removed and nothing said about it - into a D4 `SQLText`, whose whole point is that it has no such bound.

Nothing covers this. The device translation golden corpus has no `SQLText` column at all, so no golden file prints the cast, and `LivePGSQLDeviceTest` does not reach it either.

`repro: static`: read off the catalog script and the type class, not run. What would confirm it is one row - a `text` column holding more than 8,000 characters, read back through the device against a real PostgreSQL server - which needs `DATAPHOR_TEST_PGSQL` to name one.

## Where it came from, and the fix

`varchar(8000)` is T-SQL's largest single-byte width and has no meaning in PostgreSQL; the line is the SQL Server device's, copied. The SQL Server arm of exactly this defect was fixed by `bug-mssql-device-text-columns-lose-characters` (`ticket(implement): bug-mssql-device-text-columns-lose-characters`), which replaced `cast({0} as varchar(8000))` with `cast({0} as nvarchar(max))` in [libraries/MSSQLDevice/Source/SystemCatalog.d4](../../libraries/MSSQLDevice/Source/SystemCatalog.d4) and recorded the measurement at the site. The review of that ticket found this arm one file over and did not touch it, having no PostgreSQL server to measure against.

The obvious answer is `cast({0} as text)`, which is lossless and is what the column already is. Worth settling as part of the work, rather than assumed: whether the cast is needed at all. It is there to make the deferred-read type comparable and indexable in the generated SQL on SQL Server; whether PostgreSQL needs anything of the kind for a `text` column is a question for whoever has a server, and "no translation tag" may be the right answer.

## What to be careful about

- **The read path has no test, which is why this rotted.** Adding an `SQLText` column to the shared translation corpus in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` would put the cast into a golden file for both devices at once, which is how it would stop rotting - that is a larger change than the fix and should be weighed rather than assumed, since it moves both devices' goldens.
- **A live case is what proves it.** The repository has no configured PostgreSQL server today, and `bug-device-reconciled-length-is-not-a-character-count` and `bug-mssql-device-text-columns-lose-characters` have both already recorded a PostgreSQL half proved offline only. This one is in the same position and should not be closed on a golden alone.
- Several other `bug-pgsql-device-*` tickets in `fix/` are per-type representation defects in the same device and touch the same catalog script; this is not an arm of any of them - `time`, `money` and `boolean` are about what the device *declares*, and this is about what it *reads*.
