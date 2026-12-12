description: Comparing two pieces of text while ignoring their capitalisation gave the wrong answer when the comparison was handed to a PostgreSQL database. It folds case properly now, and the record of which remaining test failures belong to whom has been re-measured and re-attributed.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Restrict.CompareText.sql, tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/architecture/devices/postgresql-device.md, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, AGENTS.md, tickets/fix/bug-mssql-device-operator-coverage-failures.md, tickets/blocked/device-pushdown-comparison-and-order-semantics.md
----
# The PostgreSQL device's CompareText folds case, and the corpus record is re-attributed - landed

## What changed

One map in `libraries/PGSQLDevice/Source/SystemCatalog.d4`. D4 has two text comparisons: `iCompare` and its relatives are ordinal and case-sensitive, and `CompareText` is ordinal *ignoring case* (the engine's `StringCompareTextNode` is `String.Compare(..., StringComparison.OrdinalIgnoreCase)`, and `tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` states the rule and pins it on the engine). The device mapped `System.CompareText(System.String, System.String)` onto `SQLDevice.SQLCompare` - the plain comparison, which the database answers with its own collation - so a `CompareText` the device evaluated did not ignore case at all.

| | was | is now |
|---|---|---|
| the map | `class "SQLDevice.SQLCompare"` | `Storage.TranslationString = "(case when lower({0}) = lower({1}) then 0 when lower({0}) < lower({1}) then -1 when lower({0}) > lower({1}) then 1 else null end)"` |
| the SQL, column against column | `case when "T1"."String1" = "T1"."String2" then 0 when ... end` | the same case expression with `lower(...)` on each side of each comparison |
| the SQL, column against a literal | the same, with `'ALPHORA'` | `lower("T1"."Name") = lower('ALPHORA')`, and so on |

The translation string is `SQLCompare`'s own case expression including its `else null`, so nil propagation is unchanged. Device-coverage check 101 - the five-row `CompareText` case - passes now; the row that was failing is `CompareText("Alphora", "ALPHORA")`, which the device answered -1 and now answers 0. Nothing was edited in the corpus.

## Tests

| test | what it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceComparesTextIgnoringCase` | the reproduction: a `CompareText` the PostgreSQL device evaluates over two spellings differing only in case answers what the engine answers. Shown failing against the pre-fix assembly by the implement stage. |
| `DeviceTranslationGoldenTests` case `Query.Restrict.CompareText`, one golden per device | that the device still *pushes* `CompareText` into the server, and the exact SQL it pushes - without which the live case could pass against a device that had stopped translating the operator, because the engine's answer is what that case compares against. The SQL Server golden records that device's **unfolded** shape, which is an arm of `bug-mssql-device-operator-coverage-failures`. |

## The record half

The fixture's own record of what the device-coverage corpus still fails was re-measured and re-attributed, now that the two prereq tickets have landed:

- **`KnownFailureFamilies` no longer names this slug.** Its one `failed to throw on ` entry was split in two, because its two halves have different owners: 19 range-overflow cases to `device-pushdown-comparison-and-order-semantics`, and 10 boundary-and-rounding cases to `device-corpus-expectations-the-engine-contradicts`. The union of the two narrower patterns is the same 29 cases (verified in review against the run's own roll-up), so this is re-pointing and not pattern-adding.
- **The `GroupName` family moved** from `test-pre-3-1-scripts-policy` to `device-corpus-expectations-the-engine-contradicts`, which already lists cases 366 and 371 in its own table.
- **The roll-up numbers were re-measured** in the fixture's `<remarks>`, in `AGENTS.md` and in `docs/users-guide/dataphor-service.md`: 936 applicable (210 Type, 726 Operator), 770 pass, 166 fail (3 Type, 163 Operator); 104 cascade, 59 remaining, partitioned 34 corpus-side + 22 blocked pushdown + 3 whose device defect is fixed and whose expectation is the corpus's as well.
- **`LiveDeviceTest`'s cross-reference** was repointed from this slug to the two blocked tickets that now hold the conclusions.

## What else was touched

- **A migration-notes entry** on `docs/migration-notes/devices-and-connections/the-postgresql-device.md` with its `pages.tsv` line: an application can notice this, because a restriction or a join on `CompareText` over a device table that used to find nothing now finds rows.
- **An arm on `tickets/fix/bug-mssql-device-operator-coverage-failures`**, which has the same wrong map twice (for `String` and for `IString`): it carries the shape adopted here, the index cost, and the fact that folding fixes equality and nothing else. The SQL Server map itself was deliberately not touched.
- **Two stale counts corrected** - `AGENTS.md`'s golden-corpus size and the plan's goldens-per-device figure, both 41 as measured, each now carrying the command rather than only the number.

## Known limits

- **The sign still disagrees with the engine for text that differs by more than case**, before and after this change identically: `CompareText('A_B', 'ab')` is 29 in the engine, which compares the underscore with `B` by character code, and -1 on the device, whose collation puts the underscore before any letter. Folding fixes equality; the ordering is the database's collation. That belongs to `device-pushdown-comparison-and-order-semantics`.
- **One server, one collation.** Everything live was measured on PostgreSQL 16.2 on a trust-authentication cluster whose `initdb` locale is `English_United States.1252`. A database created with a different locale or an ICU provider could fold differently for non-ASCII text.
- **The corpus's `NegativeTest` still cannot see a refusal raised when a row is read**, which is why 19 range checks report "failed to throw" against a device that does refuse the value the moment a row reaches the engine.
- **`Max(String)` and `Min(String)` in the engine ignore case where every other D4 String comparison does not**, so no collation choice lets a device reproduce D4's `Max(String)`. Untouched; an arm of the pushdown ticket.
- **No `IString` map was changed on this device because it has none** (`grep -n IString libraries/PGSQLDevice/Source/SystemCatalog.d4` returns nothing).

## Review findings

The implement-stage diff is `ticket(implement): bug-pgsql-device-operator-coverage-failures`, read before the handoff summary. Everything live was then re-measured independently against a fresh scratch PostgreSQL 16.2 cluster (`initdb` with trust authentication, port 15432), not against the implement stage's log.

### Checked and sound

- **The translation string is the right shape and the right mechanism.** `Storage.TranslationString` becomes `SQLDevice.SQLUserOperator` through `SQLDevice.GetDefaultOperatorClassDefinition`, whose `Translate` builds a `UserExpression` that the emitter fills with `String.Format`; nine other maps in the same block already use it, and `docs/architecture/devices/postgresql-device.md` records that this device's map prefers tags over classes. So this is the house form, not an improvisation.
- **Repeating `{0}` and `{1}` three times each is safe in the parameterized shape**, which was the one way this form could have failed silently. The device emits *named* parameter markers (`@P0`, `@P1` - visible in `tests/goldens/devices/PGSQL/DML.Insert.sql`), so a marker substituted three times is one parameter referenced three times rather than three unbound parameters. The implement stage's live measurement (the restriction executes and finds rows) is consistent with that, and a positional-marker dialect would have errored rather than answered wrongly.
- **Nil propagation matches the engine.** With a nil on either side every `when` clause is unknown, so the `else null` is taken; the engine's `StringCompareTextNode` returns null if either argument is null.
- **The whole roll-up reproduces exactly on an independent cluster**: 936 applicable (210 Type, 726 Operator), 770 succeeded, 166 failed (3 Type, 163 Operator), 44 distinct messages. Check 101 is absent from the failure list.
- **The family split is verified, not taken on trust.** Against the run's own roll-up: 29 failure lines contain `failed to throw on `, the pushdown pattern matches 19 of them, the corpus-expectations pattern matches 10, and **none is left unmatched** - so the two narrower patterns do cover exactly what the one wide pattern covered. Every other family count the handoff quotes also reproduces (104 no-transaction, 3 `ReadAsString`, 1 `ToString(Money)`, 1 `NameFromGuid`, 2 `GroupName`, 2 `UserID compared sensitively`, 1 keyless `Binary`), and the nine families together cover 143 of the 166 failures - the figure the fixture now states.
- **The split cannot quietly shrink the recorded set.** `DeviceCoverageCorpus.AssertTheRecordedFailureFamilies` fails the run for any family whose pattern no longer matches, so two narrower patterns are a tighter ratchet than one wide one, not a looser one. An unmatched failure is reported through the roll-up rather than asserted, which is what the fixture's remarks say.
- **Both blocked tickets the families were repointed at exist and already claim those cases**; `test-pre-3-1-scripts-policy`, which lost the `GroupName` pointer, never claimed the device corpus - its arms are about coverage *scripts*.
- **The golden-plus-live pair is sound rather than circular.** `SystemCatalog.d4` has no version-conditional block, so the device the golden fixture builds registers the map the live one does; the two halves use different relational operators (restrict and extend) but device support is decided per operator map, so a device that stopped translating `CompareText` fails the golden.
- **The `lower()` versus `upper()` question is immaterial here, measured.** The handoff left it open. On this cluster `lower()` and `upper()` give identical answers for every pair that could distinguish them (`A_B`/`ab`, `[x`/`ax`, `co-op`/`coop`), because the ordering is the collation's rather than ordinal, and neither merges dotless i (U+0131) with `I` while both fold `é`/`É` - so neither choice changes agreement with the engine or with `Globalization.d4`. Recorded at the site so the question is closed rather than re-asked.
- **The documentation counts the implement stage corrected are right.** `grep -c 'new TranslationCase'` is 41 and there are 41 golden files per device, so "one golden per case" holds; the 26 a narrower grep gives is an artifact of fifteen multi-line declarations.
- **The migration note's `Look for` cell is adequate** - an application affected by this contains the literal `CompareText`, including the form `PostgreSQLDevice.PostgreSQLCompareText`.

### Found and fixed in this pass

- **The user's guide partitioned the 59 remaining failures wrongly, by three checks.** It said 34 are the checks' own side "and the rest are the open question", which assigns 25 to the pushdown question where the number is 22; the other 3 are checks whose device defect is already fixed and whose recorded answer is on the checks' own side as well. `AGENTS.md` and the fixture both carry the correct three-way split, so this was the one copy that drifted. Corrected, naming all three parts.
- **The device's architecture page undercounted the operator classes its map names, by a factor of four and a half.** `docs/architecture/devices/postgresql-device.md` said "only 2 of the 61 operator classes in `PostgreSQLOperators.cs` are named by the map at all (`PostgreSQLRetrieve` and `PostgreSQLUnion`)"; measured, **9** are (`PostgreSQLIndexOf`, `PostgreSQLPos`, `PostgreSQLPower`, `PostgreSQLRetrieve`, `PostgreSQLToBigInt`, `PostgreSQLToBit`, `PostgreSQLToDecimal288`, `PostgreSQLToMoney`, `PostgreSQLUnion`), and the maps that name the extra seven predate the repository move, so the sentence was wrong when it was written rather than overtaken. The count is corrected with the command that produced it. The same sentence called the unreached classes "dead code"; `Register.cs` registers every `DeviceOperator` subclass in the assembly by reflection, so each unreached class is a D4 class name an application's own catalog script can map an operator to - a compatibility surface rather than code to delete. That is now said there, because the page is where someone would otherwise get permission to delete them.
- **The catalog comment narrated its own history.** Four of its sixteen lines retold what the map used to be and what the device used to answer - which the commit, the migration note and the new fixture case each carry in full. Replaced with content that is only available here: the measured `lower()`/`upper()` equivalence, and which side of the sign disagreement the specification is on. The block is still sixteen lines, because one catalog line now carries three unrelated constraints (don't fold this into the `iCompare` block, the index cost, and the limits of folding), but every line is now something a reader cannot get elsewhere.
- **The next stage of the SQL Server ticket would have met an unexplained golden failure.** This commit added `tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql`, which records that device's *unfolded* shape on purpose, and the arm appended to `bug-mssql-device-operator-coverage-failures` never mentioned it. That ticket now names the file, says that changing the map fails the golden until `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` regenerates it, and carries the file in its `files:` header.
- **The fixture's remarks let the engine stand as the sole authority on the magnitude.** Added the third witness (below), one clause.

### Appended elsewhere rather than filed

- **An arm on `tickets/blocked/device-pushdown-comparison-and-order-semantics`** - the ticket that already owns "does a device owe the engine's answer", with a "make the server agree" option that weighs exactly the `lower(...)` shape this ticket shipped. Two things the human deciding it now has that they did not: that the shape is no longer hypothetical on PostgreSQL, with the index cost still unmeasured and the fold direction measured immaterial, so wrapping both sides buys D4's *equality* and nothing about D4's *ordering*; and that for `CompareText`'s magnitude **the device is what the specification says and the engine is not**. The shipped reference page `docs/reference/system-library/operators/System.CompareText.md` states the contract as -1, 0 or 1 and shows worked examples with those results, and device-coverage check 101 records the same signs, while the engine returns the difference between the first differing characters (3 for `CompareText('Dataphor', 'Alphora')`, 29 for `CompareText('A_B', 'ab')`). So a D4 expression written the way the documentation sanctions - `CompareText(a, b) = 1` - is wrong over an in-memory table and right over a PostgreSQL device table, and nothing in the engine's own coverage pins the magnitude (`Globalization.d4` checks only the sign). **No separate ticket**: narrowing `StringCompareTextNode` to the sign would change a D4 operator's semantics, which the project rules route to `blocked/`, and that decision is already this ticket's - a second proposal would split one ruling across two tickets.

### Parked as tripwires

- **`NOTE:` at the map site in `libraries/PGSQLDevice/Source/SystemCatalog.d4`** (the implement stage's, kept): folding both sides costs the column's own index for a restriction or a join on this operator; nothing known indexes on `CompareText`, so the simple form is kept, and a deployment that needs the index can add an expression index over `lower()` of the column.
- **`NOTE:` above the roll-up paragraph in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`**: the same counts are written out in three places that have to move together - that paragraph, the `AGENTS.md` bullet and the user's guide - one per audience, and this review found the user's guide copy drifted by three checks. Each copy carries its measurement date, which is the only thing keeping a stale one honest; a fourth copy should instead point at one owner. Not a ticket: three tellings at three altitudes are deliberate, and the failure mode is a stale number rather than a defect.

### Noticed and not acted on

- **`PostgreSQLCompareText` already exists in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs`**, purpose-written for this map, folding with `Upper()`, and auto-registered by `Register.cs`. The handoff weighed "a `PostgreSQLDevice.PostgreSQLCompareText` class mirroring `SQLCompare`" as something that would have to be written and would cost a new registered class name; neither is true. But the choice it reached is still the right one and was already decided: the architecture page records that this map translates through tags and reaches almost none of those 61 classes, so a tag is the house form, and the fold direction the class would have brought is measured immaterial. Nothing to change in the code; the page that governs the decision is corrected above.
- **Fifty-two of the device's operator classes are unreferenced**, and the obvious cleanup is the wrong move - they are reachable by an application's own catalog script, so deleting them is a compatibility break. No ticket; said at the page that would otherwise invite one.
- **Nine tests in `LivePGSQLDeviceTest` repeat a create-table / try / finally-drop shape**, seven of them predating this ticket. The new case follows the house pattern correctly. A helper would touch nine tests across a 1,916-line fixture (`wc -l tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`) for no behaviour change, which is not this ticket's to do and does not clear the filing bar on its own.
- **No table leak from the new case.** Its `create` and `insert` are outside the `try`, as its siblings' are, so a failed insert would leave the table behind - but the fixture empties the device's database at the start of every run, so a leftover self-heals.
- **No test was cut.** Both tests added pay for themselves under this project's rule: one is the bug's reproduction at the lowest layer that shows it, the other pins the push into the server, which the reproduction alone cannot (it compares the device against the engine, so a device that stopped translating would agree with itself).

### Lint, tests and documentation gates

`dotnet build Dataphor.slnx` - 0 errors. One test set, run once after the fixes:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~PGSQLStoreEnsureDatabaseTest|Name=Globalization"
```

**817 tests, 797 passed, 0 failed, 20 skipped, 2 m 20 s.** The 20 are the nineteen parked `legacy/` documents the parser corpus ignores and the corpus case itself, which reports its roll-up as an NUnit warning that vstest renders as skipped. One ring wider than the implement stage's set: `ParserRoundTripCorpusTest` because this device's `SystemCatalog.d4` is one of the `String.Format` templates it parses and the change edits that file, and `DeviceColumnTypeMappingTests` and `PGSQLStoreEnsureDatabaseTest` as the neighbouring device and store fixtures. The corpus case was re-run once at detailed verbosity to read the roll-up itself, and the comment-only edits afterwards were rebuilt and re-covered by the live case and both golden fixtures (15 tests, 13 s). Nothing pre-existing surfaced, so `tickets/.pre-existing-error.md` was not written. The full suite is CI's, per the project rule.

`python tools/docs-size-check/check_size.py` - 54 files, 0 over the limit (the architecture page is 706 words of its 1,500 after the correction). `python tools/docs-migration-notes/check_notes.py` - 310 entries on 28 pages, 0 errors. `python tools/docs-link-check/check_links.py` - 4,228 links, 0 errors.

## Reproducing it

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -o "-p 15432 -c listen_addresses=127.0.0.1" -l "$SCR/pg.log" -W start
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -m fast stop
```

The roll-up itself needs `--filter "Name=TheDeviceCoverageCorpusRunsAgainstTheServer" --logger "console;verbosity=detailed"`, because vstest does not print an NUnit warning at default verbosity. To read the generated SQL by hand instead, the route is `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` with its own `--instance-directory`: register and set `PGSQLDevice`, `create device ... class "PostgreSQLDevice.PostgreSQLDevice"`, then `CreateDeviceUser('Admin', '<device>', 'postgres', '')` - without the device user the start fails with *28000: role "Admin" does not exist*. `D4ToSQL('<device>', '<query>')` gives the SQL without executing anything, and `Diagnostics.ShowPlan('<script>')` shows whether a restriction carrying a D4 variable is pushed to the device.
