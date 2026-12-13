description: A database write of a value bigger than the column it was going into used to be quietly cut short and reported as a success; it now fails instead, and a search for the whole value no longer matches the row holding only the first part of it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/DotNetCommand.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/DAE.Server.Tests/MSSQLBinaryParameterTest.cs, tests/DAE.Server.Tests/MSSQLTextParameterTest.cs, libraries/ODBCConnection/Source/ODBCConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, docs/migration-notes/devices-and-connections.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
repro: verified
----
## What landed

A value travelling to a database as a parameter is described to the back end with a declared length, and that length came from the width of the column the value was going into rather than from the value itself. A value longer than its declaration was cut off before the statement ran, and the statement then succeeded. Two places describe a parameter, and both are now no narrower than the value.

**`DotNetCommand.SetParameters`** - the method all five connection classes inherit - now grows a declared bound that a byte-array value overruns, beside the growth that was already there for a string. That is the root cause of the write corruption, and closing it there closes every connection class at once: the SQL Server, OLE DB and SQLite classes bound a byte-array parameter, and the ODBC and PostgreSQL classes leave theirs unbounded and are unaffected either way. Review moved the growth and its reasoning out of the loop body into a named `GrowDeclaredSizeToValue`.

**`MSSQLCommand.GetParamTypeDescriptor`** - the T-SQL type written into the `@paramdef` string `sp_cursoropen` is given - now widens the length it names to the value's own where the value overruns it, for a byte array *and* for a string. Three members carry it: `DescribedLength` (the widening, only ever upward), `BinaryDescriptor` and `MaxBinaryLength` (the `varbinary(max)` escape past 8,000 bytes or at zero, the same shape `NVarCharDescriptor` already had for strings past 4,000 characters). A parameter whose value fits its declaration produces the descriptor it did before, byte for byte, which is what keeps one cached plan serving a column's every value.

The two comments that named this ticket as owning the root cause, in `ODBCConnection.cs` and `PostgreSQLCommand.cs`, now say the shared method guards it; neither class changed behaviour.

## What an application sees

- **A write that used to corrupt now fails.** A value longer than the `Storage.Length` of a `SQLDevice.MSSQLBinary` column (30 bytes by default) used to be stored as its first 30 bytes and reported as a success; it now raises the server's own *String or binary data would be truncated*.
- **A read restricted on an over-long binary value finds nothing** where it used to find the row holding only the first part of that value.
- **A comparison whose string value is longer than 20 characters compares the whole string.** This was the half that was live on reads. A parameter of a pushed-down expression is built from the scalar type with no column to read (`SQLDevice.FromScalar`), so it is declared at `SQLString`'s default width of 20 whatever the column is; a device read is a statement beginning with `select`, so it takes the server-side cursor, whose description was the one still narrower than the value. This reaches the comparison whose value arrives as a *parameter* - a key lookup, a join condition, a value from an enclosing query or a plan argument - and not a value written into the query as a literal, which `FromScalar` emits directly and which was always compared whole.
- **Nothing changes for a value that fits.** Same descriptor, same padding on a fixed-length column, same cached plan.
- **No D4, class-name, file-format, error-code or WCF change**, and no catalog rebuild: this is connection code.

Recorded for application owners on [the devices and connections migration notes](../../docs/migration-notes/devices-and-connections.md), and in the defect register as K55.

## Tests

| Test | What it verifies |
|---|---|
| `MSSQLBinaryParameterTest.AByteArrayParameterLongerThanItsDeclaredLengthReachesTheServerIntact` (Client, Server) | The reproduction. A 40-byte value with a type declaring 30 reaches the server whole, on both parameter descriptions. |
| `MSSQLBinaryParameterTest.AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact` (Client, Server) | A 9,000-byte value, which `binary(9000)` cannot name - the `varbinary(max)` escape, on both paths. |
| `MSSQLBinaryParameterTest.TheTypeDescriptorTheServerIsGiven` (fits / overruns / past the limit) | The descriptor itself, read off `@paramdef` after a real open: `@PP1 binary(30)` for a 24-byte value, `@PP1 binary(40)` for a 40-byte one, `@PP1 varbinary(max)` for 9,000. The first case pins the unchanged behaviour, and is the only new case that passed before the fix. |
| `MSSQLTextParameterTest.AStringParameterLongerThanItsDeclaredLengthReachesTheServerIntact` | The string arm, server-side cursor. Returned `"a t"` for a 42-character value against a declared 3 before the fix. |
| `MSSQLTextParameterTest.AStringParameterPastWhatNVarCharCanNameReachesTheServerIntact` | **Added in review.** A 5,000-character value against a declared 20: the `nvarchar(max)` escape reached by the *value*, which nothing covered - the pre-existing case for that escape has a short value and a wide declaration. The string counterpart of the binary fixture's 9,000-byte case. |

There is no OLE DB or SQLite case: there is no live-OLE-DB gate in the suite, the one line that fixes both is the shared one the SQL Server cases cover, and SQLite was measured not to trim at all.

Each of the implement stage's new cases was confirmed to fail before the fix, by restoring the two source files from `HEAD` and rerunning the same filter (7 failed, 7 passed), then restored and re-verified green.

## Review findings

**Read first, then the handoff.** The implement diff (`ticket(implement): bug-binary-parameter-trims-an-over-long-value`) was read against the whole `SetParameters` / `PrepareParameters` / `PrepareServerCursorCommand` / `SetParameterDefinition` call chain before the handoff summary.

**Correctness - nothing found.** Checked and confirmed sound: `SetParameterDefinition` runs inside `PrepareServerCursorCommand` *before* `SetParameters`, and both read the same `SQLParameter.Value` the caller set before `Open`, so the descriptor is never built against a value that is not there yet. Provider parameters are rebuilt on every execute and open (`PrepareCommand` adds them, `UnprepareCommand` clears them in the `finally`), so a bound grown for a long value cannot persist and pad a later short one - which for a fixed-length `binary` parameter would have been a real regression. A null or non-length-bearing value leaves the declaration exactly as it was, so an out-direction or null parameter is described as before. `nvarchar(n)` counts UTF-16 units and `string.Length` counts the same ones, and `binary(n)` and `byte[].Length` both count bytes, so neither widening can under-declare. The three classes that bound a byte-array parameter are `MSSQLCommand`, `OLEDBCommand` and `SQLiteCommand`, and all three inherit the one fix.

**Minor, fixed in this pass.**

- `DotNetCommand.SetParameters` carried a thirteen-line comment and a duplicated cast-and-compare at six levels of nesting inside the loop. Extracted to `GrowDeclaredSizeToValue`, a named private static whose doc comment is the former prose - symmetric with `MSSQLCommand.DescribedLength`, which that prose cross-references. Behaviour is identical.
- Three places overstated which queries the string half reaches: the `NOTE:` on `DescribedLength` said "every string restriction whose value is longer than 20 characters", the migration note's *what to do* cell said "a pushed-down comparison against a string", and the new string case's doc said "a comparison against a name, a title or a description". `SQLDevice.FromScalar` writes a deterministic literal straight into the query unless the scalar type sets `UseParametersForLiterals`, which no type of the SQL Server device does, so a literal restriction never took the narrowed path. All three now say the comparison whose value arrives as a *parameter*, and name what those are. That cell is what an application owner reads to decide whether the change touches them, and the frequency claim is also what the plan-cache tripwire's "not rare" rests on.
- `MSSQLBinaryParameterTest.Probe` was documented as producing bytes "no two of them the same over any run this fixture asks for". It is the low byte of the index, so the 9,000-byte probe repeats every 256. The doc now says what the pattern is and which case needs the distinctness.
- The defect register was not updated. Every recent connection-layer bug has a row (K47 for the parameter code page, K51, K53, K54), and each of the three immediately before this one added its row in the implement commit. Added **K55**, in the same shape, down to the "present in the 3.x source; not a port consequence" closer the two preceding rows carry.
- `AGENTS.md` case counts re-measured after the added test: `MSSQLTextParameterTest` 7 -> 8 cases, in the fixture list and in the skip tally under *D4 coverage scripts*.

**Major - none, and no ticket filed.** Nothing was found that needed a ticket, so nothing was filed; the five findings above are all repaired here. The two changed answers the handoff called out were re-derived and are fixes rather than regressions: a declared binary length of zero or over 8,000 is now `varbinary(max)` where `binary(0)` and `binary(9000)` are declarations SQL Server refuses outright, so such a statement used to fail before it ran. The `<= 0` arm is the same guard `NVarCharDescriptor` has carried since `device-mssql-string-parameters` and no device produces a `Storage.Length` of zero, so keeping the two descriptors symmetric is the right call and no case was added for it.

**The `image`/`blob` question the handoff asked for a second opinion on: no change needed.** A `SQLBinaryType` parameter (D4 `Binary` and `Graphic`) has no declared length, so a byte-array value now sets `Size` to the value's own length where it was left unset. It cannot truncate - the bound equals the value - and leaving the two arms symmetric rather than guarding on `Size > 0` is what lets the extracted method state one rule. The live evidence is the device-coverage corpus roll-up, the only live cover over such a parameter, which is unchanged (see below).

**Tripwires - none new.** The plan-cache cost of a per-value declaration is already parked as a `NOTE:` on `MSSQLCommand.DescribedLength`, with the measurement it borrows and the fix to reach for. Review tightened its frequency claim rather than adding a second note.

**Accepted tradeoffs met and left alone.** The `NOTE: accepted tradeoff` on `GetParamTypeDescriptor` - an `nvarchar` parameter cannot seek an indexed `varchar` column in a SQL collation, 208 times the logical reads - sits at the site this change edits. Its revisit condition is a deployment reporting the regression with neither remedy open, which has not tripped, and the widening makes no difference to it. Not re-opened.

**Tests - one added, none cut.** Each of the implement stage's seven new cases was reviewed against the bar: none restates the implementation or verifies a mock (the descriptor cases read the real `@paramdef` off the command after a real open, so a descriptor the server refuses fails by raising), and the 9,000-byte pair exercises a different descriptor branch and a different provider path from the 40-byte pair, so nothing was redundant. The reflection into `MSSQLCommand.GetParameterValue` is the repository's standing answer to having no `InternalsVisibleTo` convention, cited at ten other sites. One case was added, for the one contract the change left unverified - the `nvarchar(max)` escape reached by the value's length rather than by the declaration - and it passed, so it documents rather than repairs.

**Docs read, not assumed.** Every file the change touches was read, plus the ones it should have touched. `AGENTS.md`'s fixture list and skip tally were stale by the added case and are fixed; the defect register was missing its row and now has it; the migration note's *what to do* cell was over-broad and is tightened. `docs/migration-notes.md` needed nothing - it lists pages, not entries - and `AGENTS.md` is the only document that lists test fixtures. No plan or architecture page: WS7's table tracks work items rather than individual bug tickets, and no page under `docs/architecture/` describes how a parameter's length is declared.

**Still open, and not filed.** The whole chain of the string half is still not driven end to end. The connection-layer reproduction is the defect's own layer and is green; what would confirm the chain in one go is a live SQL Server device read whose restriction value is 25 characters against a wider column, and it would have to come through a key lookup or a join rather than a literal restriction, which makes it a `LiveDeviceTest` case of some size. Nothing about it is a defect, so it is recorded here rather than filed.

`docs/migration-notes/devices-and-connections.md` measures **3,716** of its 4,000 words, re-measured after review's edit (the handoff said 3,663 before them). The next entry whose subject belongs on the parent rather than on one of its five children will likely have to split a child off first.

## What was run

`dotnet build Dataphor.slnx` clean after each edit (0 errors, 203 warnings).

One test ring, with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'` and `DATAPHOR_TEST_ODBC='Driver={ODBC Driver 17 for SQL Server};Server=(localdb)\MSSQLLocalDB;Trusted_Connection=yes'`:

- `--filter "FullyQualifiedName~MSSQLBinaryParameterTest|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~SQLiteStoreContractTests|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~ODBCParameterTest"` - **71 passed, 1 skipped, 0 failed, 2 m 11 s.** The skip is the device-corpus roll-up, which is always Skipped. That is the implement stage's set plus the two store contracts and the version matrix, which is where a regression in the shared `SetParameters` would surface: every in-process server in the run drives it through the SQLite catalog store.
- The corpus roll-up figure read separately: **962 applicable, 899 succeeded, 63 failed (5 Type, 58 Operator)** - the figure `AGENTS.md` records, unchanged, and the only live cover over an `image` parameter.
- After the comment-only edits that followed, `--filter "FullyQualifiedName~MSSQLBinaryParameterTest|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~SQLiteStoreContractTests"` - **30 passed, 0 failed, 1 s.**

Not rerun: `LivePGSQLDeviceTest`, which the implement stage ran green against a throwaway PostgreSQL 16 cluster. Review's only change to shared code is a semantics-preserving extraction, `PostgreSQLCommand` leaves its `bytea` parameter unbounded, and the shared method is covered by the two store contracts in the ring above.

Documentation gates, all after the review edits: `python tools/docs-migration-notes/check_notes.py` 0 errors (328 entries, 30 pages), `python -m unittest discover -s tools/docs-migration-notes` 9 tests OK, `python tools/docs-size-check/check_size.py` 0 over the limit, `python tools/docs-link-check/check_links.py` 0 errors over 4,272 links, `python tools/path-hygiene-check/check_paths.py` 0 findings.

No pre-existing failures surfaced, so nothing was written to `tickets/.pre-existing-error.md`.

## Not done, deliberately

- No cap or validation of a value in the device or in D4. `Storage.Length` stays a storage hint; making it a D4 constraint is a separate and much larger question.
- `libraries/Connection/Source/OLEDBConnection.cs` and `src/engine/Store.SQLite/SQLiteCommand.cs` are untouched - they inherit the shared fix, and their `Size` lines are now harmless.
- Nothing repairs values already shortened by an earlier write. The migration note and K55 both say so.
- `ODBCParameterTest.AByteArrayParameterLongerThanItsDeclaredLengthIsNotTrimmed` is left as it is. It no longer distinguishes a bounded ODBC parameter from an unbounded one, the shared growth having made both safe, but it is still an honest characterization of what that class does, and the comment beside it says why the class stays unbounded.
