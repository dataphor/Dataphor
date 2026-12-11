description: Reading a date, a time of day or a timestamp back as text from a SQL Server database gives text no application would expect - a time of day comes back as a date in 1900 with its seconds missing, a date comes back with a time stuck on it, and any time in the midnight hour writes its hour as 0 instead of 12. The stored values are correct; this corrects the five translations that render them, so a database server answers what the Dataphor engine itself answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections.md
difficulty: medium
repro: verified
----
## What is wrong

The SQL Server device registers six operator maps that render a date, a time of day or a timestamp as text, and five of the six disagree with what the Dataphor engine gives for the same expression. An application therefore gets one answer when an expression is evaluated in the engine and a different one when the same expression is pushed into a SQL Server device, and which happens depends only on whether the expression sat over a device table.

**The engine is the specification, and it has exactly one rule per type.** A D4 `Time` is a .NET `DateTime` whose date part is ignored; a `Date` is one whose time part is ignored. Three accessor nodes and three conversion nodes render them, and the two sets agree with each other:

| D4 type | `ReadAsString` accessor | `ToString(x)` | .NET format | What it gives, measured |
|---|---|---|---|---|
| `Time` | `TimeAsStringReadAccessorNode` | `TimeToStringNode` | `"T"` | `2:30:45 PM`, `12:00:45 AM` |
| `Date` | `DateAsStringReadAccessorNode` | `DateToStringNode` | `"d"` | `3/4/2026`, `2/4/2004` |
| `DateTime` | `DateTimeAsStringReadAccessorNode` | `DateTimeToStringNode` | `"G"` | `3/4/2026 12:00:45 AM` |

The accessors are in `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs` and the conversion nodes in `src/engine/DAE/Runtime.Instructions/DateTimeNodes.cs`; the `ToString` operators are declared in `src/engine/DAE/Schema/SystemCatalog.d4` lines 35-38. The right-hand column was measured on this machine on 11 December 2026 with .NET's own formatter in the culture the suite runs in (`en-US`): `[datetime]'1900-01-01 14:30:45'.ToString('T')` and friends.

**The corpus agrees with the engine about `ToString`, which settles what the text should be.** The device-coverage corpus of `tests/libraries/TestFramework.Coverage.Devices` was written in 2004, before any of this was ported, and its recorded expectations for `ToString` over all three types are the engine's rendering exactly: check `System.ToString_System_Date_` expects `12/25/2004` and `1/1/1951`, `System.ToString_System_DateTime_` expects `1/2/2004 2:01:01 AM`, and `System.ToString_System_Time_` expects `12:21:32 PM`, `11:12:56 PM`, `1:56:21 AM` and `4:30:00 AM` (`InsertDeviceCase.d4` lines 1013, 1014 and 1021). So there is an independent record of what this text is meant to be, it matches the engine, and this ticket does not need the open question in `tickets/blocked/device-pushdown-comparison-and-order-semantics` answered first. That question - whether a *conversion* pushed into a database server is promised to give the engine's answer at all - is still worth reading before starting, but none of the five outputs below is a defensible alternative rendering under either answer to it.

The corpus's expectations for `ReadAsString` are a different matter and are **not** this ticket's business: see *What this ticket does not touch* below.

## The five maps, and what each gives today

All five are in `libraries/MSSQLDevice/Source/SystemCatalog.d4`. Every output below was measured on 11 December 2026 against SQL Server 2016 SP1 LocalDB (`(localdb)\MSSQLLocalDB`, 13.0.4001.0) by running the generated expression through `sqlcmd` directly.

**Arms one to three - a rendering map that is a bare `Convert(varchar, ...)`.** Lines 149, 163 and 177 translate `System.DateTime.ReadAsString`, `System.Time.ReadAsString` and `System.Date.ReadAsString` to `Convert(varchar, {{0}})`. With no style argument that is T-SQL's default `datetime` form, `Mon dd yyyy hh:miAM`, which is not any of the three renderings the engine has:

| Map | Value | Server gives | Engine gives |
|---|---|---|---|
| `System.Time.ReadAsString` | a time of 14:30:45 | `Jan  1 1900  2:30PM` | `2:30:45 PM` |
| `System.Time.ReadAsString` | a time of 00:00:45 | `Jan  1 1900 12:00AM` | `12:00:45 AM` |
| `System.DateTime.ReadAsString` | 2026-03-04 00:00:45 | `Mar  4 2026 12:00AM` | `3/4/2026 12:00:45 AM` |
| `System.Date.ReadAsString` | 2004-02-04 | `Feb  4 2004 12:00AM` | `2/4/2004` |

Four things are wrong across those rows: a date on a value that has none, a time on a value that has none, no seconds anywhere, and no space before the meridiem. The device represents a D4 `Time` as a `datetime` on 1900-01-01 - its `System.Time` selectors build one with `DateAdd(ss, ..., cast(0 as DateTime))` - which is where the 1900 in the first two rows comes from.

**Arms four and five - a twelve-hour clock with no hour 12 in the midnight hour.** Lines 630 and 632 translate `System.ToString(System.DateTime)` and `System.ToString(System.Time)`, and both are hand-built from `DatePart` calls rather than a `Convert`. Their hour arm is `case when DatePart(hh,{{0}}) > 12 then ltrim(str(DatePart(hh,{{0}}) - 12)) else ltrim(str(DatePart(hh,{{0}}))) end`. An hour of 0 satisfies neither `> 12` nor anything else, so it falls to the `else` and renders `0`: a value anywhere in the midnight hour comes back as `0:00:45 AM` where the engine gives `12:00:45 AM`, and a timestamp as `3/4/2026 0:00:45 AM` where the engine gives `3/4/2026 12:00:45 AM`. A twelve-hour clock has no hour 0. The meridiem arm of both is separately correct (`< 12` then `AM`), so only the hour digit is wrong, and only in that one hour - which is why the corpus's four `ToString(Time)` values, none of them in the midnight hour, pass today.

**The sixth map is already right.** Line 631, `System.ToString(System.Date)`, is hand-built and gives the engine's `"d"` rendering for every value measured. It needs no change in substance; see the last TODO for the one cosmetic edit proposed for it.

## The fix: three texts, one per type, shared by both kinds of map

Because the engine's `ReadAsString` accessor and its `ToString` node use the same .NET format string for a given type, the device needs **one rendering expression per type**, used by both maps. Write each of the three byte-identically in both places, so a `grep` of the file shows the rule rather than six variants of it.

The time-of-day text, for `System.Time.ReadAsString` (line 163) and `System.ToString(System.Time)` (line 632). This is today's line 632 with one branch inserted at the front of the hour arm - `when DatePart(hh,{{0}}) = 0 then '12'` - and nothing else changed:

```
(case when DatePart(hh,{{0}}) = 0 then '12' when DatePart(hh,{{0}}) > 12 then ltrim(str(DatePart(hh,{{0}}) - 12)) else ltrim(str(DatePart(hh,{{0}}))) end + ':' + case when DatePart(mi,{{0}}) < 10 then '0' + ltrim(str(DatePart(mi,{{0}}))) else ltrim(str(DatePart(mi,{{0}}))) end + ':' + case when DatePart(ss,{{0}}) < 10 then '0' + ltrim(str(DatePart(ss,{{0}}))) else ltrim(str(DatePart(ss,{{0}}))) end + ' ' + case when DatePart(hh,{{0}}) < 12 then 'AM' else 'PM' end)
```

The date text, for `System.Date.ReadAsString` (line 177) and `System.ToString(System.Date)` (line 631). This is today's line 631 with the outer parentheses every other hand-built translation in the file carries:

```
(ltrim(str(DatePart(mm,{{0}}))) + '/' + ltrim(str(DatePart(dd,{{0}}))) + '/' + ltrim(str(DatePart(yyyy,{{0}}))))
```

The timestamp text, for `System.DateTime.ReadAsString` (line 149) and `System.ToString(System.DateTime)` (line 630) - the date text, a space, and the time-of-day text, which is today's line 630 with the same one branch inserted:

```
(ltrim(str(DatePart(mm,{{0}}))) + '/' + ltrim(str(DatePart(dd,{{0}}))) + '/' + ltrim(str(DatePart(yyyy,{{0}}))) + ' ' + case when DatePart(hh,{{0}}) = 0 then '12' when DatePart(hh,{{0}}) > 12 then ltrim(str(DatePart(hh,{{0}}) - 12)) else ltrim(str(DatePart(hh,{{0}}))) end + ':' + case when DatePart(mi,{{0}}) < 10 then '0' + ltrim(str(DatePart(mi,{{0}}))) else ltrim(str(DatePart(mi,{{0}}))) end + ':' + case when DatePart(ss,{{0}}) < 10 then '0' + ltrim(str(DatePart(ss,{{0}}))) else ltrim(str(DatePart(ss,{{0}}))) end + ' ' + case when DatePart(hh,{{0}}) < 12 then 'AM' else 'PM' end)
```

The file is a `String.Format` template - `{0}` is the device name and `{{0}}` is the operator's first operand - so the operand is written `{{0}}` as above and as every other translation in the file writes it.

**All three were measured.** Each of the three expressions above was run through `sqlcmd` against the same LocalDB on 11 December 2026 over nine values: 14:30:45, 00:00:45, 00:00:00, 12:00:45, 09:05:03, 2026-03-04 00:00:45, 2004-02-04 11:01:01, 1978-09-15 23:59:59 and `NULL`. Every one matched .NET's own `"T"`, `"d"` and `"G"` for that value character for character, and `NULL` propagated to `NULL` rather than to text. The write side needs no change and was measured too: `Convert(DateTime, <text>)`, which is what the `AsString` selectors and the `WriteAsString` accessors translate to, parses `2:30:45 PM`, `12:00:45 AM`, `3/4/2026 12:00:45 AM` and `3/4/2026` back to the right value, so the round trip holds.

### Two alternatives weighed and rejected

**`FORMAT({{0}}, 'T', 'en-US')`** and its `'d'` and `'G'` siblings. T-SQL's `FORMAT` takes .NET format strings and calls .NET's own formatter, so it would name the very format string the engine names - correctness by construction, in one line instead of twelve `DatePart` arms. It was measured over the same nine values and agreed with the engine on every one. Rejected for two reasons. `FORMAT` arrived in SQL Server 2012, and these six maps are registered outside this script's version branches, so they apply to every server the device supports - the script still carries an `if LIsMSSQL70` branch, and a server older than 2012 would fail at run time with *FORMAT is not a recognized built-in function name*, not at registration. And `FORMAT` marshals into the CLR once per row where the arithmetic above stays in the SQL engine; the difference was not measured here, so take it as a direction and not a factor.

**A `dbo.DAE_*` support function** holding the rendering, as `dbo.DAE_DTDatePart` and `dbo.DAE_VersionNumberToString` already do for other maps. It would remove the duplication outright. Rejected because it adds to the set of objects the device installs in the application's database - a compatibility surface - to save text in a file, and a scalar function is a per-row call with the same shape of cost as `FORMAT`.

So the duplication stays: three texts, each written twice, as catalog data. Say so in a comment above them (see the TODOs) rather than leaving the next reader to wonder.

## What this ticket does not touch

**The corpus's `ReadAsString` expectations.** After this change the corpus check `System.Date.ReadAsString_System_Date_` should pass - it expects `2/4/2004`, which is the engine's rendering - but the three `ReadAsString` checks over `Time` and `DateTime` will still fail, and this ticket must leave them alone. Their recorded expectations disagree with the engine, and with each other: the `Time` check expects a twenty-four-hour `11:01:00` for `Time(11,1,1)`, which does not even match its own input, and the `DateTime` check has two sequences expecting two different forms for the same operator (`2/4/2004 11:01:01` and `2004-2-4 11:01:01`), so they cannot both pass whatever any device does. `bug-mssql-device-operator-coverage-failures` owns what the corpus ought to expect, and the project rule is firm: never edit an expected value in a corpus check, because there is no reference runtime to re-derive it from. The evidence above has been appended to that ticket and to `bug-pgsql-device-operator-coverage-failures`.

**The PostgreSQL device.** Its `Time` rendering was corrected by `bug-pgsql-device-time-is-timestamp` and matches the engine; its `Date` and `DateTime` rendering (`substr(({{0}})::varchar, 1, 10)` and `({{0}})::varchar`, giving ISO text) does not, and that is family 8 of `bug-pgsql-device-operator-coverage-failures`, which already lists exactly those checks. Do not fix PostgreSQL here. Its golden for the shared test case will change when the case gains columns, and recording today's PostgreSQL text is the right outcome for this ticket.

**The commented-out case-insensitive device map.** Lines 679-751 of the file are inside a `/* */` and hold a second copy of these maps for `System.IString`, including the same broken hour arm; they are dead text, not a live defect. The last TODO says what to do with them.

## Verification

A golden case covers all six maps with no database server. `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` already pins arm two (`Convert(varchar, "T1"."Clock") as "S"`), and the `Query.Extend.Time` case in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` line 428 is where the remaining five reads belong. The `AllTypes` table of that fixture has a column of each type - `Stamp : DateTime`, `Calendar : Date`, `Clock : Time` (lines 268-270) - so one case can hold all six.

A live check is available on this machine and is worth the two minutes: `LiveDeviceTest` runs the device-coverage corpus against the server `DATAPHOR_TEST_MSSQL` names, and `(localdb)\MSSQLLocalDB` answers. It is the only thing in the tree that compares the *text a server returns* with what the corpus expects, so it is what shows the `Date` check turning green.

## TODO

- Read `tickets/blocked/device-pushdown-comparison-and-order-semantics` first - it is the general question about conversions pushed into a server, and one paragraph of context is all it costs.

- Replace the translation of the three `ReadAsString` maps in `libraries/MSSQLDevice/Source/SystemCatalog.d4` - `System.DateTime.ReadAsString` (line 149), `System.Time.ReadAsString` (line 163) and `System.Date.ReadAsString` (line 177) - with the timestamp, time-of-day and date texts above. Keep the rest of each line as it is, `DAE.IsSystem` tag included.

- Insert the `when DatePart(hh,{{0}}) = 0 then '12'` branch at the front of the hour arm of `System.ToString(System.DateTime)` (line 630) and `System.ToString(System.Time)` (line 632), so each becomes byte-identical to the text its `ReadAsString` sibling now carries.

- Add a comment above the `System.ToString` block naming the rule: these maps render the engine's `"G"`, `"d"` and `"T"` in `en-US`, the same text is written twice per type because a translation string cannot be factored out of a catalog script, and a non-English engine culture would need the culture in all six. The equivalent comment in `libraries/PGSQLDevice/Source/SystemCatalog.d4` at lines 145-148 is the pattern and says the same thing about AM and PM being spelled in English.

- Preserve the file's CRLF line endings, its absence of a byte-order mark, and the existing indentation of every line touched (a tab, then spaces, on the `ReadAsString` lines; tabs on the `ToString` lines).

- Extend the `Query.Extend.Time` case in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` (line 428) with the five rendering reads it does not have: `ToString(Clock)`, `ReadAsString(Stamp)`, `ToString(Stamp)`, `ReadAsString(Calendar)` and `ToString(Calendar)`. Give each a short column name in the style of the existing ones. Extend the comment above the case - it currently says the extend covers "the five maps a restriction never reaches" - to say that the case now pins every map that renders a date or a time as text on either device, which is the whole of what this class of defect is.

- Regenerate both goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read both diffs. In `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` the `Convert(varchar, ...)` must be gone and the three new texts present; in `tests/goldens/devices/PGSQL/Query.Extend.Time.sql` expect PostgreSQL's ISO text for `Date` and `DateTime` and `to_char(..., 'FMHH12:MI:SS AM')` for `Time`, and leave it at that - recording it is the point.

- Build, then run the two golden fixtures: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"`.

- Run the live corpus pass against LocalDB and read the roll-up it reports as a warning: `sqllocaldb start MSSQLLocalDB`, then `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest"` (the variable names a server rather than a database, and `AGENTS.md` is where that form comes from; about two minutes, and `docs/users-guide/dataphor-service.md#which-sql-server-versions-work` has the figures). The `System.Date.ReadAsString` check should pass where it failed before, the `ToString` checks over all three types should still pass, and the two `DateTime` and one `Time` `ReadAsString` checks should still fail on their own expectations.

- Update the known-failure family in `tests/DAE.Server.Tests/LiveDeviceTest.cs` that names this ticket (the `\.ReadAsString\([A-Za-z]+\) failed` pattern, around line 155). It is attributed to a ticket that is finished once this lands, and only three of its four checks remain. Re-point it at `bug-mssql-device-operator-coverage-failures` and say in the comment what is left: the device now renders what the engine renders, and what these three record is the corpus's own expectation disagreeing with the engine - with the `Time` check's expectation not matching its own input, and the `DateTime` check's two sequences not matching each other. Keep the count honest to what the run reports.

- Add one entry to `docs/migration-notes/devices-and-connections.md`, in the same commit, per `tools/docs-migration-notes/README.md`. **The page has about 130 words of headroom**: it measured 3,870 words on 11 December 2026 against the 4,000-word cap (`python tools/docs-size-check/check_size.py --limit 3700` prints every page's count). So the entry has to be short - a sentence or two of change, three or four terms in `Look for`, two sentences of what to do. The terms are the strings an application contains: `ReadAsString`, `ToString`, `AsString`. What to do: a device's operator maps are catalog data kept under the device's `DAE.Registered` tag, so a catalog built before this change keeps the old text and a catalog rebuild or re-creating the device picks the new text up; nothing stored in the database changes. The `bug-pgsql-device-time-is-timestamp` entry on the same page is the pattern for that wording, at a length this one cannot afford. Then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`. If the entry will not fit, say so in the handoff rather than cutting the `Look for` cell - splitting that page is a separate piece of work.

- Add a `NOTE:` line to `tools/docs-migration-notes/README.md` recording the headroom as a tripwire: `docs/migration-notes/devices-and-connections.md` is within a few hundred words of the 4,000-word cap, so the next device change on it likely forces a split rather than an entry.

- Apply the same hour-arm correction to the three dead copies in the commented-out block at lines 729-731 (`System.ToIString` over `DateTime`, `Date` and `Time`), and close the parenthesis the `Date` one opens and never closes - as it stands that copy would generate T-SQL a server cannot parse. This is text inside a `/* */` and changes no behaviour; it is here so that reviving the case-insensitive device map, which is what that block is for, does not revive the defect with it.

- No architecture page is owed. There is no page for the SQL Server device under `docs/architecture/devices/` - only `postgresql-device.md` - and this change is a corrected translation rather than a new structure, so the migration note carries it. Do not add the text to the short root `docs/architecture.md`.
