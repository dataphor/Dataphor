description: An unmerged 2016 change added basic support for SQL Server's map and shape column types (geography and geometry) and a small D4 library of geographic operators. Work out what it does, decide what of it belongs in 4.0, and bring that part onto the ported code with tests.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Documents/Register.d4, libraries/MSSQLDevice/MSSQLDevice.d4l, libraries/SQLDevice/Source/SQLTypes.cs, tools/layout/Layout.csproj, Directory.Packages.props, Dataphor.slnx
----
## Where this comes from

GitHub pull request #17, "Rudamentary support for reading and writing SQL Server spatial types", is the owner's own branch from 2016-06-03. It targets `master`, one commit, +459 −16 across 23 files. Its description says only "This might belong better in a 3.2 or later version." It was never merged, and it is written against the layout from before the reorganization (`Libraries/…`, `Dataphor/…`), so none of it applies as is.

Read it with `gh pr diff 17`, or `git fetch origin refs/pull/17/head:refs/remotes/pr/17` and then `git show pr/17`.

## What the pull request contains

Read from its file list, not yet from its diff:

- **SQL Server device:** spatial type mappings in `MSSQLDevice.cs` and `MSSQLTypes.cs`, presumably for the `geography` and `geometry` column types, and additions to the device's `SystemCatalog.d4`, `Register.d4` and `.d4l`.
- **Shared SQL device code:** a change to `SQLTypes.cs`.
- **The `Microsoft.SqlServer.Types` package** (`packages.config`), with its `SqlServerTypes/Loader.cs` and `readme.htm`. The loader is the 2016 package's helper that loads the native spatial DLL for the process's platform.
- **A new library, `System.Geo`:** `.d4l`, `Register.d4`, `GeoNodes.cs`, `Register.cs`, a project file, and the `DAERegister` class list.
- **Noise:** binding redirects in eight `app.config`/`Web.config` files, the old `.sln`, and a checked-in `adodb.dll` from the ADO connection library, which is now parked under `legacy/`.

## What the plan stage has to settle

- **What it does.** Which SQL Server types it maps, to which D4 types, by what representation (well-known text, binary, or a native object). What `System.Geo` exposes as D4 operators, and over what types.
- **Whether its dependency runs on .NET 10.** Does a current `Microsoft.SqlServer.Types` release support .NET 10 with `Microsoft.Data.SqlClient`, which is what this port uses? Does it still need a native DLL, and does that fit the layout and the self-contained install image? Measure it; don't assume. If the dependency doesn't run, say what would replace it (for example, moving well-known text or binary across the wire and leaving the type opaque in D4).
- **What is a compatibility surface.** New D4 type names, operator signatures and `DAERegister` class names become permanent once shipped (see the root `AGENTS.md`). Pick them deliberately rather than inheriting the 2016 names unexamined. Note that adding them changes nothing for an existing application, so no migration note is owed for the addition itself.
- **PostgreSQL.** The supported devices are SQL Server and PostgreSQL. Decide whether `System.Geo`'s types should map onto PostGIS `geometry`/`geography` as well, or are SQL Server only for now. If PostgreSQL is deferred, file that as its own backlog ticket.
- **Scope for 4.0.** The plan does not mention spatial types. If the analysis finds this is more than a contained addition, say so and propose where it fits, rather than growing it here.

## Tests it will owe

Under this project's testing rule:
- characterization of each type mapping through the device translation goldens (`tests/goldens/devices/`), for the `create table` and the `select`;
- a round trip of a spatial value through a live SQL Server, in `LiveDeviceTest`, gated on `DATAPHOR_TEST_MSSQL` like its neighbours;
- the new library added to the library registration corpus, which happens on its own once the library folder exists;
- D4-level tests for `System.Geo`'s operators.

The implement tickets this plan produces should name each of these.
