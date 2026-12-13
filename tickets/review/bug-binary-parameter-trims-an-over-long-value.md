description: A database write of a value bigger than the column it was going into used to be quietly cut short and reported as a success; it now fails instead, and a search for the whole value no longer matches the row holding only the first part of it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/DotNetCommand.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/DAE.Server.Tests/MSSQLBinaryParameterTest.cs, tests/DAE.Server.Tests/MSSQLTextParameterTest.cs, libraries/ODBCConnection/Source/ODBCConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
repro: verified
----
## What changed

A value travelling to a database as a parameter is described to the back end with a declared length, and that length came from the width of the column it was going into rather than from the value. A value longer than its declaration was cut off before the statement ran, and the statement then succeeded. Two places describe a parameter, and both are now no narrower than the value.

**`DotNetCommand.SetParameters`** - the method all five connection classes inherit - grows a declared bound that a **byte-array** value overruns, beside the line that already did it for a string. One `else if`. That is the root cause of the write corruption and it closes every connection class at once. The comment above it was rewritten: it previously claimed "a device declares the column's width ... so a value that fits the column never reaches it", which a prior review had flagged as untrue - a parameter of a pushed-down expression is built from the scalar type with no column to read (`SQLDevice.FromScalar`), so it carries that type's default width whatever the column is.

**`MSSQLCommand.GetParamTypeDescriptor`** - the T-SQL type written into the `@paramdef` string `sp_cursoropen` is given - now widens the length it names to the value's own where the value overruns it, for a byte array *and* for a string. Three new members carry it: `DescribedLength` (the widening, only ever upward), `BinaryDescriptor` and `MaxBinaryLength` (the `varbinary(max)` escape past 8,000 bytes or at zero, the same shape `NVarCharDescriptor` already had for strings). A parameter whose value fits its declaration produces the same descriptor it did before, byte for byte.

The two comments that named this ticket as owning the root cause, in `ODBCConnection.cs` and `PostgreSQLCommand.cs`, now say the shared method guards it; neither class changed behaviour.

## Use cases to check

- **A write that used to corrupt now fails.** Insert into a column of the shared D4 type `SQLDevice.MSSQLBinary` on a SQL Server device a value longer than the column's `Storage.Length` (30 bytes by default). It used to store the first 30 bytes and report success; it now raises the server's own *String or binary data would be truncated*.
- **A read restricted on an over-long binary value finds nothing** where it used to find the row holding only the first part of that value.
- **A string restriction longer than 20 characters compares the whole string.** This is the half that was live on reads: every string parameter of a *pushed-down* expression (restriction, join, key lookup) is declared at `SQLString`'s default width of 20, a device read is a statement beginning with `select` so it takes the server-side cursor, and the server shortened the comparison value to 20. A name, a title or a description is routinely longer than that. The client-side path was already protected by the string growth in `SetParameters`, which is why the two descriptions disagreed.
- **Nothing changes for a value that fits.** Same descriptor, same padding behaviour on a fixed-length column, same cached plan.
- **No D4, class-name, file-format or attribute change**, and no catalog rebuild: this is connection code.

## Tests

| Test | What it verifies |
|---|---|
| `MSSQLBinaryParameterTest.AByteArrayParameterLongerThanItsDeclaredLengthReachesTheServerIntact` (Client, Server) | The reproduction. A 40-byte value with a type declaring 30 reaches the server whole, on both parameter descriptions. |
| `MSSQLBinaryParameterTest.AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact` (Client, Server) | A 9,000-byte value, which `binary(9000)` cannot name - the `varbinary(max)` escape, on both paths. |
| `MSSQLBinaryParameterTest.TheTypeDescriptorTheServerIsGiven` (fits / overruns / past the limit) | The descriptor itself, read off `@paramdef` after a real open: `@PP1 binary(30)` for a 24-byte value, `@PP1 binary(40)` for a 40-byte one, `@PP1 varbinary(max)` for 9,000. The first case is the one that pins unchanged behaviour, and it is the only new case that passed before the fix. |
| `MSSQLTextParameterTest.AStringParameterLongerThanItsDeclaredLengthReachesTheServerIntact` | The string arm, server-side cursor. Returned `"a t"` for a 42-character value against a declared 3 before the fix. |

No OLE DB or SQLite case: there is no live-OLE-DB gate in the suite, the one line that fixes both is the shared one the SQL Server cases cover, and SQLite was measured not to trim at all.

**Each new case was confirmed to fail before the fix**, by restoring the two source files from `HEAD`, rebuilding the solution and running the same filter: 7 failed, 7 passed (the 6 pre-existing text cases plus the fits-case descriptor). Restored afterwards and re-verified green. Sample pre-fix output: `Expected is <System.Byte[9000]>, actual is <System.Byte[30]>` and `Expected: "a title rather longer than its declaration" / But was: "a t"`.

## What was run

`dotnet build Dataphor.slnx` clean (0 errors), then with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`:

- `--filter "FullyQualifiedName~MSSQLBinaryParameterTest|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~LiveDeviceTest"` - **38 passed, 1 skipped, 0 failed, 1 m 56 s.** The skip is the device-corpus roll-up, which is always Skipped.
- The corpus roll-up figure is **unchanged**: 962 applicable, 899 succeeded, **63 failed (5 Type, 58 Operator)**, the same as the figure AGENTS.md records. That is the only live cover over an `image`/`blob` parameter, which the shared change also touches (see the gaps below).
- `--filter "FullyQualifiedName~SQLiteStoreContractTests"` - 15 passed (the default catalog store, which shares `SetParameters`).
- `DATAPHOR_TEST_ODBC='Driver={ODBC Driver 17 for SQL Server};Server=(localdb)\MSSQLLocalDB;Trusted_Connection=yes'`, `--filter "FullyQualifiedName~ODBCParameterTest"` - 8 passed. That class leaves its binary parameter unbounded, so the shared growth must not disturb it.
- `DATAPHOR_TEST_PGSQL` against a throwaway PostgreSQL 16 cluster on port 15432, `--filter "FullyQualifiedName~LivePGSQLDeviceTest"` - 18 passed, 1 skipped (the corpus roll-up). `PostgreSQLCommand` also leaves its `bytea` parameter unbounded. Cluster stopped afterwards.

Documentation gates: `python tools/docs-migration-notes/check_notes.py` 0 errors (328 entries), `python -m unittest discover -s tools/docs-migration-notes` 9 tests OK, `python tools/docs-size-check/check_size.py` 0 over the limit, `python tools/docs-link-check/check_links.py` 0 errors, `python tools/path-hygiene-check/check_paths.py` 0 findings.

No pre-existing failures surfaced, so nothing was written to `tickets/.pre-existing-error.md`.

## Gaps and things to look at

- **The shared growth also reaches `image`/`blob` parameters, which was not asked for.** A `SQLBinaryType` parameter (D4 `Binary` and `Graphic`, mapped to `image` on SQL Server and `blob` on SQLite) has no declared length at all, so its `Size` was left unset; a byte-array value now sets it to the value's own length. It cannot truncate - the bound equals the value - and it is exactly the behaviour the existing string arm has had for `SQLTextType` (`ntext`) since `device-mssql-string-parameters`, which is why the arms were kept symmetric rather than guarded on `Size > 0`. A guard would have been the smaller change; the judgement was that an asymmetry between the two arms costs a later reader more than it saves. The live evidence that it regressed nothing is the unchanged corpus roll-up above, the live PostgreSQL device fixture and the two store contracts - none of which is a *targeted* test of an over-large `image` write. Worth a second opinion.
- **A declared binary length of zero or over 8,000 changes answer, and could not previously work.** `binary(0)` and `binary(9000)` are both refused by SQL Server outright, so the old descriptor made the statement fail; it is now `varbinary(max)` and the statement runs. A fix rather than a behaviour change, and the same thing `NVarCharDescriptor` already did for strings - but it is a changed answer for a value that *fits* its declaration, which is the one thing the ticket said to leave alone, so it is called out here rather than buried.
- **Tripwire, parked as a `NOTE:` on `MSSQLCommand.DescribedLength`:** a widened declaration is keyed on the value's own length, so a back end that keys its plan cache on parameter type gets an entry per distinct length. It is reached for every string restriction longer than 20 characters, which is not rare. Taken deliberately - a shortened comparison is a wrong answer, a crowded plan cache is a cost that can be seen - and the NOTE says the fix if a deployment reports it is to carry the *column's* width down to a pushed-down parameter, not to narrow the declaration again.
- **The descriptor cases read `@paramdef` by reflection** on `MSSQLCommand.GetParameterValue`, which is `internal`; the repository has no `InternalsVisibleTo` convention and `CompiledScalarExpressionTest` and `ClientFileNamesTest` are the precedent. The alternative was asserting the descriptor's *effect* through `datalength()`, which distinguishes `binary(n)` widths but cannot tell `nvarchar(n)` from `nvarchar(max)`. If reflection into another assembly's internals is not wanted here, those three cases are the ones to re-shape; the four behavioural cases use no reflection.
- **The parameter name in the expected descriptors is `@PP1`, not `@P1`.** `ConvertParameterName` escapes a name of the form `Pnnn` with a second `P` so it cannot collide with the provider's own automatic names. Correct, and noted on the cases, but it reads oddly at first glance.
- **The migration-notes page has little headroom left.** `docs/migration-notes/devices-and-connections.md` was 3,083 words and is 3,663 of its 4,000 after the correction and the new entry (one entry added, one `Change` cell edited and its `pages.tsv` row re-keyed). The next entry whose subject belongs on the parent rather than on one of its five children will likely have to cut another child first.
- **The whole chain of the string half was not driven end to end.** Each link was read in the code and the last one measured, and the connection-layer case here is the reproduction proper; what would confirm the chain in one go is a live SQL Server device read whose restriction value is 25 characters against a wider column. That is a device-fixture case, not a connection one, and nothing was filed for it - `LiveDeviceTest` would be its home if it is wanted.

## Not done, deliberately

- No cap or validation of a value in the device or in D4. `Storage.Length` stays a storage hint; making it a D4 constraint is a separate and much larger question.
- `libraries/Connection/Source/OLEDBConnection.cs` and `src/engine/Store.SQLite/SQLiteCommand.cs` are untouched - they inherit the shared fix, and their `Size` lines are now harmless.
- Nothing repairs values already shortened by an earlier write. The migration note says so.
- No plan or architecture page: WS7's table tracks work items rather than individual bug tickets, and no page under `docs/architecture/` describes how a parameter's length is declared.
