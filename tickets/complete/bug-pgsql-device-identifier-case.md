description: Asking Dataphor to adopt one named table from a PostgreSQL database used to silently find nothing when the table's name had capital letters in it. It now looks for both spellings, so a table the device created and a table a person created by hand are both found.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, tools/docs-migration-notes/pages.tsv
----
# Complete: a PostgreSQL device finds a mixed-case table when asked to adopt it by name

## What landed

All three of the PostgreSQL device's per-table reconciliation filters matched the D4 name folded to lower case, so a per-table reconciliation of a table whose native name has a capital letter in it matched nothing in any of them - silently, with no error and no table variable. `Reconcile` reported success and created nothing, the automatic adoption of an unresolved identifier failed its script with *Unknown identifier* instead, and `DeviceReconciliationScript` emitted an empty script. Because the device creates its own tables with quoted identifiers, the tables this reached included every table the device had made itself from a mixed-case D4 name.

The three ternaries are now one private helper, `PostgreSQLDevice.TableNameFilter(columnName, tableVar)` (`ticket(implement): bug-pgsql-device-identifier-case`), which matches either of the two spellings this device deals in: the name as `ToSQLIdentifier` returns it, and that name folded with `ToLowerInvariant`. A name already folded collapses to a plain equality; otherwise it emits `and <column> in ('<name>', '<folded>')`. The three call sites pass `table_name`, `tc.relname` and `tc.table_name`.

Deliberately narrow rather than a case-insensitive comparison: `in` over the two spellings matches what this device writes and what PostgreSQL does to an unquoted name someone else wrote, and nothing else. A table quoted in some third case - `"INVOICES"` against a D4 name of `Invoices` - is still unmatched; the route for that is a `Storage.Name` tag, whose value the fold used to destroy and which now survives. The alternative was rejected because it would also adopt `invOICes` and would adopt every case-variant of one name at once.

Left alone, both already correct for their own recorded reasons: `src/engine/Store.PGSQL/PGSQLStoreConnection.cs` (its tables are created unquoted, so `pg_tables` holds the folded name) and the SQL Server device, whose four per-table filters never folded.

One behaviour change a deployment can see, parked as a `NOTE:` at the helper and stated in the migration-notes entry: where a schema holds two tables differing only in case, reconciling either adopts both, as two table variables each carrying its own `Storage.Name`. Measured; nothing is lost and no error is raised.

### Test

One case added, the bug's reproduction at the only layer that shows it: `LivePGSQLDeviceTest.TheDeviceReconcilesATableWhoseNameHasCapitalLetters`. It creates a quoted mixed-case table with a quoted mixed-case primary-key column and a second column, reconciles that one table by its native name, and asserts the columns by `Storage.Name` and then the key - exactly one key, no `Storage.IsImposedKey` tag, one column, that column being the reconciled key column. The implement stage measured that single key assertion to be load-bearing: on a tree with only the tables filter corrected, the table reconciles with an imposed key over every column, so the indexes filter had to change with it.

`DropTheUnboundedTable()` became `DropTheTable(string nativeTableName)` and its `drop table if exists` now quotes the name, and two stale comments in the fixture were corrected.

## Review findings

### What was checked

The implement diff was read before the handoff. Helper correctness: the ordinal `==` (right here - a culture-sensitive compare would be wrong), `ToLowerInvariant` rather than `ToLower`, the null guard, and each of the three column names against its own query's range variable - `information_schema.columns.table_name`, `pg_class tc.relname` and `information_schema.table_constraints tc.table_name`. All three correct.

No fourth folded site: a grep for `ToLower` over the PostgreSQL device, the SQL Server device and the PostgreSQL store leaves only the two `domainName.ToLower()` switches (import type names, not identifiers), the `bool.ToString().ToLower()` registration-script arguments, and `PGSQLStoreConnection.HasTable`, which the ticket correctly left alone. The SQL Server device's four per-table filters were read and all interpolate `ToSQLIdentifier(tableVar)` unfolded, confirming that half of the ticket's claim.

Re-adoption is idempotent: the created table variable carries `Storage.Name`, so `ToSQLIdentifier` returns the native name on the next reconciliation and the filter is stable. Nothing else in the tree pins the three catalog query texts - `tests/` and `tests/goldens` were grepped for `information_schema` and `relname` - so no golden or no-server fixture needed updating with them. Source hygiene held: both edited `.cs` files are still UTF-8 with a byte-order mark, CRLF throughout and ASCII-only, and `PostgreSQLDevice.cs` is 672 lines.

### Found and fixed in this pass

- **Two sentences on the migration-notes page the change touches were left false by this commit's own live run.** The `four more column types` entry ended *no reconciliation against a live PostgreSQL server has been run* and the `text column adopted` entry ended *the PostgreSQL half has a test case that needs a live server and has not yet been run against one* - the second flatly contradicted by the same commit, which ran that case against PostgreSQL 16.2 and updated the test file to say so. The implement handoff flagged both and left them as another ticket's entries. Both corrected narrowly: the first now says no reconciliation *of a column of one of these four types* has been run, which is still true and is what it meant; the second now records the PostgreSQL 16.2 measurement. Editing a `Change` cell rehashes its `pages.tsv` key, so both keys were updated with it (`47483f960a56`, `16848db5204e`).
- **The helper's `<summary>` named only one of the two SQL shapes it emits** - the equality form, where the interesting form is the `in` list. Reworded.

### Found and not fixed, with the reason

- `SQLDevice.GetDeviceIndexes` and `GetDeviceForeignKeys` look the table up as `deviceCatalog[GetServerTableName(...)]`, an indexer that throws where the indexes query returns a table the tables query did not. The two queries read different catalogs with different privilege filtering (`pg_class` is not filtered, `information_schema.columns` is), so that divergence exists. Not parked as a tripwire and not filed: it is reachable identically with the old single-folded-name filter - which is the common case, a deployment whose D4 names are already lower case - so the two-spelling list does not widen it qualitatively, and no case that reaches it was measured. The site is in shared code outside this diff.
- The SQL Server device repeats the same per-table ternary four times, the duplication whose PostgreSQL twin this ticket collapsed. No defect there - unfolded is correct for that device - so it is below the filing bar, and a ticket to tidy it would serve no release anchor.
- No ticket was filed and no new tripwire added; the one tripwire this work needed is the `NOTE:` the implement stage placed at the helper.

### Tests

- **Cut: none.** Both reconciliation cases in the fixture assert behaviour a deployment meets - a column that will take a value, a key that is the table's own - rather than restating the implementation, and neither mocks anything.
- **Added: none.** One was considered, for the `Storage.Name`-tag route the migration-notes entry advertises as newly working, and declined: with a tag present the only difference is `ToSQLIdentifier` returning the tag's value instead of the D4 name, which is pre-existing shared behaviour on the same single branch the new case already exercises. The test would pin `MetaData.GetTag`, not this change.
- The new case's failing-before/passing-after was measured by the implement stage, in a scratchpad worktree at the fix-stage commit; it was not re-measured here.

### What was run

`dotnet build Dataphor.slnx` - 0 errors, 203 warnings, all pre-existing.

Review's one-ring-wider set, once, against a throwaway trust-auth PostgreSQL 16.2 cluster on port 15460 with `DATAPHOR_TEST_PGSQL` set:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~PGSQLStoreContractTests|FullyQualifiedName~PGSQLStoreEnsureDatabaseTest"
```

**92 passed, 1 skipped, 43 s.** Wider than the implement stage's filter by the two PostgreSQL store fixtures - the ticket deliberately left `PGSQLStoreConnection` alone, so a regression there is exactly what the ring is for - and by `DeviceColumnTypeMappingTests`, the no-server fixture covering the same reconciliation column mapping.

The one skip is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design when the corpus roll-up matches its recorded known-failure families. Checked rather than taken on trust: the roll-up is exactly cases 786 to 793 and every one of them matches the recorded `bug-pgsql-device-time-is-timestamp` pattern. That is this fixture's normal green, not a new failure, and nothing was skipped or loosened to get it.

Docs tooling: `python tools/docs-migration-notes/check_notes.py` - 288 entries on 24 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 48 files, 0 over the limit. `python -m unittest discover -s tools/docs-migration-notes` - 9 tests, OK.

The cluster was stopped and its data directory removed.
