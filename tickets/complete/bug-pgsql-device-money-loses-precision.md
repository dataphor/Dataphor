description: A money amount with more than two decimal places is no longer rounded when it is stored in a PostgreSQL database. The column it goes into, and the value sent to the server, both changed to a type that holds it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Table.AllTypes.sql, tests/goldens/devices/PGSQL/Table.Employee.sql, tests/goldens/devices/PGSQL/Table.Ledger.sql, tests/goldens/devices/PGSQL/DML.Insert.sql, docs/architecture/devices.md, docs/migration-notes/devices-and-connections/column-types-a-device-declares.md, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
repro: verified
----
## What landed

A D4 `Money` column on a PostgreSQL device was PostgreSQL's own `money`, which holds exactly two decimal places, and the value was sent as an `NpgsqlDbType.Money` parameter, which the driver rounds to two. Both ends are `decimal(28, 8)` now - the same PostgreSQL type the device already gives a D4 `Decimal` - so `$0.128` survives being stored and read back. The two sites had to move together: changing the column alone left the value rounded by the parameter.

Four of the six `System.Money` translation strings in `SystemCatalog.d4` moved with them. The string-to-`Money` direction casts to `decimal(28, 8)`, which keeps the precision and is the one place the device now accepts less than it did - a currency-formatted string such as `$1,234.57` no longer parses, and the string these maps are given is normally the engine's own plain-digit output. The `Money`-to-string direction casts *through* `money` on purpose: that cast is the rendering, and it is what keeps a pushed-down `ToString` producing character for character what the engine produces. `ToInteger(Money)` and `Round(Money)` were left alone and start working for nothing, both having translated to a `Round(money, integer)` that PostgreSQL has no function for.

The implementation is `ticket(implement): bug-pgsql-device-money-loses-precision`; what it measured, how, and the migration-notes cut it had to make first are recorded there.

## Review findings

### What was checked

The implement diff was read before the handoff summary. Build: `dotnet build Dataphor.slnx`, 0 errors. One test run, one ring wider than the implement stage's: the two golden fixtures, `DeviceColumnTypeMappingTests` and the whole of `LivePGSQLDeviceTest` against a live server - 82 passed, 1 "skipped", which is the corpus roll-up's `Assert.Warn`. That roll-up matters more than the count: the 1,180-case device-coverage corpus ran against a real server and matched **every** recorded known-failure family, with no family gone and none new, which is the regression check for `Money` comparison, arithmetic, division, `Avg`, `Sum`, `Min` and `Max`. Several of those cases carry sub-cent values and had been passing only because both sides of the comparison were rounded alike - the `Avg` case expecting `$0.822` from five amounts, and the comparison cases on `$0.255` against `$0.254`. They pass honestly now.

Every factual claim in the handoff was re-measured independently rather than taken on trust, on a throwaway PostgreSQL 16.2 cluster started from the installed binaries (`lc_monetary = English_United States.1252`, stopped and deleted afterwards): `select 0.128::money` is `$0.13`; `('$1,234.57')::decimal(28, 8)` is *invalid input syntax for type numeric*; `round(0.128::money, 2)` is *function round(money, integer) does not exist*; `((0.128::decimal(28,8))::money)::varchar` is `$0.13`. Every word count the handoff and `tools/docs-migration-notes/README.md` quote was re-measured and is exact (parent page 3,207, `d4-language.md` 3,963 and so still 37 short of the cap, the new child 1,348 before this review's addition). All four documentation gates pass, and the notes tooling's own nine tests pass.

Three things were read for defects and found sound. `PostgreSQLCommand`'s branch order is safe: `SQLMoneyType` derives from `SQLType` and not from `SQLNumericType`, so the `SQLNumericType` branch sitting above it cannot swallow a `money` parameter from the custom extension the kept branch exists for. `SQLDevice.ReconcileTable` compares column types through the device's own scalar type, so a catalog `Money` column and a `decimal(28, 8)` column on the server now agree and no spurious alter statement is produced - and a column an existing deployment left as `money` also compares equal, which is exactly why nothing alters it and why the failure arrives at query time, as the migration note says. And `PostgreSQLToMoney` in `PostgreSQLOperators.cs` still emits `Convert(money, …)`, which is T-SQL that no PostgreSQL server accepts, but all four `System.ToMoney` registrations have been commented out since before this work, so it is unreachable; left alone rather than widened into this ticket.

### Fixed in this pass

- **`docs/architecture/devices.md` still said a `Money` column holds PostgreSQL's two decimal places.** The one file the change should have touched and did not. Its closing clause now names the `Time` column as the one open representation decision and records this one as settled.
- **The migration-notes entry did not state the two boundaries that come of sharing a type with D4 `Decimal`.** An amount with more than eight decimal places is still rounded on the way in, silently - the fix moves the rounding from two places to eight rather than removing it (measured). And a `Money` column this device creates is reported by PostgreSQL as `numeric`, so reconciling it reads it back as a D4 `Decimal`: a deployment that builds its catalog by reconciling a schema the device itself created now gets `Decimal` columns where it used to get `Money`, and has to declare those columns in its own D4 to keep them `Money`. Both added to the entry, with `ReconcileMode` added to its `Look for` cell and the entry re-keyed in `pages.tsv`.
- **The same two facts as a `NOTE:` at `PostgreSQLMoney.InternalNativeDomainName`**, where the create-side choice is made. The create-side and import-side answers disagreeing is the theme of `bug-pgsql-device-boolean-column-is-an-integer`; this arm of it has nothing to fix, two D4 types mapping onto one PostgreSQL type being the whole of it, and the note says so to stop it being re-filed.
- **The declined per-column escape hatch had no record at the code site.** The fix-stage ticket weighed returning `SQLMoneyType` for a column carrying `Storage.DomainName = "money"` and declined it; the consequence - such a column is created `money` with a `numeric` parameter, so it rounds and cannot be compared at all - was documented in the migration note but nowhere a reviewer would meet it. A `NOTE: accepted tradeoff` now sits at `GetSQLType` with the revisit condition.

### Tripwire

**Rendering through `money` has a ceiling the column does not.** `money` is a 64-bit count of hundredths, so it reaches `$92,233,720,368,547,758.07`, where `decimal(28, 8)` reaches just under 10^20. An amount between the two is stored, compared and arithmetic'd without complaint and then fails *bigint out of range* the moment a pushed-down `ToString` or `ReadAsString` renders it. Measured on 16.2, both the boundary and the failure. Such an amount could not be stored at all before this change, so nothing that worked stopped working, and no ticket: parked as a `NOTE:` at the translation site in `SystemCatalog.d4`, which says what the answer would be if a deployment ever holds one.

### Ticket filed

One, at rung 2 of the architecture ladder rather than for anything wrong in this diff: `backlog/debt-device-values-are-only-compared-inside-the-database`. The class this bug was an instance of is that the device-coverage corpus compares a stored value *inside* the database, where a value the column altered is compared with a literal the same conversion altered identically, so a symmetric loss reads as a pass - which is precisely why the corpus case writing `$0.128` passed for years with `$0.13` in the column. Three defects of that shape have been found by hand on this device alone in the last month, each with a C# case of its own; the ticket proposes the general set - one awkward value per D4 scalar type, read into the engine and compared there - and states the honest argument against it, which is that `LiveDeviceTest` says in as many words that the corpus is deliberately the only oracle.

Nothing else reached the filing bar. The site-claim grep over the whole board found the per-type sibling tickets and nothing claiming that test.

### Judgement calls the handoff asked review to settle

- **`UseParametersForLiterals` kept.** The reason it was set is gone, and dropping it was measured safe, but it would only move `Query.Restrict.Comparison.sql` and `Query.Extend.sql` back to literal text for no behavioural gain while the device parameterizes everything else. The rewritten comment at the site says exactly this.
- **The two `Money`-to-string maps go on casting through `money`.** Kept. It is what makes a pushed-down `ToString` agree with the engine's, character for character; a plain `::varchar` would agree with neither side.
- **The 549-word entry kept**, not trimmed - the `alter table` statement and the loud-failure fact are the load-bearing parts and the rest is in line with the entry beside it. It is about 640 words now with the two boundaries added.
- **The child page's name and scope kept.** `column-types-a-device-declares.md` is where the boolean and time siblings belong too, and where a reader alters columns once rather than once per entry.

### Empty categories, and why

No correctness defect in the diff itself. Each of the two code sites and each of the six translation strings does what the fix ticket specified, and every behavioural claim behind them was re-measured here rather than reviewed by reading. No resource-cleanup or error-handling finding: the change adds no resource, and the one new test drops its table in a `finally`. No test was added or cut by this review - the new live case is the reproduction of the bug at the lowest layer that can see it, so it stays; a case for the rendering ceiling would be a test of PostgreSQL's own range, and a case for the reconciliation asymmetry has nothing to assert beyond what the code plainly does, with `debt-offline-device-reconciliation-tests` already owning the harness that would make such a case cheap.

### Still not proved, and one thing for the gardener

Only PostgreSQL 16.2 is reachable on this machine, so 13, 14 and 18 remain the fix ticket's figures from `device-pgsql-port`'s container runs; CI runs the live pass against its PostgreSQL 14 service, so the new case reports there. The two sibling tickets (`bug-pgsql-device-boolean-column-is-an-integer`, `bug-pgsql-device-time-is-timestamp`) are the same shape of change on the same device and both move `tests/goldens/devices/PGSQL/Table.AllTypes.sql`: regenerate rather than hand-merge. And the plan's `PGSQLDevice` row still lists `bug-pgsql-device-identifier-case` and `bug-pgsql-connection-discards-the-error-code` as findings although both have landed - left alone deliberately, since that cell reads as a record of what `device-pgsql-port` found rather than a live status board and no ticket owns it.

### Commands run

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py docs
python -m unittest discover -s tools/docs-migration-notes
```

Build 0 errors; the test run 82 passed, 0 failed, 1 warned; the four documentation gates 0 errors and the tooling's 9 tests green. The build and the test run came *after* the review's own source edits - a comment in `SystemCatalog.d4`, which is an embedded resource and so part of the device library, and two comments in `PostgreSQLTypes.cs` - so what was run is what is being handed on. The last edit after them was `docs/architecture/devices.md`, for which the documentation gates were re-run and nothing else needed to be.
