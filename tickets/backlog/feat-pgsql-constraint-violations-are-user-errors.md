description: When a PostgreSQL database refuses a duplicate or otherwise invalid value, Dataphor reports an application fault, where the same mistake on SQL Server is reported as something the user can correct. Report it the same way on both.
prereq: bug-a-nested-transaction-is-not-reflected-at-the-database
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, src/engine/Server/Connection/MSSQLConnection.cs, src/engine/DAE/Store/SQLStoreConnection.cs
tradeoffs: The engine checks keys and constraints itself before most writes, so few of these errors reach the server, and an application that tests the severity today would see it change.
----
`MSSQLConnection.InternalWrapException` turns a constraint violation or a truncated value into an error of severity `User`. `PostgreSQLConnection` has no such mapping, by an accepted tradeoff recorded in its `IsTransactionFailure`: every server error there lost the transaction, so the device replaced it with a transaction failure of severity `Environment` and no mapping could be seen.

The prerequisite removes that reason. A refused statement no longer loses the transaction, so the connection's own error reaches the application, with severity `Application`.

**Expected behaviour:** a statement PostgreSQL refuses with an integrity violation (SQLSTATE class 23) or a value too long for its column (22001) is reported with severity `User` and the server's message, as on SQL Server.

The remarks on that method record that this mapping was written and measured on 2026-12-08, and name one cost to weigh: an error that is not a `ConnectionException` loses the rendered statement that the catalog store's `ExecuteWriteStatement` adds, so the mapping should probably apply to a device's connections and not the store's.
