description: Asking Dataphor to adopt one named table from a PostgreSQL database silently finds nothing when the table's name has capital letters in it, because the device looks for it under a lower-cased name. Make it look for both spellings, so a table the device created and a table a person created by hand are both found.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/Store.PGSQL/PGSQLStoreConnection.cs
repro: verified
----
## What is wrong

PostgreSQL folds an unquoted identifier to lower case and preserves a quoted one. The PostgreSQL device does both, in opposite directions.

**It creates** its tables with quoted identifiers, so a D4 table variable `Invoices` becomes a PostgreSQL table literally called `Invoices`. That is the shared emitter's doing - `EmitIdentifier` quotes every name - and it is visible in every golden under `tests/goldens/devices/PGSQL/`.

**It reads** a single named table by a lower-cased name. All three per-table reconciliation filters in `PostgreSQLDevice.cs` are built as `ToSQLIdentifier(tableVar).ToLower()`: `GetDeviceTablesExpression` (line 541), `GetDeviceIndexesExpression` (line 576) and `GetDeviceForeignKeysExpression` (line 615).

So a per-table reconciliation of a table whose name has a capital letter in it matches nothing, silently. The whole-device path passes no filter and is unaffected: it lists everything in the non-system schemas, mixed-case names included, which is why nothing noticed.

### Measured

Verified 2026-12-08 against PostgreSQL 16.2, by driving the built engine rather than through a fixture: a PostgreSQL device in `reconciliation { mode = { command }, master = device }`, a physical table created through it as `create table "MixedCaseProbe" ("ID" integer not null primary key, "Note" varchar(20))`, then

- `Reconcile('<device>', 'MixedCaseProbe')` - **no errors reported and no table variable created**. `System.BaseTableVars` has nothing matching afterwards. That is the whole symptom: a caller who spelled the native name exactly right is told nothing went wrong and nothing happened.
- `AvailableTables('<device>')` - returns `General.public.MixedCaseProbe`, so the table is plainly there and the whole-device path sees it.

The same device with only the *tables* filter corrected (through the device's own `DeviceTablesExpression` attribute, so no rebuild was needed) reconciles the table - and reconciles it **wrong**, which is the measurement that says all three filters have to change together. `Script` of the result:

```
key { .ID, .Note } tags { Storage.IsImposedKey = "true" }
```

The table's real primary key on `ID` was lost and the engine imposed a key over every column, because the *indexes* filter still lower-cased and returned no rows. A lower-case table reconciled through the same device for comparison keeps its real key: `key { .id } static tags { Storage.Name = "lowerprobe_pkey" }`.

### Where it is reached from

`SQLDevice.GetDeviceCatalog(process, serverCatalog, tableVar)` with a table variable, which is the per-table reconciliation. Three callers:

- The `Reconcile(device, tableName)` operator. `SystemReconcileNode` (`src/engine/DAE/Runtime.Instructions/SystemNodes.cs:1026`) resolves `tableName` in the catalog and, where nothing resolves, **synthesizes a table variable carrying the name the caller typed and no metadata**. So the name the device folds is the one the caller spelled, and the caller has no way to spell a mixed-case name that survives.
- The automatic reconciliation of an unresolved identifier, `Compiler.cs:1850`: on a device in `mode = { automatic }`, D4 that names a table the catalog does not have makes the engine try to adopt a table of that name from the default device. With this defect the adoption finds nothing and the script fails with *Unknown identifier* instead.
- `DeviceReconciliationScript(device, tableName, options)`, which resolves the name as a catalog identifier and emits the script rather than running it.

With `master = device` - the adoption direction - nothing destructive happens: `Device.Reconcile` iterates the *device* catalog, which comes back empty, so the result is a no-op. There is no path here that drops a table variable.

## Why the lower-casing is there

It is not a slip. A PostgreSQL schema a person wrote by hand has unquoted, therefore lower-case, names, and a deployment adopting such a schema needs exactly this fold: `ToSQLIdentifier` gives the D4 name in its own case, and lower-casing it is what matches `invoices` for a table variable called `Invoices`. That path works today and must keep working.

The catalog store has the same line for the same reason and **is right**: `PGSQLStoreConnection.HasTable` lower-cases before querying `PG_TABLES`, and the comment already at that site says why - every table that store creates is created unquoted, so `pg_tables` holds the folded name. **Do not change the store.** It also records the detail this fix needs: it folds with `ToLowerInvariant`, not `ToLower`, because on a Turkish or Azeri machine `ToLower()` turns an `I` into a dotless `i` and the fold then matches nothing. The device's three filters use plain `ToLower()` and have that bug too.

The SQL Server device is the precedent for the other half: its per-table filter is `and so.name = '{0}'` with `ToSQLIdentifier(tableVar)` **unfolded** (`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs`, in `GetDeviceTablesExpression`). Nothing there needs changing; this defect is PostgreSQL's alone.

## The fix

Match **either** spelling: the name as the deployment gave it, or that name folded to lower case. Those are exactly the two conventions this device deals in - what it writes itself, and what PostgreSQL does to an unquoted name someone else wrote - so both kinds of schema keep working and neither is favoured.

Build the filter once, in a private helper on `PostgreSQLDevice`, and call it from all three overrides. The three-fold duplication is why the defect is three defects, and collapsing it is the point of the change as much as the SQL is:

```csharp
private string TableNameFilter(string columnName, TableVar tableVar)
{
	if (tableVar == null)
		return String.Empty;
	string name = ToSQLIdentifier(tableVar);
	string folded = name.ToLowerInvariant();
	return
		name == folded
			? String.Format("and {0} = '{1}'", columnName, name)
			: String.Format("and {0} in ('{1}', '{2}')", columnName, name, folded);
}
```

The three call sites then pass the column each query filters on - `table_name` for the tables query, `tc.relname` for the indexes query, `tc.table_name` for the foreign-keys query - and the `tableVar == null` ternary at each site goes away with them.

`in ('<name>', '<folded>')` rather than `lower(<column>) = lower('<name>')`, deliberately: the narrow form matches the two spellings this device actually produces and expects, where a fully case-insensitive comparison would also adopt a table called `invOICes` and, on a schema holding several case-variants of one name, adopt all of them. A quoted upper-case table (`"INVOICES"`) is then still not matched by a D4 name of `Invoices`; that is a deployment spelling its `Storage.Name` tag, which this fix makes work for the first time, because the tag's value is what `ToSQLIdentifier` returns and the fold no longer destroys it.

**Two tables differing only in case are not ambiguous in practice, measured.** With both `"CasePair"` and `casepair` present, `Reconcile('<device>', 'CasePair')` adopts **both**, as two table variables named `…public.CasePair` and `…public.casepair`: D4 names are case-sensitive, each table variable carries its own `Storage.Name`, and selecting from each returns its own table's columns (`ID, Upper` and `id, lower` respectively). No error, nothing lost. Adopting the sibling nobody asked for is a surprise rather than a defect - worth a `NOTE:` at the helper, not a mechanism.

### What the foreign-keys filter can and cannot show

Fix it for consistency, but do not write a test for it: a foreign key cannot reconcile on the per-table path at all, whatever the case. `SQLDevice.GetDeviceForeignKeys` only builds a reference when **both** the source and the target table are in the device catalog (`deviceCatalog.Contains(sourceTableName)` / `…(targetTableName)`), and a per-table reconciliation puts one table there. The one shape that would work is a self-reference. That is a pre-existing property of the shared code, not something this ticket introduces or should change.

### Not in scope

A `Storage.Name` tag's value is interpolated into these filters without escaping, as it already is into every statement this device writes for that table. A tag value holding a quote is a deployment writing into its own database and the exposure is not new; leave it.

## The test

One case in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, which is where the reconciliation reproduction belongs: the fixture is gated on `DATAPHOR_TEST_PGSQL`, and CI sets that variable from a PostgreSQL service it starts (`.github/workflows/build.yml`), so the case runs on every push rather than only where a developer has a server.

The sibling case `TheDeviceReconcilesAColumnWithNoDeclaredLength` is the model, and its helpers do most of the work already: `ReconcileOneTable(nativeTableName)` and `FindReconciledTableVar(nativeTableName)` are general, and `ColumnByStorageName` finds a column by its storage tag.

The case creates a quoted mixed-case table through `SQLDevice.SQLExecute`, reconciles it by name, and asserts **the key**: a key over the one column the table declares its primary key on, with no `Storage.IsImposedKey` tag. That single assertion covers both halves of the fix - the table has to be found at all for a table variable to exist, and the indexes filter has to match for the key to be the real one rather than an imposed key over every column. Assert the table variable's columns too, so a failure says which half went wrong.

Three traps in writing it:

- **Quote the name in every statement the test sends to the server.** An unquoted `drop table if exists MixedCaseTest` folds and drops nothing, leaving the table behind for the next run to adopt.
- The fixture shares one database with the device-coverage corpus, so reconcile the one table by name and never the whole device - the reason the sibling case records.
- `DropTheUnboundedTable` is written for its one table; generalize it to take a native name (it is otherwise already generic) rather than copying it.

The sibling case's remarks call this ticket "an open question" and say the D4 name a reconciliation produces "is itself an open question (bug-pgsql-device-identifier-case)". Once this lands that is settled - the name is the native name as PostgreSQL holds it, schema-qualified; measured as `…public.MixedCaseProbe` above. Update that paragraph so it no longer sends a reader to a ticket that is gone.

## TODO

- Add the private `TableNameFilter(columnName, tableVar)` helper to `PostgreSQLDevice`, folding with `ToLowerInvariant` and collapsing to a plain equality when the name is already folded; add the `NOTE:` about a case-variant sibling being adopted alongside.
- Replace the filter argument in `GetDeviceTablesExpression`, `GetDeviceIndexesExpression` and `GetDeviceForeignKeysExpression` with a call to it, passing `table_name`, `tc.relname` and `tc.table_name` respectively, and delete the three `tableVar == null` ternaries it absorbs.
- Leave `src/engine/Store.PGSQL/PGSQLStoreConnection.cs` and the SQL Server device alone; both are already correct for their own reasons, recorded above.
- Preserve the file's bytes: `PostgreSQLDevice.cs` is UTF-8 with a byte-order mark and CRLF endings, its method signatures are indented with spaces and its method bodies with tabs. Do not reformat anything else in it.
- Add the live case to `LivePGSQLDeviceTest`: a quoted mixed-case table created through `SQLDevice.SQLExecute`, `ReconcileOneTable` by its native name, then assertions on the table variable's columns and on its key being the table's declared primary key with no `Storage.IsImposedKey` tag.
- Generalize `DropTheUnboundedTable` into a helper that takes a native table name, and quote the name in the `drop table if exists` it emits.
- Update the remarks of `TheDeviceReconcilesAColumnWithNoDeclaredLength` so they no longer describe the reconciled D4 name as an open question owned by this ticket.
- Add an entry to `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md` - the page for what a device makes of tables it did not create, 1,552 of its 4,000 words used as of 2026-12-08. Say that a per-table reconciliation on a PostgreSQL device now finds a table whose name has capital letters in it, where it used to find nothing and say nothing; that a lower-case schema adopted by a mixed-case D4 name still works unchanged; that a `Storage.Name` tag spelling a mixed-case name now works where the fold used to destroy it; and that where a schema holds two tables differing only in case, both are now adopted. `Look for` names `Reconcile`, `reconciliation`, `PostgreSQLDevice.PostgreSQLDevice` and `Storage.Name`. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests with a server: start a throwaway cluster from the installed PostgreSQL binaries, and run `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=<port>;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests" --logger "console;verbosity=normal"`. The new case must fail before the device change and pass after it; say so in the handoff, with the filter you used. Without a server the new case reports Ignored and proves nothing - do not hand off on that.
