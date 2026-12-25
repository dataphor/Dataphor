description: When Dataphor creates a PostgreSQL table whose key has a column that may be empty, PostgreSQL itself allows duplicate rows with that column empty. Newer PostgreSQL versions can be told to refuse them.
prereq: bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
tradeoffs: It works only on PostgreSQL 15 and later while 13 and 14 are supported, so the tables the device creates would differ by server version; and the engine already refuses the duplicates that come through Dataphor.
----
# A key the PostgreSQL device creates does not hold for nulls

In a D4 key a nil is one value, so a second row with the same values and the same nil is a duplicate. For `key { A, B }` with `B` nilable, the PostgreSQL device creates an ordinary unique index, and PostgreSQL holds two nulls in one to be different. The engine checks the key before each write, so a single session through Dataphor is refused. A row written by another program is not, and neither, by reading only, are two sessions that check at the same moment.

After `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key` the same index has a second effect: a new catalog that adopts the table from the database gets a sparse key, and a key of all its columns, where the table was declared with `key { A, B }`. If the table has a `text` or `bytea` column it is refused.

PostgreSQL 15 and later accept `create unique index ... nulls not distinct`, which is D4's rule.

## Expected

- On version 15 and later, the index for a key with a nilable column says `nulls not distinct`, and the table is adopted again with the key it was declared with.
- On earlier versions the statement is as it is now.
- A key with no nilable column, and a sparse key, are unchanged.

## Bearing on the design

- The device reads the server's version only where `ShouldDetermineVersion` is on, and that is off by default. Until then it assumes version 9.
- Existing tables keep the index they have. A reconciliation must not rebuild it only for this difference.
