description: A table that already exists in a PostgreSQL database and has a true/false column used to be taken into Dataphor as a column nothing but a plain read worked on - every attempt to write it, search on it, join on it or total it failed against the database. The column is now left out of what Dataphor builds from that table, and named as left out, which is what this support already does for the other column types it cannot handle.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, docs/architecture/devices.md, docs/architecture/devices/postgresql-device.md, docs/README.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md, tickets/backlog/feat-pgsql-device-native-boolean-columns.md
repro: verified
difficulty: medium
----
## What changed

Two `case "boolean":` arms came out of `PostgreSQLDevice.cs` - one from `ShouldIncludeColumn`, one from `FindScalarType` - so a PostgreSQL `boolean` column of a schema the device adopts is now left out of the table variable instead of being mapped to a D4 `Boolean` the device could not write or compare. Nothing else in the device moved: the column it *creates* for a D4 `Boolean` is the `integer` it always was, and no statement, parameter, type map or error code changed. The whole behaviour change is which columns a reconciliation whose master is the device puts in a table variable it creates.

Both switches carry the reason as a comment. The filter's comment is the home for it (what `System.Boolean` maps to on this device, that the shared layer writes a D4 `Boolean` as the integer 0 or 1, that PostgreSQL converts neither way, and `feat-pgsql-device-native-boolean-columns` as where taking the column would come from); the mapping's is three lines saying there is deliberately no arm and pointing at the other. The filter comment's closing paragraph, which lists the names a PostgreSQL server can actually report and used to name `boolean` first, is corrected.

## What a reviewer should check, and how

**The exclusion mechanism, against a live server.** A cluster costs under a minute and is the only route that reaches this code; there is no Docker on this machine, so use the installed PostgreSQL 16 binaries:

```
initdb -D <scratch>/pgdata -U postgres --auth=trust -E UTF8          # C:\Program Files\PostgreSQL\16\bin
pg_ctl -D <scratch>/pgdata -o "-p 15432 -c listen_addresses=127.0.0.1" -l <scratch>/pg.log start
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceColumnTypeMappingTests"
pg_ctl -D <scratch>/pgdata -m fast stop
```

`pg_ctl start` never returns to an agent shell although the server is up in a second - launch it detached and read `pg.log` in a separate command. Stop the cluster before handing off.

**The cost this change accepts is the thing to weigh.** Before it, such a column could be read and ordered by; after it, the column is not there at all. That is deliberate - a column supporting 2 of 12 operations is a trap on a platform whose Frontend derives a form field per column and whose engine pushes restrictions down - and it is what the device already does for `time with time zone` and `timestamp with time zone`. The remedy a deployment has is a PostgreSQL view that casts the column (`select id, ok::integer as ok from flags`), which is in the migration note and the user's guide, with the measured caveat that the cast column reads and does not write.

**The claims to disbelieve and re-measure if any look wrong.** Everything quantitative in the new text was measured on this machine against PostgreSQL 16.2 rather than reasoned out: the ten-of-twelve failure count is the fix ticket's table (reproduced in its body); the exclusion tag's exact content is asserted by the new test case; and the view remedy's read-only half was measured directly with `psql` (`update flags_v set ok = 0` → *cannot update column "ok" of view "flags_v"*, `insert into flags_v (id, ok)` the same, both because PostgreSQL makes only a view column that is a plain reference to a base column writable).

## Tests

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceLeavesABooleanColumnOutAndSaysSo` (new) | The reproduction. A table created on the server directly - `id integer primary key`, `ok boolean not null`, `note varchar(10)` - reconciles with no error reported, the table variable exists, `id` and `note` adopt, the `ok` column is **not** on it, and `Storage.ExcludedColumns` is exactly `ok boolean`. Gated on `DATAPHOR_TEST_PGSQL`; drops its table in a `finally`. |
| `DeviceColumnTypeMappingTests` PGSQL case `boolean` (changed, not new) | `boolean` moved from `Mapped("boolean", "System.Boolean")` to `Excluded("boolean")`, so both switches are held to agreeing about it with no server. The `<para>` that used to explain the defect and name this ticket now says what the device does and why. |

**The new case was seen red before it was trusted green.** HEAD's two arms were put back in a scratch patch, the solution rebuilt, the one case run: *Failed - the device adopted the boolean column; TestFramework.Coverage.Base.public.booleancolumntest has id, ok, note.* The file was restored in a `finally` and the tree re-verified byte-clean (byte-order mark and CRLF intact, `git diff` showing only the intended hunks).

**One helper refactor came with it.** `ColumnByStorageName` now delegates to a new `FindColumnByStorageName`, which returns null instead of failing, because the new case's point is that a column is absent. No behaviour change for the two existing callers.

**No goldens moved**, as expected: `ShouldIncludeColumn` and `FindScalarType` are reconciliation only, and the translation goldens come from tables the fixtures declare in D4. `DeviceTranslationGoldenTests` was run to confirm it (12 of 12).

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 2 warnings, both pre-existing `CS0618` in `ApplicationTransactionTest.cs`, which this diff does not touch (they appear whenever the test project recompiles; a full rebuild of the solution reports its usual 203).

Tests, with a live PostgreSQL 16.2 cluster on port 15432:

- `--filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceColumnTypeMappingTests"` - **74 passed, 0 failed, 1 skipped**, 33 s.
- `--filter "FullyQualifiedName~DeviceTranslationGoldenTests"` - **12 passed**, 5 s.

The one skip is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design once the roll-up matches every recorded failure family, and VSTest reports a warning as a skip. It is not a regression and not new: that fixture passes its known-failure check and then reports the families. Its own corpus creates its tables through the device, so no case of it is touched by a reconciliation change.

Documentation gates, all 0 errors: `tools/docs-size-check/check_size.py` (52 files), `tools/docs-link-check/check_links.py` (4,215 links), `tools/docs-migration-notes/check_notes.py` (303 entries), and both tool test suites (9 and 9).

**Not run, deliberately:** anything needing a SQL Server (`MSSQLVersionMatrixTest` and the rest of `DATAPHOR_TEST_MSSQL`'s set), and the wider suite. The diff is one device library's reconciliation plus documentation - it touches no engine area, so no D4 coverage script covers it and widening to the part commands would buy nothing. One ring wider for review is the PostgreSQL neighbours: the two filters above, `DeviceTranslationGoldenTests`, and `PGSQLStoreContractTests|PGSQLStoreEnsureDatabaseTest` on the same cluster, which this stage did not run.

## Documentation, and where it went beyond the ticket

The ticket named three places. Four more were needed, and one of them is a page split - read this part before the diff.

**`docs/architecture/devices.md` had 15 words of headroom, not room.** The ticket said the page was "under the 1,500-word cap with room"; re-measured it was 1,485 of 1,500. `tools/docs-size-check/README.md` already recorded it as one of five architecture pages "with no room for a sentence, so the next ticket with text for one of them splits it first", and `tickets/complete/bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device.md` parked its own needed sentence on exactly this page for exactly this reason, saying the split "which the project's hierarchy rule requires" would fall to "whoever lands next there". So the page is split, in the shape both documentation sets already use and that the tool's README prescribes - a parent beside a folder of the same name:

- `docs/architecture/devices/postgresql-device.md` (new, 628 words) holds the PostgreSQL-device paragraph, moved byte-for-byte but for its one relative link gaining a level, with this ticket's decision appended to the run of settled representation decisions it ends with.
- `docs/architecture/devices.md` (now 1,082 words) keeps everything else and gains a one-sentence pointer. That leaves 418 words of headroom, which is what the two parked sentences above need.
- `docs/README.md` gains the child as an indented sub-bullet, as `frontend/layout.md` and `high-resolution-dataphoria/plan-diagram.md` are listed.
- `tools/docs-size-check/README.md`'s headroom `NOTE:` drops `devices.md` from the no-room list and records what the split bought, so the next ticket reading that list is not sent to a page that has already been split.

**Three citations of the moved sentence were repointed** at the child page: the comment in `PostgreSQLDevice.cs`, the `<remarks>` in `DeviceColumnTypeMappingTests.cs`, and the body of `tickets/backlog/feat-pgsql-device-native-boolean-columns.md`, which quotes it as the decision it proposes revisiting. Nothing else in the tree links to the moved text.

The three places the ticket named:

- **`docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`** - one entry, with the measured failure list, the `Storage.ExcludedColumns` content, the `nothing literal - ...` `Look for` cell the ticket asked for, and the view remedy with its measured read-only caveat in the *What to do* cell. `tools/docs-migration-notes/pages.tsv` gains the matching assignment line (the checker requires one and names the key).
- **`docs/architecture/devices/postgresql-device.md`** - the decision, as the third settled representation decision, saying explicitly that it was never in the corpus-failure list because the corpus does not reach it.
- **`docs/modernization-plan.md#ws7-devices-and-libraries`** - the `PGSQLDevice` row's boolean sentence, which settled the device/store disagreement and left this half open, now settles this half too and records why registering `PostgreSQLBoolean` was measured and rejected.

**`docs/users-guide/dataphor-service.md` needed three edits the ticket did not name**, all in *Adopting a PostgreSQL schema the device did not create*:

- Its list of mapped types named `boolean` first. Corrected, with a paragraph on why this one exclusion is different from the time-zone ones, and the `::integer` view remedy added beside the `timestamptz` one with the read-only caveat.
- Its opening said "nothing below was measured against a server". That was already untrue of two statements and is now untrue of three, so it names which three are measured and says the rest is read out of the code.
- **A stale sentence met along the way, fixed:** it told a reader that an unbounded `character varying` column "arrives with a length of zero" and to work around it "until that is fixed". That was fixed by `bug-device-reconciled-length-is-not-a-character-count` - the column reports no bound and `LivePGSQLDeviceTest.TheDeviceReconcilesAColumnWithNoDeclaredLength` has passed against a live server since 8 December 2026, including in this stage's run. That ticket updated this page's SQL Server half and missed this paragraph. The sentence is now the measured behaviour; the paragraph lost its "two things to expect" framing and keeps the `double precision` one.

## Gaps and loose ends, honestly

- **A table variable already in a catalog keeps its boolean column.** A reconciliation brings an existing table variable's columns, keys and orders up to date and never its metadata, and `SQLDevice`'s exclusion path only writes the tag on a table variable it creates. So a deployment that reconciled such a table before this change still has the broken column and no tag naming it; the migration note says so and says the remedy is to drop the table variable and reconcile again. Nothing automates that, and nothing warns about it. Whether that is enough is a judgement a reviewer may disagree with.
- **`PostgreSQLBoolean` is still in `PostgreSQLTypes.cs`, still unreachable.** Untouched on purpose: it is the `feat-` ticket's material, and the architecture page says what it is.
- **`tickets/blocked/device-pushdown-comparison-and-order-semantics.md` carries a now-stale parenthetical** saying `devices.md` "is at 1,336 of its 1,500-word cap, so something there has to give or the page has to split". The split has happened and its proposed text now fits. Not edited, because `blocked/` is the human's inbox and its text is a proposal awaiting a decision rather than a record to maintain. A reviewer who thinks the note should be corrected can do it in a line.
- **`tickets/complete/bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device.md` parked a sentence for `devices.md` behind this split**, carried as a *Records to update* item on `tickets/fix/bug-a-table-copied-from-a-query-cannot-be-created-in-a-device.md`. The headroom it was waiting for exists now. Left to that ticket.
- **No tripwires parked, and nothing filed.** There is one `NOTE:` already at the exclusion site in `SQLDevice.cs` about the tag's value growing with the number of excluded columns; this change adds at most one entry per table and does not trip it.
