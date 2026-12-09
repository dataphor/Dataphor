description: When Dataphor creates a table in a SQL Server database its text columns are now Unicode, so Chinese, Greek or Cyrillic text stored in one comes back whole where it used to come back as question marks. A deployment that wants the old single-byte columns can still ask for them one column at a time.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/SQLDevice/Source/SQLTypes.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/goldens/devices/MSSQL, tests/goldens/devices/PGSQL/Table.Unbounded.sql, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan/known-defects.md, docs/modernization-plan.md, docs/architecture/devices.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
## What landed

The SQL Server device declared every D4 text column single-byte when it created a table - `varchar(n)` for a `String`, `text` for an `SQLText` - so a table D4 created on SQL Server lost every character the database collation's code page had no room for, even though `device-mssql-string-parameters` had already made the parameter carry the whole value. The column is Unicode now, and the per-column escape hatch that was always there is documented rather than denied.

**The new device scalar type.** `MSSQLDevice.MSSQLString : SQLString` (`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`) emits `nvarchar(n)`, and `nvarchar(max)` for a declared length above 4,000 or at or below zero. It carries its own `MaxNVarCharLength = 4000` because the parameter half's constant (`MSSQLCommand.NVarCharDescriptor`) is in the `Server` assembly and this is a library the server loads at run time; the comment on each says it has to agree with the other. The three `SQLDevice.SQLString` type maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` now name it - `System.String` (585), `System.Name` (659) and `System.IString` (679). `MSSQLText.InternalNativeDomainName` says `ntext` where it said `text`, matching what the parameter descriptor already said. Nothing in `libraries/SQLDevice` changed behaviour: `SQLString` still emits `varchar(n)`, the PostgreSQL device being on it too.

**The unbounded arm, both devices.** A reconciled column can carry `Storage.Length = -1`, meaning the server declared no bound. `MSSQLString` answers that with `nvarchar(max)` and `PostgreSQLString` with a bare `character varying`; before, both fell through to the shared class and emitted `varchar(-1)`, which no server accepts, so a reconciled `(n)varchar(max)` or unlimited `character varying` column could not be re-created from its own definition. The `NOTE:` on `SQLString.GetLength` keeps the measurement and now says why the shared class is deliberately left as it is.

**One read path.** `SQLDevice.SQLText.ReadValue`'s translation was `cast({0} as varchar(8000))`, which pushed a single-byte cast into the server and lost the characters on the way out even from an `ntext` column. **The ticket asked for `nvarchar(4000)`, calling it "the widest `nvarchar` a cast can name"; that is wrong about T-SQL and `nvarchar(4000)` would have introduced a second defect.** Measured on SQL Server 2016 LocalDB: a 6,000-character value casts whole through both `varchar(8000)` and `nvarchar(max)` and comes back 4,000 characters long through `nvarchar(4000)` - so a bounded cast would have traded the lost characters for a lost tail. It is `cast({0} as nvarchar(max))`, with the measurement in a comment at the site; `max` has existed since SQL Server 2005, far below the supported minimum of 2022.

**The records that asserted the old state.** The `MSSQLCommand.GetParamTypeDescriptor` accepted-tradeoff `NOTE:` said its first remedy was not open to a device-created table; that table now pays no index regression at all, because the parameter and the column agree again, and the `NOTE:` says so. The migration note and `docs/modernization-plan.md` both claimed D4 has no way to ask for a Unicode column - untrue when written, `SQLScalarType.DomainName` having always read a `Storage.DomainName` tag in front of the device's own type name - and both are corrected. A new migration-notes entry covers the DDL change with its `pages.tsv` line; `K47` is now "fixed, both arms"; the user's guide's collation paragraph says what a table the device creates is made of, and the adopting-a-schema section says an adopted single-byte column stays single-byte and how to change it. `docs/architecture/devices.md` had `varchar` as the SQL Server half of a dialect example and now has `nvarchar`.

## How to validate it

**Offline, and what CI runs.** `dotnet build Dataphor.slnx`, then

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests"
```

Five SQL Server goldens moved and one case is new. Read them as the review of the change:

| Golden | Was | Is | Why |
|---|---|---|---|
| `MSSQL/Table.Employee.sql` | `varchar(40)`, `varchar(20)` | `nvarchar(40)`, `nvarchar(20)` | a tagged width and the device's default width |
| `MSSQL/Table.Department.sql` | `varchar(20)` | `nvarchar(20)` | the default width |
| `MSSQL/Table.Ledger.sql` | `varchar(30)` | `nvarchar(30)` | a tagged width |
| `MSSQL/Table.AllTypes.sql` | `varchar(8000)` | `nvarchar(max)` | **the 4,000-character clamp**, the one case in the corpus that crosses it |
| `MSSQL/Table.Scratch.AlterAddColumn.sql` | `alter table ... add "Note" varchar(20) null` | `nvarchar(20)` | the alter path, not only the create |
| `MSSQL/Table.Unbounded.sql` | did not exist (`varchar(-1)`) | `nvarchar(max)` | new case: `Storage.Length = "-1"` |
| `PGSQL/Table.Unbounded.sql` | did not exist (`varchar(-1)`) | `character varying` | the same case on the other device |

**No other PostgreSQL golden moved, and that is the check that the change did not leak into the shared class.** Re-confirm with `git status tests/goldens/devices/PGSQL` - only `Table.Unbounded.sql` is new.

**Live, which is what proves no character is lost.** After `sqllocaldb start MSSQLLocalDB`:

```
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
  dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLVersionMatrixTest"
```

`MSSQLVersionMatrixTest` grew a second half: its setup now creates a second device in reconciliation mode `command` (the fixture's first device is in mode `none`, which issues no data definition at all) and creates one table through it, with a `Name` column taking the device's own type and a `Legacy` column carrying `Storage.DomainName = "varchar(40)"`.

- `ATableTheDeviceCreatesKeepsEveryCharacter` - `Name` is `nvarchar` in `sys.columns`, and the probe `中文 αβγ Привет é` comes back from D4 unchanged.
- `AStorageDomainNameTagStillAsksForASingleByteColumn` - `Legacy` is `varchar`, so the documented opt-out reaches the server.

**The reproduction, measured by hand on the same table** (2026-12-08, SQL Server 2016 SP1 Express LocalDB `13.0.4001.0`, database collation `SQL_Latin1_General_CP1_CI_AS`), reading both columns' code points straight off the server:

```
Name:   20013 25991 32 945 946 947 32 1055 1088 1080 1074 1077 1090 32 233
Legacy: 63 63 32 97 223 63 32 63 63 63 63 63 63 32 233
```

`Name` is the whole probe. `Legacy` - which is exactly what every text column used to be - is character for character the loss `K47` recorded: the Chinese pair and the whole Cyrillic word gone to question marks, Greek alpha and beta folded onto Latin `a` and sharp s, gamma lost, only the accented `e` surviving. So the first assertion of `ATableTheDeviceCreatesKeepsEveryCharacter` fails on the old code, and the two columns of one table show the before and after side by side.

## Use cases a reviewer should think about

- **A catalog rebuilt from an application's scripts** on a fresh SQL Server database: every text column of every device table comes out `nvarchar`, text storage for ASCII data doubles, and a restriction on an indexed text column seeks the index again rather than converting the column.
- **A deployment upgrading in place.** Nothing on a server is altered or rewritten. A device's type maps are catalog data written once under its `DAE.Registered` tag, so a catalog built before this change keeps the `varchar` mapping until a rebuild or until the device is dropped and re-created - the migration note's **What to do** cell leads with that.
- **A deployment that does not want the storage.** `Storage.DomainName = "varchar(n)"` on the D4 column, per column, and that column behaves exactly as before - including losing characters, which is the point of asking for it.
- **An adopted schema** (reconciliation whose master is the device). Unchanged: the device still maps `varchar`, `char`, `nvarchar` and `nchar` to a D4 `String`, so an existing table reconciles exactly as it did and a single-byte column stays single-byte.
- **A reconciled unbounded column** re-created from its own definition - the arm that used to emit `varchar(-1)` and fail the create.

## Tests added, and what each verifies

| Test | What it pins |
|---|---|
| `DeviceTranslationGoldenTests` case `Table.Unbounded` (shared corpus, so one golden per device) | a `String` column with `Storage.Length = "-1"` emits `nvarchar(max)` on SQL Server and a bare `character varying` on PostgreSQL, where both used to emit `varchar(-1)` - a statement no server accepts |
| `MSSQLVersionMatrixTest.ATableTheDeviceCreatesKeepsEveryCharacter` | the reproduction: a table created **through the device** declares `nvarchar` and round-trips Chinese, Greek and Cyrillic text whole |
| `MSSQLVersionMatrixTest.AStorageDomainNameTagStillAsksForASingleByteColumn` | the documented per-column opt-out still produces a `varchar` column, so the remedy the migration notes give cannot rot silently |

The five moved SQL Server goldens are not new tests; they are the existing net recording the new DDL, and the 4,000-character clamp needed no case of its own because `Table.AllTypes` already crosses it. Nothing was added for the `MSSQLText` → `ntext` change or for the three type-map edits: a type name a golden or a live create already prints is not worth a second assertion.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors.

Targeted, with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`:

- `--filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~MSSQLTextParameterTest"` - **89 passed, 0 failed, 0 skipped.**
- `--filter "Name~Transaction.Atomicity|FullyQualifiedName~LiveDeviceTest"` - **15 passed, 4 skipped** (the four are the three script fragments the filter catches and `LiveDeviceTest`'s corpus case, a recorded known failure against `test-pre-3-1-scripts-policy`). Worth noting: that corpus case still fails in exactly its recorded way, which means the whole `TestFramework.Coverage.Devices` library's tables were created on a real server through the new DDL before the script reached its own broken statement. `TheDeviceRoundTripsAByteArrayColumn` and `TheDeviceFindsARowStoredWithTheCurrentTime` also create tables through the device and pass.

Checkers: `python tools/docs-migration-notes/check_notes.py` - 286 entries on 24 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 48 files, 0 over the limit.

No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## Known gaps - read these before reviewing

- **The PostgreSQL arm is proved offline only.** `PostgreSQLString`'s bare `character varying` is pinned by the new golden and nothing has executed that DDL against a real PostgreSQL: `DATAPHOR_TEST_PGSQL` is not configured on this machine. This is the same state `bug-device-reconciled-length-is-not-a-character-count` recorded for its own PostgreSQL half, and the two compound - a reviewer with a server should run `--filter "FullyQualifiedName~LivePGSQLDeviceTest"`.
- **`System.IString` and `SQLDevice.SQLIText` are inside a commented-out block** of `SystemCatalog.d4` (lines 673-745), so the `System.IString` map edit the ticket asked for reaches nothing at run time. It was made for consistency; say so rather than re-deriving it.
- **The 4,000-character clamp is pinned by a golden, not by a server.** No live case creates a column over 4,000 characters wide, so nothing has proved a real SQL Server accepts the `nvarchar(max)` the clamp emits for one. The `nvarchar(max)` for the *unbounded* case is likewise golden-only on the create path, though `MSSQLCommand` has been sending `nvarchar(max)` parameters to a live server since `device-mssql-string-parameters`.
- **Nothing covers the `SQLText.ReadValue` translation.** The golden corpus has no `SQLText` column, and the change was validated by casting a 6,000-character value by hand on the server rather than through the device. A reviewer who wants it covered would have to add an `SQLText` column to the shared translation corpus, which changes both devices' goldens - it is a reasonable finding, not an oversight I am hiding.
- **Case sensitivity is untouched and deliberately so.** A `varchar` and an `nvarchar` column both carry the database's collation, so a D4 `String` comparison pushed into a stock SQL Server is still case-insensitive where D4's `String` is case-sensitive. That is `device-pushdown-comparison-and-order-semantics` in `blocked/`, waiting on a ruling; one of the answers open to it is a column collation, which would land on the `MSSQLString` class this ticket created, and a `NOTE:` there says so. The user's guide's collation paragraph now states the fact, since the paragraph would otherwise read as "the collation no longer matters".
- **Two stale cross-references re-pointed, which was not on the ticket.** `docs/modernization-plan.md` (the `test-device-live` row) and `tickets/backlog/test-pre-3-1-scripts-policy.md` both attributed one of the device-coverage corpus's remaining failure families to this slug. That family is the case-sensitivity one, which moved to `device-pushdown-comparison-and-order-semantics`; both now name that ticket, so closing this one does not leave a dangling attribution. The two `tickets/complete/` tickets that carry the same sentence were left alone - they are archived records of what was known then.
