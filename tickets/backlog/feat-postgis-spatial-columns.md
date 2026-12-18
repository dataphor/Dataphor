description: PostgreSQL databases can also store map shapes, through an add-on that many deployments install, and Dataphor cannot use such a column either. This is the PostgreSQL half of the same gap the SQL Server work closes.
prereq: feat-sql-server-spatial-types
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Documents/Register.d4, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
tradeoffs: The shapes are not part of PostgreSQL - they come from PostGIS, an add-on a deployment chooses to install - so this asks the product to carry a mapping for something that may not be present on a given server, for the benefit of schemas Dataphor did not create; a maintainer may reasonably say the SQL Server half is enough until someone asks for this one.
----
## What this is

The two supported SQL back ends are SQL Server and PostgreSQL. `feat-sql-server-spatial-types` makes a SQL Server `geography` or `geometry` column usable from Dataphor, as an opaque value carrying the back end's own stored form. This ticket asks the same for PostgreSQL, where the equivalent columns come from **PostGIS**: an extension a deployment installs into a database, which adds `geometry` and `geography` types of its own.

It is filed as a deferral rather than worked with the SQL Server half because the question it has to answer first is not the same one.

## What its plan stage has to settle, and cannot copy

**Whether the stored form is the same value.** It is not. SQL Server's serialization and PostGIS's extended well-known binary are different byte sequences for the same shape. So a plan has three choices and has to pick one, and the choice decides whether a D4 type can be shared between the two devices at all: a separate pair of PostgreSQL device types carrying PostGIS's own bytes, which is the SQL Server half's shape repeated and keeps each value honest about where it came from; one shared pair of D4 types with each device converting to a common form such as plain well-known binary, which loses the coordinate system id that both back ends carry in their own form; or a conversion in each device between its back end's form and the other's.

**Whether a mapping may name a type the server might not have.** `geometry` and `geography` are ordinary rows in `pg_type` once the extension is installed and absent otherwise, so the device's catalog query, its column filter and its data-definition path all have to behave sensibly on a server with no PostGIS - and the device must not start refusing or mis-adopting anything on such a server, which is most of them.

**What the device's catalog query does with an extension type at all.** The SQL Server half's prerequisite found that SQL Server's built-in object types were being dropped from reconciliation by a join; whether the PostgreSQL device has a comparable blind spot for extension types has not been measured. Measure that before designing anything.

**Whether PostGIS can be tested here.** The live PostgreSQL passes run against servers a developer or CI starts; whether the extension can be installed into those, and whether CI's can, is a fact to establish rather than assume - without it this ticket cannot have a live test, which under this project's testing rule is most of what it owes.
