description: Storing a unique identifier in a PostgreSQL database and then reading it back as text, or comparing a stored one with text, failed - the operations had been written as though the database held the identifier as a string. All six of them convert properly now, and a new test checks each against what Dataphor itself answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Extend.Guid.sql, tests/goldens/devices/MSSQL/Query.Extend.Guid.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/migration-notes.md, docs/README.md, docs/users-guide/dataphor-service.md, tools/docs-migration-notes/pages.tsv, AGENTS.md, tickets/fix/bug-mssql-device-operator-coverage-failures.md
----
# Six Guid maps on the PostgreSQL device cross the uuid boundary with a cast - landed

## What changed

`libraries/PGSQLDevice/Source/SystemCatalog.d4` registered six maps over a D4 `Guid`. A `Guid` is a PostgreSQL `uuid` on this device (`PostgreSQLGuid` declares that native domain), PostgreSQL converts neither way between a `uuid` and a character string without being asked, and all six maps were the shared `SQLDevice` ones, written for `SQLGuid`, which declares `char(36)` and so has no boundary to cross. Each of the six now casts.

| map | was | is now | measured outcome before |
|---|---|---|---|
| `System.Guid.ReadValue(System.Guid)` | `class "SQLDevice.SQLScalarReadAccessor"` - the column, uncast | `Storage.TranslationString = "({0})::varchar"` | *Unable to cast object of type 'System.Guid' to type 'System.String'*, raised in the engine |
| `System.ToString(System.Guid)` | `"lower({0})::varchar"` | `"({0})::varchar"` | *42883: function lower(uuid) does not exist* |
| `System.NameFromGuid(System.Guid)` | `"('Object_' \|\| Replace(Lower({0}), '-', '_'))"` | `"('Object_' \|\| Replace(({0})::varchar, '-', '_'))"` | *42883: function lower(uuid) does not exist* |
| `System.Guid(System.String)` | `class "SQLDevice.SQLScalarSelector"` - the argument, uncast | `Storage.TranslationString = "({0})::uuid"` | *42883: operator does not exist: uuid = character varying* |
| `System.Guid.AsString(System.String)` | `"({0})"` | `"({0})::uuid"` | the same |
| `System.Guid.WriteValue(System.Guid, System.String)` | `class "SQLDevice.SQLScalarWriteAccessor"` - the argument, uncast | `Storage.TranslationString = "({1})::uuid"` | the same |

The engine is the specification and all three of its `Guid`-to-text nodes call `Guid.ToString()` (`SystemGuidReadAccessorNode` and `GuidAsStringReadAccessorNode` in `NativeAccessorNodes.cs`, `GuidToStringNode` in `ConversionNodes.cs`), and `NameFromGuid` is `Schema.Object.NameFromGuid` - `Object_` plus that form with underscores. `({0})::varchar` gives exactly that, measured: a `uuid` written as `1D00F663-1111-2222-3333-444455556666` reads back as `1d00f663-1111-2222-3333-444455556666`.

Three judgement calls are worth knowing, because they are not transcriptions of the ticket:

- **`lower()` was dropped, not moved behind the cast.** PostgreSQL's `uuid` output renders lower case whatever case the value was written in, so `lower()` over the rendered text is a no-op; it cannot go inside the cast, because that is the 42883 this ticket is about. The site says so at length and says not to put it back. The SQL Server device needs its `Lower` and this one does not, because T-SQL renders a `uniqueidentifier` as text in **upper** case.
- **Three of the six were not in the ticket's main table.** It named four maps and described `Guid.AsString` as a rendering map. It is not: `System.Guid.AsString(System.String)` is the *selector* of the `AsString` representation - text in, `Guid` out - so it belongs with `Guid(String)` and `Guid.WriteValue`, which the ticket's TODO asked for a report on. All three were defective and all three are fixed here, for the reason the project rules give for a local, obvious fix met along the way: same file, same block, same mistake, one cast each.
- **The recorded roll-up's arithmetic moved, and the review moved it again** - see *The roll-up* below, which is now the record.

## The three the ticket asked me to check

- **`System.Guid(System.String)`, `Guid.AsString(System.String)` and `Guid.WriteValue` were all three defective, and reachable from ordinary D4 today** - not latent-and-dormant. A bare projection over any of them *worked*, because the device read the character string back and `PostgreSQLGuid.ToScalar` converts a string to a `Guid` itself; that is why no corpus check caught them and why check 223 passes. The moment the value has to be a `uuid` - a restriction, a join, a key lookup - the server refuses the statement with *operator does not exist: uuid = character varying*. Measured by hand on 16.2 with `Count(G1 where G = Guid(S))` before and after.
- **The `iEqual`/`iCompare`/`iLess`/`iGreater` family over `Guid` is `uuid` against `uuid`,** so no conversion arises and nothing here touches it. Whether PostgreSQL's `uuid` order is D4's was measured anyway, because `device-pushdown-comparison-and-order-semantics` records that SQL Server's is not: **on PostgreSQL they agree.** The review confirmed why, which is worth recording for that blocked ticket: the engine's order is `Guid.CompareTo`, whose per-field comparisons are *unsigned*, so a group whose high bit is set sorts after one whose is not - the same order as PostgreSQL's byte-wise `uuid` comparison. Device and engine both answer "not less" at all four places the question can turn, and `psql` agrees independently (`'80000000-0000-0000-0000-000000000001'::uuid < '00000000-0000-0000-0000-000000000002'::uuid` is false).

## What the suite pins

**The new fixture case is the reproduction, and it was run against the pre-fix device.** `LivePGSQLDeviceTest.EveryGuidMapAnswersWhatTheEngineAnswers`: five `Guid` values by six maps, thirty probes. Against the pre-fix `AlphoraPGSQLDevice.dll` dropped into the layout it fails and names all six maps with the two 42883s and the cast error; with the fix it passes in about 0.2 s. Each expectation is read from the engine as the case runs - the rendering half against the same operator over a `Guid` literal, the selector half against the same restriction over a one-row table literal - so the case is not a second oracle beside the corpus and needs no ruling on the corpus's contradictory expectation for `NameFromGuid`. Each probe is caught rather than left to raise, which is why one run names all six: `TestServerInstance.Evaluate` gives each probe its own session and process, so a device transaction one of them loses does not reach the next.

Row 2 of the case writes the value in upper case, which is the probe for the dropped `lower()`.

**The golden half of the pair.** `DeviceTranslationGoldenTests` gained the shared case `Query.Extend.Guid`, which extends the `AllTypes` table with all six maps; `tests/goldens/devices/PGSQL/Query.Extend.Guid.sql` and the MSSQL one are new. This is the guard the live case needs rather than either half on its own, for the reason `Query.Extend.Time` states at its own site: without a golden saying the device really does push these six into the server, a device that quietly left one to the engine would pass the live case against itself.

## The roll-up

Re-measured by the review stage from a scratch PostgreSQL 16.2 cluster: 936 applicable (210 Type, 726 Operator), **769 pass and 167 fail (3 Type, 164 Operator)** - identical to what the implement stage recorded. Checks 227 (`System.Guid.ReadValue`) and 993 (`System.ToString(Guid)`) flipped to passing, which is what the ticket predicted. Check 717 (`System.NameFromGuid`) still fails, also as predicted: its recorded expectation is `12345678_91ab_cdef_abcd_0123456789ab`, the underscored identifier with no prefix, and the engine prefixes it - so correcting the map to the engine's answer left the check failing on its own expectation. No expectation was edited. A `KnownFailureFamilies` entry for it now points at `device-corpus-expectations-the-engine-contradicts`, which is the fifth case that family holds. Check 223 (`System.Guid.AsString(String)`) passed before and after, and that is itself worth knowing - see the known gaps.

Of the 164 operator failures: 104 are the *No transaction in progress* cascade, leaving **60**, which is the figure to carry. The review corrected the arithmetic the implement stage wrote here and in three tracked files - it had subtracted a family of 2 and reported 58 - and recorded instead the split `bug-pgsql-device-operator-coverage-failures` already triaged for the same 60: **34 are the corpus's own side** (12 whose text cannot compile or names what is not there, 22 whose recorded expectation contradicts the engine), **one is a wrong translation** (`System.CompareText`, which that ticket fixes), and the rest are the blocked question of whether a device owes the engine's answer. The fixture's own failure families are a deliberately smaller partition - only what the run asserts a pattern for - and the two sets of counts do not add to the same totals, which is now said in as many words at each site so the next reader does not reconcile them.

Measured family counts, all on the `Device Case … failed` lines: 104 *No transaction in progress*, 29 *failed to throw*, 3 `ReadAsString`, 1 `ToString(Money)`, 1 `NameFromGuid`, 2 `GroupName`, 2 *Unterminated string constant*, 2 *UserID compared sensitively*, 1 keyless `Binary`. **45 distinct messages.**

## Known gaps

- **The corpus cannot catch the three text-to-`uuid` maps, and still cannot.** Check 223 drives `Guid.AsString(String)` through a projection, which is the shape that hid the defect, and it passed on the broken device. What covers them now is the new C# case's restriction half plus the golden. Making the corpus cover it would mean editing the corpus - a separate decision.
- **Nothing tests a nil `Guid`,** and the review measured rather than tested it: `(null::uuid)::varchar is null` and `(null::varchar)::uuid is null` are both true on 16.2, so neither cast changes nil behaviour and the pre-fix maps had no nil handling of their own either. No test was added for it.
- **The `Look for` cell of the migration-notes entry carries six terms** where that record's own guidance says three or four is normal: `Guid`, `NameFromGuid`, `ReadValue`, `AsString`, `ToString`, `uuid`. The entry is about six distinct maps and the ticket asked for five of the six by name. `Guid` and `uuid` are the two that discriminate.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is 1,827 lines** (`wc -l`), up 159 over the two PostgreSQL rendering tickets. Nothing was parked - see the review findings.
- **The `Guid` maps are not version-conditional and nothing in `SystemCatalog.d4` is**, so this holds on every PostgreSQL version the device supports. Measured on 16.2 only; `uuid_out` has rendered lower case since the type was introduced in 8.3, but no second version was run.

## Two arms were appended to a sibling ticket

No ticket was created. Everything found resolved at the site this ticket owns, except the SQL Server half, whose site is already claimed: `grep -rl` over the board finds `tickets/fix/bug-mssql-device-operator-coverage-failures` naming `libraries/MSSQLDevice/Source/SystemCatalog.d4` and listing `System.Guid.ReadValue(Guid)` check 227 with the identical error. Two arms were appended there:

- **`Guid.ReadValue` on the SQL Server device is the same defect**, and the fix shape is now proven: render the identifier as text, which there is `Convert(varchar(36), Lower({0}))` - the device's own `ToString(Guid)` - with the `Lower` that this device does not need.
- **`NameFromGuid` on the SQL Server device omits the `Object_` prefix the engine adds**, measured on LocalDB: `replace(lower(@g), '-', '_')` gives `1d00f663_1111_…`. No check reports it, because check 717's own expectation omits the prefix too - so the corpus agrees with that device and disagrees with the engine, which is the mirror image of this device's remaining failure.

`tickets/implement/3-bug-pgsql-device-operator-coverage-failures` has this ticket as a `prereq:` and its table predicts this flip (227, 717, 993 as this ticket's, 3 checks). Its own arithmetic is its stage's to re-check; the 60 it should check against is now the figure recorded in the fixture, `AGENTS.md` and the user's guide, and its 66-case triage table is what those three now cite. Nothing in it is wrong today.

## Documentation

The migration-notes entry is on `docs/migration-notes/devices-and-connections/the-postgresql-device.md`, the child page the sibling ticket cut, which is 2,281 words of 4,000 - no page had to be split. Its `pages.tsv` line is added (key `c88bc63b428a`), and the three places that describe what the child page carries - the page's own intro, `docs/migration-notes.md` and `docs/README.md` - name the `Guid` conversions.

The roll-up is recorded in four places and all four agree: the fixture's own remarks, `AGENTS.md`'s `LivePGSQLDeviceTest` bullet (whose enumeration of the fixture's cases was stale by four cases and now says fifteen, which the review counted against the file), `docs/users-guide/dataphor-service.md` under *What still fails, and what is not yet proved* (which gains a fourth *family that has gone* paragraph), and this ticket. No architecture page needed text: this is a translation fix, not a design.

## Reproducing it

A scratch cluster from the installed PostgreSQL 16 binaries, no Docker. `pg_ctl start` never returns to an agent's shell, so start it detached and check the log in a separate command:

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
printf "port = 15432\nlisten_addresses = '127.0.0.1'\n" >> "$SCR/pgdata/postgresql.conf"
# then, from PowerShell: Start-Process pg_ctl.exe -ArgumentList "-D","$SCR\pgdata","-l","$SCR\pg.log","start"
```

Stop it with `pg_ctl -D "$SCR/pgdata" -m fast stop` before handing off. For the by-hand probes: copy `artifacts/layout/debug/Libraries`, then `dataphor.exe d4 run --in-process --instance <n> --library-directory <copy> --instance-directory <temp>` over a script that registers `PGSQLDevice`, `SetLibrary`s to it, creates a `PostgreSQLDevice.PostgreSQLDevice` device and a device user, and ends each probe in `raise Error(...)` to get the value to the console. To see the *pre-fix* behaviour without reverting the tree, copy the HEAD build of `AlphoraPGSQLDevice.dll` into a second copied `Libraries` folder with its own instance directory - `SystemCatalog.d4` is an embedded resource of that one assembly, so a translation change travels with it.

## Review findings

The implement-stage diff is `ticket(implement): bug-pgsql-device-guid-maps-treat-a-uuid-as-text`, read before the handoff summary, then re-measured independently against a scratch PostgreSQL 16.2 cluster and against the engine's own source.

### Checked and sound

- **All six translation strings are the right shape and the right direction.** `Guid.AsString(String)` is the `AsString` representation's *selector* - one `String` argument, a `Guid` result - so `({0})::uuid` is the right way round, which the SQL Server device's `Convert(UniqueIdentifier, {0})` at the same map confirms independently. `WriteValue`'s `({1})::uuid` matches `SQLScalarWriteAccessor`, which translates node 1 and nothing else.
- **`uuid::varchar` and `varchar::uuid` are legal, and only as explicit casts** - PostgreSQL has no `pg_cast` entry either way and allows both only through I/O conversion with explicit cast syntax, which `::` is. Both run, and `pg_typeof` of the first is `character varying`.
- **The three claims the handoff flagged as judgement calls hold.** `lower()` really is a no-op over the rendered form (`'1D00F663-AAAA-BBBB-CCCC-DDDDEEEEFFFF'::uuid::varchar` gives the all-lower-case form on 16.2); `'Object_' || Replace(…::varchar, '-', '_')` gives `Object_1d00f663_1111_2222_3333_444455556666`, which is `Schema.Object.NameFromGuid`'s rule; and the `uuid`-order finding is right for a reason the handoff did not give, now recorded above.
- **Nothing else in the repository depends on the three device-operator classes the change removed.** `SQLScalarSelector`, `SQLScalarReadAccessor` and `SQLScalarWriteAccessor` are named only at their own definitions and in `SQLDevice.GetDefault*ClassDefinition`, which a declared `Storage.TranslationString` overrides, so swapping them for `SQLUserOperator` is local to these six maps.
- **One behavioural difference the swap does introduce is benign.** `SQLUserOperator` translates *every* argument node, so `WriteValue`'s `Guid` operand is now translated and then discarded, where `SQLScalarWriteAccessor` never looked at it. If that operand were ever untranslatable the plan would now fall back to the engine where it used to push down - a correct answer more slowly, never a wrong one - and in practice it is a column reference. Not parked: a `NOTE:` at the site would be noise for a condition that costs nothing when it trips.
- **The `::uuid` casts fix an assignment shape nobody tested as well.** `UPDATE … SET <uuid column> = <varchar expression>` is refused by PostgreSQL with no assignment cast available, so the write accessor's fix repairs an update pushed into the server and not only a comparison.
- **The seventh `Guid` crossing in the file was already correct.** `System.ToGuid(System.String)` at line 668 casts `::uuid` and always did, and PGSQL registers no `IString` block at all, so there is no `ToGuid(IString)`/`ToIString(Guid)` pair to miss. The set is complete at seven.
- **The golden-plus-live pair is sound rather than circular,** for the same reason the sibling review recorded: `SystemCatalog.d4` has no version-conditional block, so the device the golden fixture builds registers the maps the live one does. Both devices' golden directories hold 40 files.
- **The roll-up reproduces exactly** - 936 applicable (210 Type, 726 Operator), 769 succeeded, 167 failed (3 Type, 164 Operator) - and checks 223, 227 and 993 are absent from the failure list while 717 is present with the message the new pattern matches. `AssertTheRecordedFailureFamilies` fails a pattern that matches nothing, so the new entry is held to appearing.
- **`AGENTS.md`'s enumeration of the fixture's cases was counted against the file**: nine named cases plus five reconciliation cases is fourteen, plus the corpus case is fifteen, and the file has fifteen `[Test]` methods.

### Found and fixed in this pass

- **The roll-up arithmetic was wrong again, in three tracked files.** The implement stage replaced "62" with `164 - 104 - 2 = 58` and warned the next reader not to correct it back - but the subtraction is not a partition. The 2 it removed are the `GroupName` pair, and `bug-pgsql-device-operator-coverage-failures`' own triage names **12** cases whose text cannot compile or names what is not there (71, 100, 366, 371, 463, 568, 611, 612, 918, 1001, 1003, 1182), every one of them still failing in this run - two of them with *Unterminated string constant*, which is as much "cannot compile" as `GroupName` is. So 58 counted broken-text cases as verdicts on the device, and the "five recorded-expectation checks" beside it counted only the ones the fixture has patterns for where the triage names 22. Rewritten in the fixture remarks, `AGENTS.md` and `docs/users-guide/dataphor-service.md` to carry the whole remainder (60 = 164 - 104), the triage's split of it, and - this is what stops the drift - the fact that the fixture's families and the triage are two different partitions whose counts are not meant to reconcile.
- **The fixture's remarks still said "37 distinct messages".** Measured on this run: **45**. Corrected, with the measurement date.
- **A paragraph cross-reference in the same remarks pointed at the wrong paragraph.** "nor are the three in the one after it" - the three recorded-expectation families are two paragraphs down, not one. Rewritten to name the paragraph instead of counting from itself.
- **The new golden case's comment contradicted the ticket's own appended arm.** It said the SQL Server side of `Query.Extend.Guid` "was already working - except NameFromGuid", where the first arm appended to `bug-mssql-device-operator-coverage-failures` by this same commit is that device's `Guid.ReadValue` being the identical defect - and the golden's own `RV` column is the uncast `uniqueidentifier` that shows it. Reworded to name both rendering maps and to say which of its columns show what, so a reader of that file is not told the device is fine.
- **The catalog comment undercounted the boundary it exists to document.** It said six maps cross between `uuid` and a character string; seven do, and `System.ToGuid(System.String)` is the seventh and already cast. Corrected, because the comment's job is to be the rule for anyone adding a map, and a reader who found the seventh would have to decide whether the comment or the file was wrong.

### Parked as tripwires

- **Nothing was parked.** The one conditional thing found - `SQLUserOperator` translating an argument the write accessor used to skip - is above under *Checked and sound*: when the condition trips the result is a slower correct answer, so there is nothing for a future reader to do and a `NOTE:` would only add noise to the set. The accepted-tradeoff `NOTE:` already at `EveryRenderingMapReturnsTheTextTheEngineReturns` was read and respected: it declines factoring the two rendering loops together and names the moment to revisit (the `ToString(Money)` arm of `bug-mssql-device-operator-coverage-failures`), which has not tripped, so the new `CompareWithTheEngine` helper was left as the second shape rather than folded into a third.

### Noticed and not acted on

- **No ticket was filed, and nothing found met the filing bar.** Every finding is a documentation or comment defect at a site this ticket owns, fixed here. The one latent defect in another device - `Guid.ReadValue` and `NameFromGuid` on the SQL Server device - is already two arms of `tickets/fix/bug-mssql-device-operator-coverage-failures`, which the site-claim grep finds naming that site; both arms were read against the regenerated MSSQL golden and hold.
- **No test was added and none was cut.** The new live case is the reproduction at the lowest layer that shows the defect and was verified failing against the pre-fix assembly; the golden case is what keeps the live case honest, for a reason its own comment gives. Neither restates the implementation nor verifies a mock. The two gaps a test could close were weighed and declined: a nil `Guid` probe would pin cast semantics PostgreSQL guarantees and that this review measured directly instead, and a `Guid` key lookup goes through a bound parameter rather than through any of these six maps, so it would test the parameter path under a `Guid` heading.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is 1,827 lines** (`wc -l`). The third review in a row to record it. Still nothing parked: no open ticket claims a split of it, it serves no current-release anchor, and the reviews' own records are the evidence a split ticket would cite when one is wanted.
- **`CompareWithTheEngine` computes the same `String.Format` twice per rendering probe** - once as the label, once as the engine expression, because for a rendering map they are the same text. Left: a local would save a format call per probe in a case that runs in 0.2 s, and the duplication reads as the deliberate symmetry with the selector half, which passes two different strings.
- **The fixture's `KnownFailureFamilies` now absorbs any future `NameFromGuid` regression** under the recorded-expectation family, since the pattern matches the message rather than the cause. That is how every entry in that list works, and `EveryGuidMapAnswersWhatTheEngineAnswers` is the guard that would catch a real regression first. Left.

### What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, twice (before the review fixes and after).

One test set, one ring wider than the implement stage's, run once before the fixes:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~LiveDeviceTest" --logger "console;verbosity=normal"
```

99 cases, 94 passed, 5 skipped, 2 m 5 s. The skips are the four `LiveDeviceTest` cases that need a SQL Server (`DATAPHOR_TEST_MSSQL` unset) and `TheDeviceCoverageCorpusRunsAgainstTheServer`, which reports its roll-up as an NUnit warning by design. The ring is the implement set - the PostgreSQL live fixture and both devices' golden fixtures - plus the two neighbouring device fixtures a regression in a type or operator map would show up in: `DeviceColumnTypeMappingTests` and the SQL Server live sibling whose golden this change also writes.

After the fixes, only what covers them: the same command filtered to `LivePGSQLDeviceTest|DeviceTranslationGoldenTests` (29 cases, 28 passed, 1 skipped), because the fixes are a catalog comment, a golden-case comment and fixture remarks. Same roll-up.

Doc checkers, 0 errors, before and after: `python tools/docs-migration-notes/check_notes.py` (309 entries, 28 pages), `python tools/docs-size-check/check_size.py` (54 files), `python tools/docs-link-check/check_links.py` (4,228 links), `python -m unittest discover -s tools/docs-migration-notes` (9 tests).

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written. The scratch cluster was stopped.
