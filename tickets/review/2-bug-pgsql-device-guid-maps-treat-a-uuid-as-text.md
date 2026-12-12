description: Storing a unique identifier in a PostgreSQL database and then reading it back as text, or comparing a stored one with text, failed - the operations had been written as though the database held the identifier as a string. All six of them convert properly now, and a new test checks each against what Dataphor itself answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Extend.Guid.sql, tests/goldens/devices/MSSQL/Query.Extend.Guid.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md, docs/migration-notes.md, docs/README.md, docs/users-guide/dataphor-service.md, tools/docs-migration-notes/pages.tsv, AGENTS.md, tickets/fix/bug-mssql-device-operator-coverage-failures.md
----
# Six Guid maps on the PostgreSQL device cross the uuid boundary with a cast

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

**Three things a reviewer should check first, because they are judgement calls rather than transcriptions.**

- **`lower()` was dropped, not moved behind the cast.** Measured on 16.2 on 2026-12-11: PostgreSQL's `uuid` output renders lower case whatever case the value was written in, so `lower()` over the rendered text is a no-op. It cannot go inside the cast - that is the 42883 this ticket is about. The site says so at length and says not to put it back. The contrast with the SQL Server device is the reason the shared shape carried it: T-SQL renders a `uniqueidentifier` as text in **upper** case (`1D00F663-...`, measured on LocalDB), so that device's `ToString` needs its `Lower` and this one does not.
- **Three of the six were not in the ticket's main table.** The ticket named four maps and described `Guid.AsString` as a rendering map with the same defect as `ReadValue`. It is not: `System.Guid.AsString(System.String)` is the *selector* of the `AsString` representation - text in, `Guid` out - so it belongs with `Guid(String)` and `Guid.WriteValue`, which the ticket's TODO asked me to check and report on. All three were defective and all three are fixed here, for the reason the project rules give (*Bugs met along the way*: a local, obvious fix lands in the ticket that meets it): same file, same block, same mistake, one cast each. See *The three the ticket asked me to check* below for the measurement.
- **The arithmetic in the recorded roll-up moved from 62 to 58, and that is not a regression of the sibling ticket's correction.** The previous figure was `166 - 104` with the two broken-text cases left in; the paragraph now subtracts both families explicitly (`164 - 104 - 2 = 58`) and says why, so the next reader does not "correct" it back.

## Use cases to test, validate and exercise

Everything below was run. A reviewer re-measuring needs a scratch PostgreSQL cluster; *Reproducing it* has the two commands.

**The six maps against a live server.** `D4` over a table on a PostgreSQL device, with the engine's answer for the same value beside it:

```
create table G1 in Probe { I : Integer, G : Guid, S : String static tags { Storage.Length = "50" }, key { I } };
insert table { row { 1 I, Guid("1d00f663-1111-2222-3333-444455556666") G, "1d00f663-1111-2222-3333-444455556666" S } } into G1;
```

| probe | before | after |
|---|---|---|
| `(G1 add { ReadValue(G) R })[1 by { I }].R` | *Unable to cast object of type 'System.Guid' to type 'System.String'* | `1d00f663-1111-2222-3333-444455556666`, which is what `ReadValue(Guid("1d00f663-..."))` gives |
| the same over `ToString(G)` | *42883: function lower(uuid) does not exist*, and the transaction with it | the same text as `ToString(Guid("1d00f663-..."))` |
| the same over `NameFromGuid(G)` | the same 42883 | `Object_1d00f663_1111_2222_3333_444455556666`, which is what the engine gives |
| `Count(G1 where G = Guid(S))` | *42883: operator does not exist: uuid = character varying* | 1 |
| the same with `Guid.AsString(S)` | the same | 1 |
| the same with `Guid.WriteValue(G, S)` | the same | 1 |

**The new fixture case is the reproduction, and it was run against the pre-fix device.** `LivePGSQLDeviceTest.EveryGuidMapAnswersWhatTheEngineAnswers`: five `Guid` values by six maps, thirty probes. Against the pre-fix `AlphoraPGSQLDevice.dll` dropped into the layout it fails and names all six maps with the two 42883s and the cast error; with the fix it passes in about 0.2 s. Each expectation is read from the engine as the case runs - the rendering half against the same operator over a `Guid` literal, the selector half against the same restriction over a one-row table literal - so the case is not a second oracle beside the corpus and needs no ruling on the corpus's contradictory expectation for `NameFromGuid`. Each probe is caught rather than left to raise, which is why one run names all six: `TestServerInstance.Evaluate` gives each probe its own session and process, so a device transaction one of them loses does not reach the next.

**What to try to break it with.** Row 2 of the case writes the value in upper case, which is the probe for the dropped `lower()`. Worth adding if a reviewer wants more: a nil `Guid` column (nothing here covers one, and `SQLScalarReadAccessor` had no nil handling of its own either), and a `Guid` key column used for a lookup rather than a restriction.

**The golden half of the pair.** `DeviceTranslationGoldenTests` gained the shared case `Query.Extend.Guid`, which extends the `AllTypes` table with all six maps; `tests/goldens/devices/PGSQL/Query.Extend.Guid.sql` and the MSSQL one are new. This is the guard the live case needs rather than either half on its own, for the reason `Query.Extend.Time` states at its own site: without a golden saying the device really does push these six into the server, a device that quietly left one to the engine would pass the live case against itself. Both devices' golden fixtures pass.

**The corpus roll-up, re-measured.** 936 applicable (210 Type, 726 Operator), **769 pass and 167 fail (3 Type, 164 Operator)**, against PostgreSQL 16.2. Checks 227 (`System.Guid.ReadValue`) and 993 (`System.ToString(Guid)`) flipped to passing, which is what the ticket predicted. Check 717 (`System.NameFromGuid`) still fails, also as predicted: its recorded expectation is `12345678_91ab_cdef_abcd_0123456789ab`, the underscored identifier with no prefix, and the engine prefixes it - so correcting the map to the engine's answer left the check failing on its own expectation. No expectation was edited. A `KnownFailureFamilies` entry for it now points at `device-corpus-expectations-the-engine-contradicts`, which is the fifth case that family holds. Check 223 (`System.Guid.AsString(String)`) passed before and after, and that is itself worth knowing - see the known gaps.

Family counts from the run, all on the `Device Case … failed` lines: 104 *No transaction in progress*, 29 *failed to throw*, 3 `ReadAsString`, 1 `ToString(Money)`, 1 `NameFromGuid`, 2 `GroupName`, 2 `UserID compared sensitively`, 1 keyless `Binary`. 45 distinct messages.

## The three the ticket asked me to check

The ticket's second TODO asked me to look at the rest of the `System.Guid` block and report. What I found:

- **`System.Guid(System.String)`, `Guid.AsString(System.String)` and `Guid.WriteValue` were all three defective, and reachable from ordinary D4 today** - not latent-and-dormant. A bare projection over any of them *worked*, because the device read the character string back and `PostgreSQLGuid.ToScalar` converts a string to a `Guid` itself; that is why no corpus check caught them and why check 223 passes. The moment the value has to be a `uuid` - a restriction, a join, a key lookup - the server refuses the statement with *operator does not exist: uuid = character varying*. Measured by hand on 16.2 with `Count(G1 where G = Guid(S))` before and after. So these are real defects with a one-cast fix at the same site, fixed here rather than filed.
- **The `iEqual`/`iCompare`/`iLess`/`iGreater` family over `Guid` is `uuid` against `uuid`,** so no conversion arises and nothing in this ticket touches it. I did measure whether PostgreSQL's `uuid` order is D4's, because `device-pushdown-comparison-and-order-semantics` records that SQL Server's is not: **on PostgreSQL they agree**, at all four places the question can turn - the high bit of each of the four groups .NET's `Guid.CompareTo` compares as a number (`80000000-…`, `…-8000-…`, `…-8000-…`, `…-8000-…`, each against `00000000-0000-0000-0000-000000000001`): device and engine both answer "not less", four for four. That matches what the blocked ticket says D4's order is - the plain byte string of the written form - and PostgreSQL's `uuid` comparison is exactly that. The corpus's two `Guid` ordering checks are not in this device's failure list either. Nothing widened; the finding is recorded here for that ticket.

## Known gaps

- **The suite cannot catch the three text-to-`uuid` maps through the corpus, and still cannot.** Check 223 drives `Guid.AsString(String)` through a projection, which is the shape that hid the defect, and it passed on the broken device. What covers them now is the new C# case's restriction half plus the golden. A reviewer who wants the corpus to cover it would have to add a check, which means editing the corpus - out of scope here and a separate decision.
- **Nothing covers a nil `Guid`.** None of the six maps is probed with a nil, by this ticket or by the corpus's `Guid` checks. `::varchar` and `::uuid` over `null` are both `null` in PostgreSQL, so I expect no change, but I did not measure it and the pre-fix maps had no nil handling either.
- **The `Look for` cell of the migration-notes entry carries six terms** where that record's own guidance says three or four is normal: `Guid`, `NameFromGuid`, `ReadValue`, `AsString`, `ToString`, `uuid`. The entry is about six distinct maps and the ticket asked for five of the six by name. Cut it if you disagree; `Guid` and `uuid` are the two that discriminate.
- **`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is 1,820 lines** (`wc -l`), up 152. The sibling's review recorded the same size concern and parked nothing, because no open ticket claims a split and it serves no current-release anchor. Unchanged here.
- **`CompareWithTheEngine` is a private helper on the fixture** and is the first of its kind there. Its sibling `EveryRenderingMapReturnsTheTextTheEngineReturns` has the comparison inline and was left alone: factoring the two together is the `NOTE:` that case already carries, which names the moment to do it (the `ToString(Money)` arm of `bug-mssql-device-operator-coverage-failures`), and doing it now would be a third shape rather than a second.
- **The `Guid` maps are not version-conditional and nothing in `SystemCatalog.d4` is**, so this holds on every PostgreSQL version the device supports. Measured on 16.2 only; `uuid_out` has rendered lower case since the type was introduced in 8.3, but I did not run a second version.

## Nothing was filed; two arms were appended

No ticket was created. Everything found resolved at the site this ticket owns, except the SQL Server half, whose site is already claimed: `grep -rl` over the board finds `tickets/fix/bug-mssql-device-operator-coverage-failures` naming `libraries/MSSQLDevice/Source/SystemCatalog.d4` and listing `System.Guid.ReadValue(Guid)` check 227 with the identical error. Two arms were appended to that ticket, in a section dated today:

- **`Guid.ReadValue` on the SQL Server device is the same defect**, and the fix shape is now proven: render the identifier as text, which there is `Convert(varchar(36), Lower({0}))` - the device's own `ToString(Guid)` - with the `Lower` that this device does not need.
- **`NameFromGuid` on the SQL Server device omits the `Object_` prefix the engine adds**, measured on LocalDB: `replace(lower(@g), '-', '_')` gives `1d00f663_1111_…`. No check reports it, because check 717's own expectation omits the prefix too - so the corpus agrees with that device and disagrees with the engine, which is the mirror image of this device's remaining failure.

No tripwire was parked: the two concerns above are a sibling device's defects at a claimed site, not conditional ones, and everything else found is fixed or recorded in the known gaps.

`tickets/implement/3-bug-pgsql-device-operator-coverage-failures` has this ticket as a `prereq:` and its table predicts this flip (227, 717, 993 as this ticket's, 3 checks); its own arithmetic against the 58 now standing is its stage's to re-check, exactly as the sibling ticket's review left it. Nothing in it is wrong today.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, three times (after the catalog change, after the golden case, after the roll-up edits).

Targeted tests, the implement-stage set for the files changed:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests" --logger "console;verbosity=normal"
```

29 cases, 28 passed, 1 skipped - the skip is `TheDeviceCoverageCorpusRunsAgainstTheServer` reporting its roll-up as an NUnit warning by design. 1 m 55 s. Both golden fixtures are in the filter because the corpus they share is one file and this change added a case to it, which writes a file for each device. The SQL Server *live* fixture was not run: nothing in that device changed, and the only MSSQL file this ticket adds is a golden the golden fixture covers and which passes. Then two single-case runs of `EveryGuidMapAnswersWhatTheEngineAnswers`, one with the pre-fix device assembly in the layout (fails, naming all six maps) and one with the fix restored (passes); the layout was rebuilt afterwards and the assembly hash checked back to the fixed one.

The goldens were regenerated with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` over the same filter - 40 files written, 0 deleted, only the two new ones differing from what was checked in - and an update run always fails by design, so that run's failure is not a result.

Doc checkers, 0 errors: `python tools/docs-migration-notes/check_notes.py` (309 entries, 28 pages), `python tools/docs-size-check/check_size.py` (54 files), `python tools/docs-link-check/check_links.py` (4,228 links), `python -m unittest discover -s tools/docs-migration-notes` (9 tests).

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written.

## Documentation

The migration-notes entry is on `docs/migration-notes/devices-and-connections/the-postgresql-device.md`, the child page the sibling ticket cut, which is now 2,281 words of 4,000 - no page had to be split. The parent is untouched at 2,726. Its `pages.tsv` line is added (key `c88bc63b428a`), and the three places that describe what the child page carries - the page's own intro, `docs/migration-notes.md` and `docs/README.md` - name the `Guid` conversions now, which is the omission the sibling's review had to fix for the rendering entry.

The roll-up is recorded in four places and all four were changed together: the fixture's own remarks, `AGENTS.md`'s `LivePGSQLDeviceTest` bullet (whose enumeration of the fixture's cases was stale by four cases and now says fifteen), `docs/users-guide/dataphor-service.md` under *What still fails, and what is not yet proved* (which gains a fourth *family that has gone* paragraph), and this ticket. No architecture page needed text: this is a translation fix, not a design.

## Reproducing it

A scratch cluster from the installed PostgreSQL 16 binaries, no Docker. `pg_ctl start` never returns to an agent's shell, so start it detached and check the log in a separate command:

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
printf "port = 15432\nlisten_addresses = '127.0.0.1'\n" >> "$SCR/pgdata/postgresql.conf"
# then, from PowerShell: Start-Process pg_ctl.exe -ArgumentList "-D","$SCR\pgdata","-l","$SCR\pg.log","start"
```

Stop it with `pg_ctl -D "$SCR/pgdata" -m fast stop` before handing off. For the by-hand probes: copy `artifacts/layout/debug/Libraries`, then `dataphor.exe d4 run --in-process --instance <n> --library-directory <copy> --instance-directory <temp>` over a script that registers `PGSQLDevice`, `SetLibrary`s to it, creates a `PostgreSQLDevice.PostgreSQLDevice` device and a device user, and ends each probe in `raise Error(...)` to get the value to the console. To see the *pre-fix* behaviour without reverting the tree, copy the HEAD build of `AlphoraPGSQLDevice.dll` into a second copied `Libraries` folder with its own instance directory - `SystemCatalog.d4` is an embedded resource of that one assembly, so a translation change travels with it. Do not let the harness tree-kill a `pg_ctl start` it has moved to the background: it takes the server with it and the cluster then needs re-initialising.
