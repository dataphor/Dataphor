description: Reading a long text column from a PostgreSQL database through Dataphor used to cut the value off at eight thousand characters with no error; it now comes back whole. The one-line device change is in, with tests at two layers, the documentation entries, and a review that re-measured the before and after for itself.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Table.TextColumn.sql, tests/goldens/devices/PGSQL/Query.Extend.TextRead.sql, tests/goldens/devices/MSSQL/Table.TextColumn.sql, tests/goldens/devices/MSSQL/Query.Extend.TextRead.sql, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/modernization-plan/known-defects.md, docs/modernization-plan.md
repro: verified
----
## What landed

`SQLDevice.SQLText.ReadValue` in [libraries/PGSQLDevice/Source/SystemCatalog.d4](../../libraries/PGSQLDevice/Source/SystemCatalog.d4) was a `Storage.TranslationString` of `cast(<the operand> as varchar(8000))` - a width copied from the SQL Server device, where 8000 is T-SQL's widest single-byte character type and which means nothing in PostgreSQL. PostgreSQL truncates rather than raising on an explicit cast to a length-bounded character type, so reading such a column as a D4 `String` dropped every character past the eight thousandth with nothing reported. The map is now `class "SQLDevice.SQLScalarReadAccessor"`, which emits the operand verbatim, so the read is the bare column. A comment above the line records why, why the SQL Server device next door keeps its own cast to `nvarchar(max)` on the equivalent line, and why a cast to `text` was weighed and not taken.

Pinned at two layers: `Table.TextColumn` and `Query.Extend.TextRead` in the shared device-translation golden corpus, with goldens for both devices (the SQL Server pair is what makes the difference between the two devices visibly deliberate), and `LivePGSQLDeviceTest.TheDeviceReadsAWholeTextColumnAsAString`, which writes 9,000 characters into a PostgreSQL `text` column on the server, reconciles that one table by native name and reads the value back as a `String`. Documentation: a migration-note entry with its `pages.tsv` line, and known-defect row `K51`.

Implemented by `ticket(implement): bug-pgsql-device-truncates-a-text-column-on-read`; reviewed and amended as below.

## Review findings

**Read first, independently.** The implement-stage diff was read before its handoff summary. Four things were checked at the code rather than taken from the handoff, and all four hold: `SQLDevice.SQLScalarReadAccessor` really does emit its operand with nothing around it ([libraries/SQLDevice/Source/SQLOperators.cs](../../libraries/SQLDevice/Source/SQLOperators.cs), line 1127) and so matches this device's own `System.String.ReadValue` map; the fixed line is the **only** truncating site, a search for `8000` across `libraries/PGSQLDevice` and `libraries/SQLDevice` now finding nothing but the explanatory comment, and the base `SQLDevice` catalog declaring no `SQLText.ReadValue` map of its own for another device to inherit; a native `text` column really does reconcile to `SQLDevice.SQLText` rather than to `System.String` ([libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs](../../libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs), line 475), which is what makes the live case exercise the fixed map instead of the already-bare `String` map; and the new comment contains no brace, which is the `String.Format` hazard that catalog script carries.

**The reproduction was re-measured by this review, not trusted.** A PostgreSQL 16.2 cluster was `initdb`'d on a spare port from the installed binaries. The one line was patched back to the old cast, the **solution** rebuilt, and the live case run: it failed with `Expected: 9000 / But was: 8000`. The line was restored, the solution rebuilt, and the live case and the PostgreSQL goldens run again: green. The cluster was stopped and its data directory deleted. So the fix is the thing that fixes it and the test is the thing that catches it.

**Minor findings, fixed in this pass.**

- The live case asserted the length only, as its own handoff said - a device returning 9,000 of the wrong characters would have passed it. It now also asserts the characters, by `TrimStart('x')` against `Is.Empty` rather than by comparing against a 9,000-character expectation, so a failure prints what is wrong instead of the whole value twice.
- That case's note on how to re-measure the old behaviour was misleading: it said to rebuild the test project. The fixture reads the device out of the runtime layout (`artifacts/layout/<configuration>/Libraries`, through `TestFixtureEnvironment.LibrariesDirectory`) and the catalog script is an embedded resource of the device assembly, so the instruction that works is a solution build. Measured here: the `artifacts/image` copy of that assembly was eight days stale throughout and is not what the fixture reads. The remark now says that, and says to check the layout copy rather than assume a build moved it - which is the trap that cost the implement stage a false green.
- The plan's `test-device-sql-golden` row said "28 goldens per device". Measured: 36 in each of `tests/goldens/devices/MSSQL` and `tests/goldens/devices/PGSQL` (`ls | wc -l`). The handoff left it as a gardener's job; it is one word in a *Done* row and is now 36.

**Major findings: none.** Nothing met the filing bar, and no ticket was filed.

**Tripwire parked.** `docs/migration-notes/devices-and-connections.md` measures 3,870 words against the 4,000-word gate - 130 words of headroom, where the device entries already on it run 380 to 450 words each. This ticket consumed none of it (its entry went on the `column-types-a-device-declares` child, which is both where the subject belongs and what kept the gate green), so this is not a consequence of this change. It is also already governed: `tools/docs-migration-notes/README.md` says a page that outgrows the limit is cut into a child by the ticket that arrives with the entry, and records that this parent has been cut that way twice before. So it is knowledge, not a queued task, and the measurement was appended to that paragraph of the README, where the next device ticket adding an entry will meet it.

**Considered and deliberately not changed.**

- The `NOTE:` about the SQL Server golden printing `ntext` sits at the corpus case rather than at the SQL Server device's own line. One home is right and two copies of a tripwire is worse than one in the second-best place; the reader who meets the surprise is the one reading the golden.
- No live case was added for a restriction or a join over such a read. Both go through the one operator map this ticket changed, and the corpus golden pins what that map emits; a second live case would be a second test of one behaviour, which this project's testing rule argues against.
- The comment above the fixed line is eleven lines for a one-line change. Every line of it is a why or a why-not that the code cannot carry - the two devices' deliberate divergence, and the rejected `text` cast - so it stays.

**Checked and clean, with the reason.** The four new goldens were read line by line: the SQL Server create does say `ntext` and its read does keep its cast, the PostgreSQL read is the bare column, and no other golden changed, which the corpus's own orphan check (a golden no case produces is a reported problem) backs up. The new live case follows the fixture's house pattern exactly, including the `finally` that drops the table through `DropTheTable`, whose not-reconciled arm is a `drop table if exists`; a leak would heal anyway, the fixture emptying its database at the start of a run. Documentation was read rather than assumed: the migration-note entry, its `pages.tsv` line and the `K51` row are all present, and the entry's `Look for` cell and its note that a catalog built before this change keeps the old map - the maps being catalog data - are accurate. No new build warning comes from either changed file.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors (and again after each of the review's own edits).

One ring wider than the implement stage's targeted set, run once, with `DATAPHOR_TEST_PGSQL` pointed at the local cluster:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build \
  --filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~DeviceRequiresAuthentication|FullyQualifiedName~DeferredDeviceStop"
```

**103 passed, 1 "skipped", 1 m 22 s.** The ring is both golden fixtures, the live PostgreSQL fixture, `DeviceColumnTypeMappingTests` (which is the other place the native `text` to `SQLDevice.SQLText` mapping is asserted, for both devices) and the remaining device fixtures of that project - the neighbourhood a regression from a device catalog change would show up in. The one reported as skipped is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design: its two recorded known-failure families matched and nothing new appeared, so the whole PostgreSQL device-coverage corpus ran against the real server with no new failure. No part command was run: the change is one device's catalog script and two test files, not something every script goes through.

The before/after re-measurement above ran the live case twice more either side of a solution build, and the live case and the PostgreSQL goldens were run once more after the fix was restored (7 passed).

Documentation checks: `python tools/docs-migration-notes/check_notes.py` - 304 entries on 26 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit. `python -m unittest discover -s tools/docs-migration-notes` - 9 tests, OK.

No pre-existing failure was met.
