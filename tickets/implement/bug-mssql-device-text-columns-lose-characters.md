description: When Dataphor creates a table in a SQL Server database it makes the text columns single-byte, so Chinese, Greek or Cyrillic text stored in one comes back as question marks with no error ever raised. The device should create Unicode text columns, with a way for a deployment that wants the old single-byte columns to ask for them.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/SQLDevice/Source/SQLTypes.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/goldens/devices/MSSQL, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan/known-defects.md
repro: verified
difficulty: medium
----
## What is wrong, reproduced

`device-mssql-string-parameters` fixed how a text value is **sent** to SQL Server: every string parameter is now described as `nvarchar` and every `SQLText` parameter as `ntext`, so the value arrives at the server with all of its characters. It left untouched how the SQL Server device **declares a column** when D4 creates the table. For a D4 `String` column the device emits `varchar(n)`, and for an `SQLText` column it emits `text`, both single-byte. SQL Server converts the Unicode parameter to the column's collation code page on the way in, so a character that code page has no room for is still stored as a question mark, with no error raised.

Reproduced on 2026-12-08, SQL Server 2016 SP1 Express LocalDB (`(localdb)\MSSQLLocalDB`, version `13.0.4001.0`, server collation `SQL_Latin1_General_CP1_CI_AS`, both read off the server in the same session), by running this through `dataphor d4 run --in-process` over a copy of the runtime layout's library folder: register `MSSQLDevice`, create a device naming that server, `create table TextProbe in TextRepro { ID : Integer, Name : String tags { Storage.Length = "40" }, key { ID } }`, insert one row whose `Name` holds Chinese, Greek and Cyrillic characters and an `e`-acute, and read the value's code points back. The row came back as `?? ass? ?????? e-acute` - in code points, `63 63 32 97 223 63 32 63 63 63 63 63 63 32 233`: the Chinese pair and the whole Cyrillic word became question marks, Greek alpha and beta were folded onto Latin `a` and sharp-s, and only the `e`-acute survived. `sys.columns` confirms the column the device created: `Name varchar`, `max_length` 40. That is character for character the loss `K47` recorded for the parameter half of this defect, still happening a layer up. So `repro: verified`, and `test-device-live` is no longer needed to show it - a copied library folder and a LocalDB instance are enough.

So a deployment that lets Dataphor create its tables - the ordinary case, a D4 `create table ... in <device>` - still loses non-ASCII text, exactly as before the parameter fix, while the deployment that maps D4 onto a hand-written `nvarchar` schema is now safe.

There is a second cost on the same tables, and the fix removes rather than adds it. An `nvarchar` parameter is the higher-precedence type, so comparing it against an indexed `varchar` column in a SQL collation can no longer seek that index; that regression was measured and accepted as the price of correct text (the accepted-tradeoff `NOTE:` on `MSSQLCommand.GetParamTypeDescriptor` records 625 logical reads against 3 on a 200,000-row table). It exists only because the parameter and the column disagree. For a table the device created, the deployment pays it and gets none of the correctness it was paid for; make the column `nvarchar` and the parameter and the column agree again, so the seek comes back.

## The remedy the documents say does not exist, and does

Both the migration note and the user's guide tell a reader that D4 has no way to ask for a Unicode column, so the only route is to alter the column in SQL Server by hand and rely on the device reconciling to it. **That is wrong.** `SQLScalarType.DomainName` (`libraries/SQLDevice/Source/SQLTypes.cs`) reads a `Storage.DomainName` tag off the column before falling back to the device's own type name, and `SQLDevice.TranslateCreateTable` emits exactly what it returns. Measured in the same session, on the same server: the probe above, with the column declared

```
Name : String tags { Storage.Length = "40", Storage.DomainName = "nvarchar(40)" }
```

created `Name nvarchar` with `max_length` 80 (80 bytes, 40 characters) and round-tripped the full Chinese, Greek and Cyrillic value unchanged.

That matters twice. It means a deployment hit by this defect has a remedy **today**, which the documents hide from it - correcting them is worth doing whatever else this ticket decides. And it means the tag is also the escape hatch *after* the default flips: an ASCII deployment that does not want its storage to double writes `Storage.DomainName = "varchar(n)"` and keeps exactly what it has. The capability exists in both directions; only the default is in question.

## Why this is being implemented rather than put back to a human

The previous stage filed this to `backlog/` with the decline argument stated, and a human promoted it to `fix/`. The measurements above also narrow what is being decided, so there is less judgement left in it than the ticket first looked:

- The choice is **only which way round the default goes**, because `Storage.DomainName` already reaches both answers per column. Nothing becomes unreachable either way.
- The principle was already settled once, at the sibling site, with the owner's sign-off: *"Unicode was kept: a character lost on the way in cannot be recovered, where a slow query can be seen and fixed."* The column half is the same defect, and the same sentence decides it.
- The index regression that argument weighed is not a cost here at all; it is a cost the change **removes** for Dataphor-created tables, for the reason above.
- The repository has already made this call for its own data: the SQL Server catalog store's columns are `nvarchar` throughout.

What a deployment really pays is storage - text in a Dataphor-created table doubles for ASCII data - plus the shape of every table created from then on, plus churn in the device's translation goldens. All three are visible, reversible per column, and belong in the migration notes rather than in a decision ticket.

**Older tables are untouched and keep working.** The device already accepts `varchar`, `char`, `nvarchar` and `nchar` as a D4 `String` (`MSSQLDevice.FindScalarType`), so an existing table reconciles exactly as it does now; no existing data is rewritten and nothing has to be migrated. Nor is any compatibility surface broken: the new device scalar type is an addition to the SQL Server device's class list, not a change to an existing class name, and `DAERegister.GetClasses()` in that library finds it by reflection, so no registration list is edited.

## The shape of the change

`SQLString` is shared with the PostgreSQL device and `nvarchar` is not a PostgreSQL type, so nothing here belongs in `libraries/SQLDevice`. The pattern to copy is already in the tree on the other side: `PostgreSQLDevice.PostgreSQLString : SQLString` overrides `InternalNativeDomainName` to emit `character varying(n)`, and the PostgreSQL device's `SystemCatalog.d4` names that class in its type maps. The SQL Server device needs the same: an `MSSQLString : SQLString` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs` emitting `nvarchar(n)`, named from the three places `libraries/MSSQLDevice/Source/SystemCatalog.d4` maps a D4 type onto `SQLDevice.SQLString` - `System.String` (line 585), `System.Name` (line 659) and `System.IString` (line 679).

Four details the implementation has to get right:

**The 4,000-character limit.** T-SQL `varchar` takes a declared length to 8,000 and `nvarchar` only to 4,000, so a `Storage.Length` between the two has no `nvarchar(n)` spelling and must become `nvarchar(max)`. `MSSQLCommand.NVarCharDescriptor` already does exactly this clamp for the parameter half, with a `MaxNVarCharLength` constant, and the two have to agree - but they are in different assemblies (`Server` and the device library), so the device needs its own constant rather than a reference. The golden corpus already contains the boundary case: `AllTypes.Note` carries `Storage.Length = "8000"` and today emits `varchar(8000)`, so `Table.AllTypes.sql` is where the clamp shows up as a reviewable diff.

**`SQLText`.** `MSSQLText.InternalNativeDomainName` returns `"text"` and should return `"ntext"`, which is what the parameter descriptor already says for an `SQLText` parameter. Both `text` and `ntext` are deprecated in SQL Server; keeping the symmetry with the parameter is the smaller change, and moving either of them to `nvarchar(max)` is a separate question nobody has asked.

**One translation that also loses characters.** `libraries/MSSQLDevice/Source/SystemCatalog.d4` line 644 maps `SQLDevice.SQLText.ReadValue` to the translation `cast({0} as varchar(8000))`, so reading an `SQLText` column pushes a single-byte cast into the server and loses the characters even where the column is `ntext`. It has to become `nvarchar(4000)` - the widest `nvarchar` a cast can name - or the `ntext` column above buys nothing on the read path. No golden covers it (the translation corpus has no `SQLText` column), which is why it is easy to miss.

**`System.Name` and `System.IString` are not an afterthought.** `K47` records that a D4 object, library or user name outside the code page was stored corrupted; `System.Name` is the type those travel as, so it wants the same treatment as `System.String`.

## What this ticket does not fix

A `varchar` column and an `nvarchar` column both carry the **database's collation**, so making the column Unicode does nothing about case sensitivity: a D4 `String` column on a stock SQL Server still compares case-insensitively where D4's `String` is case-sensitive. That was the third arm of this ticket as it arrived and it is a different question with a different answer - whether a device may push a comparison or an order into a server whose semantics differ from D4's. It is now `device-pushdown-comparison-and-order-semantics` in `blocked/`, waiting on a ruling, and one of the answers open to that ruling is a column collation, which would land in the same `MSSQLString` class this ticket creates. Leave a `NOTE:` at that class pointing at the slug so the next reader does not re-derive it.

The reconciled-length arms are `bug-device-reconciled-length-is-not-a-character-count` in `implement/`. Land that one first if the order is yours to choose: it makes a reconciled `nvarchar` column's recorded width correct, and this ticket makes every new column `nvarchar`, so the two compound. Neither breaks the other, which is why no `prereq:` is declared.

## Tests

The reproduction has two layers and both are worth having.

Offline, and the one CI runs on every push: the device translation goldens. Five files under `tests/goldens/devices/MSSQL/` carry `varchar` today (`Table.Employee`, `Table.Department`, `Table.AllTypes`, `Table.Ledger`, `Table.Scratch.AlterAddColumn`) and all five change; `Table.AllTypes.sql` is also where the 4,000-character clamp becomes visible. Regenerate with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and **read the diff before committing it** - that is the review of this change, and the variable fails the run on purpose so an update cannot pass for a pass. The PostgreSQL goldens must not move; if they do, the change leaked into the shared class.

Live, and the thing that actually proves no character is lost: one case that creates a table **through the device**, inserts a value holding Chinese and Cyrillic characters and reads it back. `MSSQLVersionMatrixTest` is the natural home - it already creates tables on the configured server and runs live in CI against LocalDB - rather than `LiveDeviceTest`, whose corpus is still behind the one statement `test-pre-3-1-scripts-policy` owns. A second case for the escape hatch (`Storage.DomainName = "varchar(n)"` still produces a single-byte column) earns its place too: it is the documented remedy, so it should not be able to rot silently.

## TODO

- Add `MSSQLString : SQLString` to `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`, emitting `nvarchar(n)` and clamping a declared length above 4,000 to `nvarchar(max)`, with its own limit constant and a comment naming `MSSQLCommand.NVarCharDescriptor` as the half it has to agree with.
- Point all three `SQLDevice.SQLString` type maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` at it - `System.String`, `System.Name`, `System.IString` - and leave `libraries/SQLDevice` untouched.
- Change `MSSQLText.InternalNativeDomainName` from `text` to `ntext`.
- Change the `SQLDevice.SQLText.ReadValue` translation in the same `SystemCatalog.d4` from `cast({0} as varchar(8000))` to the widest `nvarchar` cast, so the read path stops narrowing the value.
- Leave a `NOTE:` on `MSSQLString` saying that the column's collation, and so the case sensitivity of a D4 `String` comparison pushed into the server, is `device-pushdown-comparison-and-order-semantics`' question and not settled here.
- Regenerate the five SQL Server translation goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, read the diff, and check that no PostgreSQL golden moved.
- Add the live round trip to `MSSQLVersionMatrixTest`: create a table through the device with a `String` column, insert a value holding Chinese and Cyrillic characters, read it back and assert it is unchanged. Add the companion case that `Storage.DomainName = "varchar(n)"` still yields a single-byte column.
- Rewrite the `devices-and-connections` migration-notes entry. The existing `done` row says a Dataphor-created table still loses characters and that D4 cannot ask for a Unicode column; both halves are now wrong. Add the new entry for the DDL change, with its `Look for` cell naming `nvarchar`, `varchar`, `ntext`, `text`, `Storage.DomainName` and `Storage.Length`, say that storage for ASCII text doubles, say that older tables are untouched and still reconcile, and give `Storage.DomainName = "varchar(n)"` as the per-column opt-out. Run `python tools/docs-migration-notes/check_notes.py`.
- Correct `docs/users-guide/dataphor-service.md`: the sentence that says a `varchar` column's remedy needs a hand-written SQL Server schema, and the collation paragraph in "What was measured, and on what", which now has to say what a table Dataphor creates is made of.
- Update `K47` in `docs/modernization-plan/known-defects.md` - its open second arm is this ticket - and the `device-mssql-string-parameters` row in `docs/modernization-plan.md`, both of which assert that D4 has no way to ask for a Unicode column.
- Revisit the accepted-tradeoff `NOTE:` on `MSSQLCommand.GetParamTypeDescriptor`. Its last paragraph says the first remedy is not open to a table the device created and names this ticket; with the default flipped, that is no longer true and the sentence has to say so.
- Targeted tests: build, then run both device translation golden fixtures and `MSSQLVersionMatrixTest` by `--filter`, with `DATAPHOR_TEST_MSSQL` set (`(localdb)\MSSQLLocalDB` after `sqllocaldb start MSSQLLocalDB`). Name the filters used in the handoff.
