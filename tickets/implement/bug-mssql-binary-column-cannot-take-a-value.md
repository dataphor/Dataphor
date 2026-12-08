description: A table column declared with the shared "MSSQLBinary" type on a SQL Server database cannot be given a value - every insert fails with an internal error - because the code that converts the value only handles one of the two shapes Dataphor uses for binary data. Make it handle both, by reusing the shared conversion that already does.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/SQLDevice/Source/SQLTypes.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md
difficulty: easy
repro: verified
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-08T20:03:40.651Z (agent: claude)
  Log file: c:\Projects\DataphorModernized\modernization\tickets\.logs\bug-mssql-binary-column-cannot-take-a-value.implement.2026-12-08T20-03-40-651Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
## What is wrong

`SQLDevice.MSSQLBinary` is a D4 scalar type the shared SQL-device library publishes - `create type MSSQLBinary like System.Binary` in `libraries/SQLDevice/Documents/Register.d4` - for a fixed-length binary column. Each SQL device maps it with a scalar-type class of its own, and the SQL Server device's is `MSSQLMSSQLBinary` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`. All three of its conversion operators cast the value straight to a byte array, and a D4 value of a type declared `like System.Binary` reaches a device in one of two shapes - a byte array, or a `StreamID` naming a stream the engine holds. A value written in D4 arrives stream-backed whatever its length, so the cast throws and the insert never reaches the server. The column can be created; it cannot be given a value.

The shared base class for the same D4 base type, `SQLBinary` in `libraries/SQLDevice/Source/SQLTypes.cs`, already converts both shapes in both directions. `MSSQLMSSQLBinary` does not derive from it and does not copy that part of it. The PostgreSQL device's twin of this class had the same defect and was repaired the same way by `device-pgsql-port`'s review (2026-11-26); its `PostgreSQLMSSQLBinary` now derives from `SQLBinary` and its remarks block says so at length. This ticket is the SQL Server half of that repair.

## The reproduction, measured

Run on 2026-12-08 against SQL Server 2016 LocalDB (`(localdb)\MSSQLLocalDB`) by driving the built command-line tool over a copied library folder, with no fixture - `artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance ReproEngine --library-directory <copy of artifacts/layout/debug/Libraries> --instance-directory <temp>`, with `DATAPHOR_INSTANCE_DIRECTORY` pointed at the same temp folder. The script:

```
EnsureLibraryRegistered('MSSQLDevice');
SetLibrary('MSSQLDevice');
create device ReproDevice reconciliation { mode = { command }, master = device } class "MSSQLDevice.MSSQLDevice" attributes { "ServerName" = "(localdb)\MSSQLLocalDB", "DatabaseName" = "DataphorBinaryRepro", "UseIntegratedSecurity" = "True" };
create table ByteArrayColumnTest in ReproDevice { ID : Integer, Payload : SQLDevice.MSSQLBinary, key { ID } };
insert table { row { 1 ID, SQLDevice.MSSQLBinary("07f9b0d7ea0843708a9e24245b19e12e") Payload } } into ByteArrayColumnTest;
```

The first four statements succeed and the fifth fails with `Runtime error: Unable to cast object of type 'Alphora.Dataphor.DAE.Streams.StreamID' to type 'System.Byte[]'.`

Changing nothing but the base class of `MSSQLMSSQLBinary` from `SQLScalarType` to `SQLBinary` and deleting its three conversion operators makes the same script succeed, and the value is on the server: `select ID, DATALENGTH(Payload), convert(varchar(200), Payload, 1) from ByteArrayColumnTest` returns the 24 bytes the base64 decodes to, zero-padded to 30. Read back through the engine, `Length(Payload)` is 30, and a D4 comparison of the column with the value that was written answers `True` for a value written at the column's full declared length. That measurement is the whole of the fix; the experiment was reverted and the working tree is clean.

**The column is fixed-length, and that is not a defect of this ticket.** `binary(Storage.Length)` is what the device declares - `Storage.Length` defaults to 30 - and SQL Server pads a shorter value with zero bytes, so a 24-byte value comes back as 30 bytes. The class already carries a `// todo: what about varbiniary?` about that choice; leave it alone. It does decide the test value below: write a value of exactly 30 bytes so the assertion is about the device's round trip and not about padding.

## The fix

Derive `MSSQLMSSQLBinary` from `SQLBinary` and delete its `ToLiteral`, `ToScalar` and `FromScalar`. Keep `GetLength`, `GetSQLType` (`SQLByteArrayType(GetLength(...))`) and `InternalNativeDomainName` (`binary(<length>)`) exactly as they are: the column type and the SQL parameter type are the only device business here. Carry a remarks block in the shape `PostgreSQLMSSQLBinary` now has - why the base class changed, and what the three deleted operators were - so the next reader does not have to find this ticket.

Four things measured as safe or already done, so that implement does not re-derive them:

- **No connection-layer change is needed.** `src/engine/Server/Connection/MSSQLCommand.cs` already has a branch for `SQLByteArrayType`, both where it binds a parameter's value (line 69) and where it writes the parameter's declared type (line 327). The PostgreSQL repair needed a branch added to `PostgreSQLCommand`; this one does not.
- **Nothing dispatches on the class.** There is no `is SQLBinary` or `as SQLBinary` anywhere in `src/` or `libraries/` - the only matches on that name are `SQLBinaryType`, which is the SQL type and unrelated - so widening `MSSQLMSSQLBinary`'s base class changes no other decision.
- **No golden changes.** Nothing under `tests/goldens/` names `MSSQLBinary`. The translation corpus in `DeviceTranslationGoldenTests` is deliberately built from system scalar types only, so that it compiles on every SQL device; do **not** add a column of this type to it.
- **`SQLBinary.ToScalar` allocating a stream above 32767 bytes cannot fire here.** SQL Server's `binary` tops out at 8000, so an inherited stream allocation is unreachable for this type. It is still correct to inherit it.

### Second arm: one copy of the two-shape conversion, not three

`SQLBinary` and `SQLGraphic` in `libraries/SQLDevice/Source/SQLTypes.cs` each carry their own private `GetNativeValue` - character-identical, eight lines, the helper that turns either shape into a byte array. That duplication is what let this defect exist at all: a device that wanted the behaviour had nowhere to get it from and copied it instead. Fold the two into one implementation that both call.

Prefer the version with no new public surface: an `internal static` helper in that file taking the value manager, the scalar type and the value. Do **not** add a `protected` member to `SQLScalarType` - a custom C# extension that already declares a member of that name in a derived class would start getting a hide warning in its own build - and do not change `SQLGraphic`'s base class.

While you are in there, one observation worth a `NOTE:` at the site and nothing more: `SQLBinary` and `SQLGraphic` are otherwise character-identical, down to `GetSQLType` and the `"blob"` domain name. Collapsing them is a base-class change on two published classes and is not this ticket's business; say so in the note so the next reader does not re-derive it.

### Third arm: a `NOTE:` about the inherited literal

The inherited `ToLiteral` puts base64 inside a cast - `cast('AQIDBA==' as binary(30))` - which T-SQL accepts and silently misreads: measured on LocalDB, `cast('AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0e' as binary(30))` yields `0x41514944424155474277674A4367734D4451345045424553457851564668`, which is the ASCII bytes of the base64 text truncated to the column width, not the value. It is unreachable with the device's own default, because a scalar type's `ToLiteral` is only substituted into a statement when the command has parameters off and this device sets `UseParametersForCursors = true`. It is a real latent defect rather than a tripwire, because `UseParametersForCursors` is a settable device attribute, so it has its own ticket: `bug-sql-device-binary-literals-are-base64-text` in `backlog/`. Put a `NOTE:` on `MSSQLMSSQLBinary` naming that ticket, the way `PostgreSQLMSSQLBinary` carries one today, and nothing else - do not try to fix the literal here.

## The test

The reproduction, as a sibling of `LivePGSQLDeviceTest.TheDeviceRoundTripsAByteArrayColumn`: a case in `tests/DAE.Server.Tests/LiveDeviceTest.cs` that creates a table with an `SQLDevice.MSSQLBinary` column on the device under test, inserts one row, reads the value back and compares the bytes, then drops the table. `LiveDeviceTest`'s `BuildTheServer` already empties the database, registers the libraries and creates the two devices, so the case needs only those four statements; it skips itself through `TestEnvironment.MSSQLNotConfigured` where `DATAPHOR_TEST_MSSQL` is unset, as the fixture's other case does. CI sets that variable to LocalDB (`.github/workflows/build.yml`), so the case is a real guard there and not only on a developer's machine. The table is dropped at the end because this fixture's database is emptied only at the start of a run.

Three details worth settling before writing it:

- **Use a 30-byte value**, which is `Storage.Length`'s default, so the round trip is exact: `AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0e` is the base64 of the bytes 1 to 30, measured as storing and reading back exactly those bytes. Say in the test why a full-length value rather than a short one: the column is fixed-length, and a shorter value comes back zero-padded, which would make the assertion about SQL Server's padding instead of about the device.
- **Do not copy `LivePGSQLDeviceTest`'s 30-line `ReadTheByteArrayColumn` helper into this fixture.** Either share one helper between the two fixtures, or use `TestServerInstance.Evaluate`, which both fixtures already have: `(byte[])_instance.Evaluate("TestFramework.Coverage.Base.ByteArrayColumnTest[1 by { ID }].Payload")` - the row-extractor form is measured to work, and a 30-byte read-back comes back as a byte array rather than a `StreamID`, because the device's `ToScalar` returns a stream only at 32767 bytes and over. If `Evaluate` does the job, move the PostgreSQL case onto it too and delete the helper, rather than leaving one fixture with each.
- **Assert the bytes in the engine, not in D4.** The pushed-down comparison of this type is its own question - `bug-binary-comparison-needs-the-mssql-device` landed, but see the `NOTE:` block at the top of `MSSQLInstructionNodes.cs` about the engine's ordering and the device's being two implementations - and this case is about the device's round trip.

## The migration note

`docs/migration-notes/devices-and-connections.md` (2010 words of its 4000 cap, so there is room for a row) already carries the PostgreSQL half of this repair, in the "Byte-array columns" part of the Npgsql entry. Add a row for the SQL Server half: a column of the shared `SQLDevice.MSSQLBinary` type could be created but never written to, every insert failing with an internal cast error, and it now works; the class that maps the type, `MSSQLDevice.MSSQLMSSQLBinary`, now derives from the shared `SQLBinary` instead of from `SQLScalarType`, which a custom C# extension deriving from it would see; the column is still `binary(Storage.Length)`, so a value shorter than the declared length is still zero-padded by SQL Server. The `Look for` cell wants the literal strings an application would contain: `SQLDevice.MSSQLBinary` and `MSSQLDevice.MSSQLMSSQLBinary`. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

## Out of scope, deliberately

Whether `SQLDevice.MSSQLBinary` should exist at all - a SQL-Server-shaped name published by the shared library, with no use anywhere in this repository - is a compatibility decision rather than a repair, and promoting this ticket to `fix/` was the answer: the type stays and is repaired. Do not route it to `blocked/` and do not remove the type.

## TODO

- Derive `MSSQLMSSQLBinary` from `SQLBinary` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`; delete its `ToLiteral`, `ToScalar` and `FromScalar`; keep `GetLength`, `GetSQLType` and `InternalNativeDomainName` unchanged. Add the remarks block, and the `NOTE:` naming `bug-sql-device-binary-literals-are-base64-text`.
- Fold the two private `GetNativeValue` copies in `libraries/SQLDevice/Source/SQLTypes.cs` into one `internal static` helper that `SQLBinary` and `SQLGraphic` both call; add the `NOTE:` about the two classes being otherwise identical.
- Add the round-trip case to `tests/DAE.Server.Tests/LiveDeviceTest.cs` with the 30-byte value, and share or replace `LivePGSQLDeviceTest`'s read-back helper rather than copying it.
- Add the migration-note row to `docs/migration-notes/devices-and-connections.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Preserve each file's tabs, CRLF line endings and byte-order-mark state. `MSSQLTypes.cs` has a byte-order mark; check the others rather than assuming.
- `dotnet build Dataphor.slnx`, then the targeted tests. `sqllocaldb start MSSQLLocalDB` first, then `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests"`, and - because the shared `SQLTypes.cs` arm touches the PostgreSQL device's base class too - `FullyQualifiedName~PGSQLDeviceTranslationGoldenTests`, plus `FullyQualifiedName~LivePGSQLDeviceTest` if a PostgreSQL server is to hand. Name the filters you ran in the handoff.
