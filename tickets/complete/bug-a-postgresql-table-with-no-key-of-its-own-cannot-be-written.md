description: Dataphor can now add, change and remove rows in a PostgreSQL table it took over from an existing database when that table has no rule saying which of its columns identify a row. Every such write used to fail with an error from the server; reading always worked and is unchanged.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/DML.Insert.ImposedKey.sql, tests/goldens/devices/MSSQL/DML.Insert.ImposedKey.sql, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, tools/docs-migration-notes/pages.tsv, AGENTS.md, docs/modernization-plan.md, tickets/blocked/device-adopted-key-leaves-out-deferred-columns.md
repro: verified
----
Landed in `ticket(implement): bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written`; this page adds the review pass.

## What landed

A SQL table that declares no unique index still has to be given a key when a device adopts it, D4 having no table without one, so the reconciliation imposes one over every column and tags it `Storage.IsImposedKey` - and the shared SQL layer then reads such a table with `select distinct`, so that the imposed key is true of what the engine sees. On PostgreSQL every write to such a table failed: before a write the engine checks that key, which opens the same de-duplicating select with a row-locking clause on it, and PostgreSQL accepts no statement that both de-duplicates and locks.

**The gate.** `TSQLTextEmitter.EmitSelectExpression` (`libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs`) now calls `EmitForClause` only where a new `CanCarryLockingClause` says the select can carry one: no `distinct` on the select clause, no group clause, no having clause. The emitter rather than the translation site because it is the one place that sees the finished select - `distinct` can be set on a retrieve's own select after the retrieve set the locking clause, by `SQLProject` and by `SQLJoin`'s semi-join arm.

**Two NOTEs, no further behaviour.** The stale `NOTE` at the `ForSpecifier.Update` line of `PostgreSQLRetrieve.Translate` asked the two questions the fix stage's measurements answered and now carries the answers; a new one at `SQLTable`'s constructor (`libraries/SQLDevice/Source/SQLDevice.cs`) says that the rebuilt statement's select is a plain `Language.SQL.SelectExpression` and so carries none of a dialect's own clauses, with the locking clause as the live case.

## Measured

**The live case, both ways**, against a throwaway PostgreSQL 16.2 cluster. Before - the device assembly built from a worktree at `81972578` and swapped into the runtime layout - the case fails on the insert with *Exceptions occurred while attempting to validate insert transition* carrying `0A000: FOR UPDATE is not allowed with DISTINCT clause`. After, it passes.

**What the server received.** With `log_statement = 'all'`, the 19 statements naming the table in one run carry no locking clause anywhere: the key check goes out as `select case when not(exists((select distinct * from "public"."nokeytest" as "T1" where ...)))`, the three writes as plain `insert`, `update` and `delete`. In that same run 1,850 statements still carried `for update` - every table that has a key of its own, so whose select carries no `distinct` - and **zero** carried both. That is what says the clause is dropped only where it could not have been printed.

**Nothing was given up.** Where the key is absent - the case where the insert proceeds - the select returns no rows, and PostgreSQL locks only rows a query returns, so the clause locked nothing and two sessions were measured landing the same key through it. Where the key is present it did lock the rows, but the key check then refuses the write anyway. The key is still enforced, by the engine, with that same de-duplicating select.

**The SQL Server device is untouched**, and measured rather than assumed by the fix stage: it writes the same intent as an `(updlock)` hint on the table reference, which SQL Server accepts beside `distinct`.

## Tests

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn` | The reproduction, which needs a server. A server-created table with no unique index, reconciled by name: it adopts with one `Storage.IsImposedKey` key, reads both rows, takes an insert, refuses the same insert again through the engine's own key check, takes an update and a delete. Dropped in a `finally`, `Assert.Ignore` where `DATAPHOR_TEST_PGSQL` is unset. |
| `DeviceTranslationGoldenTests` case `DML.Insert.ImposedKey` | The statement text for both devices with no server: the PostgreSQL golden shows `distinct` with **no** locking clause, the SQL Server golden `distinct` beside `(updlock)`. The pair is what says the correction belongs to the one device. |

No existing golden moved: every other table in the corpus has a key of its own, so no other select is `distinct`.

## Review findings

The implement diff was read first, then the handoff. Everything below was read in the code, and run where it says measured.

**The one finding that outlives this ticket, parked on the decision that already owns it (no code change).**

- **This change removes the only thing that was making an open, undecided unsoundness loud on PostgreSQL, and neither stage recorded that.** `tickets/blocked/device-adopted-key-leaves-out-deferred-columns` is a human's open decision about the imposed key, and it said so in advance: a table with no unique index of its own **and** a large text or binary column adopts with a key over fewer columns than the read de-duplicates on - `SQLDevice.GetDeviceCatalog`'s imposing loop skips every `Storage.Deferred` column, measured there as a table `(id integer, note text)` adopting as `key { id }` and reading both of its two rows with `id = 1` - so the key the engine acts on is not true of the rows it reads. Every write to such a table used to fail on PostgreSQL for exactly the reason this ticket fixed, and that failure is what hid it. Two consequences were recorded rather than decided, because the choice is the owner's and the code site already carries the measurement in a `NOTE:`. The blocked ticket's "today on PostgreSQL that is masked" paragraph was false as written and now says when the masking ended and by which commit, and its closing "if nothing is decided" sentence no longer speaks of a chance that has already gone. The migration-note entry this change added said only that writes now work; it now also names that shape, what the imposed key costs it, and the two one-statement remedies (a unique index of its own, or a view casting the large column to a bounded type). **Not filed as a ticket**: the decision is on the board already, and the Nth instance of a class with an open ticket is evidence, not a new ticket.

**Fixed in this pass (minor).**

- **The emitter's `NOTE` claimed more than it could.** It said the aggregate and `union` shapes - two of the five the fix stage measured PostgreSQL refusing a locking clause beside - are "unreachable rather than allowed" because "nothing in this device sets a locking clause on an aggregate select or on a union". That is the same reasoning the NOTE itself rejects three lines earlier for `distinct`, and it does not hold: `SQLAggregate` reuses the retrieve's own select expression, and for a scalar aggregate it puts the aggregate call in the select clause and adds no group clause, so all three of the gate's conditions pass; `SQLUnion` makes that same select the first arm of its union. What actually keeps both shapes off a server today is narrower, and is the fact the fix stage measured and the `SQLTable` NOTE records: the clause survives only where the translation nests the select inside a larger statement, and the only such place today is the key check in front of a write, whose select is a restricted retrieve over one table. Measured, as the corrected NOTE now says: `for update` appears in exactly the two insert key-check goldens of `tests/goldens/devices/PGSQL` and nowhere else in the 42-case corpus. The NOTE now carries the true reason and, as a tripwire, the three shapes this gate cannot see - an aggregate call in the select list, a union it is an arm of, and a `distinct` sub-query below it in the from clause, each of which PostgreSQL refuses a locking clause beside.

- **AGENTS.md's live-fixture figures were left behind by the new case.** The `LivePGSQLDeviceTest` bullet said "fifteen more cases ... and five reconciliation cases (16 cases)" - already one behind before this change, `ARefusedQueryLeavesTheSessionUsable` never having been in the list - and the skip paragraph's "(8 and 17 ...)" did not say what it counted, which is why one number read right and the other did not. Both are re-measured and the counting rule is stated: `grep -c '[Test]'` is 9 over `LiveDeviceTest` and 18 over `LivePGSQLDeviceTest`, less the corpus case of each, which is Skipped either way, giving the 8 and 17 the paragraph quotes. The corpus-size figures the implement stage did re-measure check out: 42 `new TranslationCase`, and 42 goldens in each device's folder, in AGENTS.md and in `docs/modernization-plan.md`.

**Recorded as a tripwire rather than filed.** The three ungated shapes above, at the gate itself - they need an updateable isolated retrieve under a union or an aggregate, nested inside a larger statement, which nothing produces today and which was not measured against a server. Filing a ticket for a shape that cannot be reached and has not been measured would queue work that may never exist; the NOTE says what would trip it and that widening the gate needs a server.

**Checked and judged sound, with the reason, rather than filed.**

- **The `String(20)` the new golden records for the key-check parameter over a column declared `Storage.Length = "10"`**, which the handoff flagged as pre-existing and unexplained. It is: `SQLDevice.FromScalar` builds a translated expression's parameter with `GetSQLParameterType()` and no metadata, so every string parameter in a pushed-down expression is declared at `SQLString`'s default of 20, while the insert, update and delete statements use `GetSQLParameterType(column)` and get the column's own width. It cannot truncate a value, for a reason outside this diff: `DotNetCommand.SetParameters` grows a string parameter's declared size to the value's own length at bind time, the backstop `bug-binary-parameter-trims-an-over-long-value` is filed about the missing half of. So a key over a string column wider than 20 compares the whole value. No defect, nothing filed. (That backstop's own NOTE says "a device declares the column's width ... so a value that fits the column never reaches it", which is not true of this path; left alone, being outside the diff and harmless.)
- **The gate in the emitter rather than at the translation site.** The right call, and the two NOTEs put the measurement at both ends. A gate at `PostgreSQLRetrieve` would close only the route measured today and leave `SQLProject` and `SQLJoin`'s semi-join arm to fail the same way.
- **`CanCarryLockingClause` is `protected virtual` with nothing overriding it.** It matches `EmitForClause` immediately below it in the same class; making it `private` would be a different call, not a correction.
- **The duplicate-insert assertion is on message text (`already has a row`) rather than on the engine's key-violation error code.** The text is what distinguishes the engine's refusal from the server's, which is the whole point of that assertion - the server's refusal would say `FOR UPDATE is not allowed with DISTINCT clause` - and the fixture's siblings assert text. A code would be stabler and is what the project's rules prefer for a *compatibility* assertion; this one is not asserting a compatibility surface.
- **The live case walks four writes where two broke.** The delete and the read never failed; both are in the case so a later change to this gate cannot quietly cost them. Worth the two extra statements in a case that already needs a server.
- **Resource cleanup and isolation in the new case.** The table is created outside the `try` and dropped in a `finally` through the fixture's own `DropTheTable`, which drops the D4 table variable where the reconciliation made one and the server's table directly where it did not - so a failed run leaves nothing for the next one to adopt. One table reconciled by name rather than the whole device, as its siblings do, because the fixture shares one database with the device-coverage corpus.
- **Comment volume.** The emitter's `NOTE` is now 23 lines over a 5-line method, which is within this tree's idiom rather than over it: every paragraph says something the code cannot - what a server refuses, why the gate is here and not at the one place that sets the clause, and what the gate does not see. `Emitter.cs` is 143 lines.
- **Tests: none cut, none added.** The live case is the reproduction at the lowest layer that shows it (the defect was the server's refusal), and the golden pair is the no-server net; neither restates the implementation nor verifies a mock. Nothing in the diff left a contract unverified that a new test would pin.

**Filed.** Nothing. The one finding with a life beyond this ticket belongs to a decision already in `blocked/`, and the rest was fixed here or recorded at its site.

## Commands run

```
dotnet build Dataphor.slnx                                                       # 0 errors, 203 warnings (the standing set)
DATAPHOR_TEST_PGSQL=... DATAPHOR_TEST_MSSQL=... dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~LiveDeviceTest|Name=Devices|Name=SerializationDevices" \
  --logger "console;verbosity=normal"                                            # 43 tests, 41 passed, 2 skipped, 3 m 48 s
python tools/docs-migration-notes/check_notes.py                                 # 318 entries on 30 pages, 0 errors
python tools/docs-size-check/check_size.py                                       # 56 files, 0 over the limit
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt   # 4,246 links, 0 errors
```

One ring wider than the implement stage's set and run once, after the review's own fixes: its two fixtures (both golden subclasses and the live PostgreSQL one) plus the neighbours a regression would show up in - `LiveDeviceTest`, the SQL Server live sibling that shares `libraries/SQLDevice`, and the `Devices` and `SerializationDevices` coverage scripts. Against a throwaway PostgreSQL 16.2 cluster (`initdb`, trust authentication, port 15432, stopped and deleted afterwards) and SQL Server 2016 LocalDB. The two skips are the corpus roll-up case of each live fixture, which reports its roll-up as an NUnit warning the console prints as `Skipped`; **both roll-ups matched AGENTS.md's recorded figures exactly** - SQL Server 962 applicable, 62 failed; PostgreSQL 936 applicable, 166 failed - which is the regression check on the device layer. `DeviceColumnTypeMappingTests` and `DeviceMapComparison` read type maps, which this diff does not touch, so they were left out.

Editing the `Look for` cell of the migration-note entry changed the entry's content key, so `tools/docs-migration-notes/pages.tsv` carries the new key; `check_notes.py` catches that mismatch and did.

**No pre-existing failure was met.** Nothing was written to `tickets/.pre-existing-error.md`. The corpus roll-ups' own failures are the recorded families above and cannot be reached by this diff: every table in that corpus has a key of its own.

## Where the records are

- The measured list of what PostgreSQL 16.2 refuses a locking clause beside, and what this gate does and does not see: the `NOTE` at `TSQLTextEmitter.CanCarryLockingClause`.
- Why the clause is set at all, what it locks and what it does not: the `NOTE` at `PostgreSQLRetrieve.Translate`.
- Why a top-level cursor never carries it: the `NOTE` at `SQLTable`'s constructor.
- What a deployment sees: the entry on `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`.
- The undecided question this change makes live on both devices: `tickets/blocked/device-adopted-key-leaves-out-deferred-columns`.
