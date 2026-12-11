description: Reading a date, a time of day or a timestamp back as text from a SQL Server database used to give text no application would expect; the five translations that got it wrong now render exactly what the Dataphor engine renders, measured character for character against a real server.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv, tickets/fix/bug-mssql-device-operator-coverage-failures.md
difficulty: medium
repro: verified
----
## What landed

The SQL Server device registers six operator maps that render a date, a time of day or a timestamp as text. Five disagreed with what the Dataphor engine gives for the same expression; all six now agree. The engine is the specification and it has one rule per type - `DateTime.ToString("G")` for a `DateTime`, `("d")` for a `Date`, `("T")` for a `Time`, confirmed by reading `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs` (lines 410, 449, 813) and `DateTimeNodes.cs` (lines 1476, 1490, 1504), where the accessor and the conversion node for each type name the same format string.

**The three `ReadAsString` accessors** were a bare `Convert(varchar, {{0}})`, which is T-SQL's default `datetime` form `Mon dd yyyy hh:miAM`. They now carry the rendering for their own type.

**`ToString(DateTime)` and `ToString(Time)`** were hand-built from `DatePart` calls whose hour arm tested only `> 12`, so an hour of 0 fell through to the `else` and rendered `0` - a twelve-hour clock has no hour 0. Each gained one branch at the front: `when DatePart(hh,{{0}}) = 0 then '12'`.

**`ToString(Date)`** was already correct and changed only by gaining the outer parentheses every other hand-built translation in the file carries, so that it is byte-identical to its new `ReadAsString` sibling.

There are now exactly three rendering texts, each written twice - once at the `ReadAsString` map and once at the `ToString` map - and a `grep` of the file shows the rule rather than six variants of it. A translation string is catalog data and cannot be factored out of the script, so the duplication is deliberate; a comment above the `ToString` block says so, and a two-line pointer at each of the three `ReadAsString` sites says to keep the pair in step.

## How correctness was established

**Directly, against a server and against .NET.** Each of the three texts was run through `sqlcmd` against `(localdb)\MSSQLLocalDB` (SQL Server 2016 SP1, 13.0.4001.0) over nine values - 14:30:45, 00:00:45, 00:00:00, 12:00:45, 09:05:03, 2026-03-04 00:00:45, 2004-02-04 11:01:01, 1978-09-15 23:59:59 and `NULL` - and the same values were rendered with .NET's own `"T"`, `"d"` and `"G"` in `en-US`. All twenty-four strings matched character for character, and `NULL` propagated to `NULL` rather than to text. The midnight-hour rows are the ones that matter: `00:00:45` renders `12:00:45 AM` and `2026-03-04 00:00:45` renders `3/4/2026 12:00:45 AM`, where before the change they were `0:00:45 AM` and `3/4/2026 0:00:45 AM`.

**Through the live corpus.** `LiveDeviceTest` is the only thing in the tree that compares the text a server actually returns with a recorded expectation. Its roll-up before this change failed four `ReadAsString` checks; it now fails three, `System.Date.ReadAsString` (case 120) having turned green - it expected the engine's `2/4/2004`, which is what the device now returns. Roll-up after: *962 applicable device cases (210 Type, 752 Operator), 962 recorded a result, 709 succeeded, 253 failed (5 Type, 248 Operator)*. No `ToString` check over any of the three types fails, before or after.

## Tests

No new fixture. The behaviour change is characterized by extending the one golden case that already pinned part of it, which is the lowest layer that shows it - it needs no database server.

| Test | What it verifies |
|---|---|
| `Query.Extend.Time` in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`, five new columns: `ToString(Clock) TC`, `ReadAsString(Stamp) RS`, `ToString(Stamp) TS`, `ReadAsString(Calendar) RD`, `ToString(Calendar) TD` | With the existing `ReadAsString(Clock) S`, the case now pins all six maps that render a date or a time of day as text, on both devices. The SQL Server golden shows the three texts and no longer shows any `Convert(varchar, ...)`; the PostgreSQL golden records what that device emits today. One case covers all six because the `AllTypes` table has a column of each type. |
| `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` | The generated T-SQL for all six maps. This is the regression guard: a map that drifts from the engine's rendering moves this file. |
| `tests/goldens/devices/PGSQL/Query.Extend.Time.sql` | PostgreSQL's text for the same six, recorded rather than fixed - `to_char(..., 'FMHH12:MI:SS AM')` for `Time`, and ISO text for `Date` and `DateTime` (`substr((x)::varchar, 1, 10)` and `(x)::varchar`), which is a known family of `bug-pgsql-device-operator-coverage-failures` and deliberately out of scope here. |

## What I ran

- `dotnet build Dataphor.slnx` - succeeded, 0 errors (203 pre-existing warnings, none from these files).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"` - **12 passed, 0 failed.**
- `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest"` - **0 failed, 2 passed, 1 "skipped"**, which is this fixture's pass state: the corpus case ends in `Assert.Warn` carrying the roll-up, and `dotnet test` renders a warning as Skipped. Reading the roll-up needs `--logger "console;verbosity=detailed"`. About 1m22s. `sqllocaldb start MSSQLLocalDB` first.
- `python tools/docs-size-check/check_size.py` - 52 files checked, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 305 entries on 26 pages, 0 errors. `python -m unittest discover -s tools/docs-migration-notes` - 9 tests, OK.

No wider or part run: per the project rules the implement stage runs targeted tests only. No pre-existing failure surfaced.

## For the reviewer: honest gaps

**Nothing automated asserts that the corrected text equals the engine's text.** The goldens pin the *generated SQL*, not the string a server returns, and the one fixture that compares returned text with an expectation - the live corpus - is exactly where the three surviving failures are, because those three recorded expectations are themselves wrong (see below). So the evidence that these six maps now agree with the engine is the direct nine-value measurement above, reproducible with `sqlcmd` in under a minute, and not a test. Whether that is worth closing, and how, is a judgement call: a fixture that evaluates the generated T-SQL against a live server and compares it with `DateTime.ToString` would be the real guard, and it would need a live server and a decision about where it lives.

**The midnight-hour branch has no automated coverage at all.** It is the defect's sharpest arm and the goldens do not evaluate SQL, so no fixture exercises hour 0; the live corpus's `ToString(Time)` values are none of them in that hour, which is why the defect passed its checks for years. Only the manual measurement covers it.

**Three places where I went past the ticket's literal instructions**, each worth a look:

- The ticket asked me to close the parenthesis that the dead `ToIString(System.Date)` copy opens and never closes. Its neighbour `ToIString(System.Time)` had the mirror defect - a stray *closing* parenthesis with nothing opening it - which the ticket did not mention. Both would generate T-SQL a server cannot parse, so I made all three dead copies byte-identical to their live siblings rather than fixing only the one named. This is text inside a `/* */` block (the commented-out case-insensitive device map) and changes no behaviour.
- The ticket asked for one comment above the `ToString` block. I also put a two-line pointer above each of the three `ReadAsString` maps, because the pairs that must stay byte-identical sit about 480 lines apart and the invariant is otherwise invisible at the end where it would most likely be broken. Cut them if you think the file is better without.
- I corrected family 4 of `tickets/fix/bug-mssql-device-operator-coverage-failures.md`: its count 4 → 3, its attribution from this ticket to itself, its check list with case 120 removed, and one sentence that said the `Date` check "should pass once the device's maps are corrected" (it does now). `LiveDeviceTest`'s known-failure family now points at that ticket, so leaving the row saying "already owned by [a ticket that just finished]" would have handed the next reader a contradiction.

**What the three surviving corpus failures are, and why no expectation was edited.** They fail on their own recorded values, not on the translation: the `Time` check expects a twenty-four-hour `11:01:00` for `Time(11,1,1)`, which does not match even its own input, and the `DateTime` check has two sequences expecting `2/4/2004 11:01:01` and `2004-2-4 11:01:01` for the same operator, so no device can pass both. The project rule is firm - there is no reference runtime to re-derive a corpus expectation from - so none was touched. What those expectations ought to be is `bug-mssql-device-operator-coverage-failures`.

**The migration-notes page is full.** `docs/migration-notes/devices-and-connections.md` had 130 words of headroom and now measures exactly 4,000 of its 4,000-word cap. The entry is therefore tighter than the ticket sketched: it names both defect shapes and keeps the full `Look for` cell (`ReadAsString`, `ToString`, `AsString`) and the catalog-rebuild instruction, but drops the literal example text and the format-string names. It passes the checker with zero margin, which means any later wording change on that page fails CI until someone splits it. Recorded as a tripwire (below).

## Tripwires parked

- `libraries/MSSQLDevice/Source/SystemCatalog.d4`, above the `ToString` block - a `NOTE:` recording that `FORMAT({0}, 'T', 'en-US')` would name the engine's own format string and was measured to agree on every value tried, but `FORMAT` arrived in SQL Server 2012 while these maps are registered outside the script's version branches, so an older server would fail at run time rather than at registration. If the supported floor ever rises past 2012, the twelve `DatePart` arms collapse to three `FORMAT` calls. The `dbo.DAE_*` support-function alternative was rejected for adding to the set of objects the device installs in an application's database.
- `tools/docs-migration-notes/README.md`, under "The word limit is not here" - a `NOTE:` that `devices-and-connections.md` is at exactly 4,000 of 4,000 words with no headroom left, so the next device or connection change that owes an entry has to split the page first rather than cut an entry to fit, and how (the three existing child pages under `devices-and-connections/` are the method, `pages.tsv` lines moving with the entries).

## Out of scope, deliberately

The PostgreSQL device's `Date` and `DateTime` rendering still gives ISO text rather than the engine's; that is a listed family of `bug-pgsql-device-operator-coverage-failures` and its golden records today's behaviour. The commented-out case-insensitive device map stays commented out. No architecture page is owed - there is none for the SQL Server device under `docs/architecture/devices/`, and this is a corrected translation rather than a new structure.

`tickets/blocked/device-pushdown-comparison-and-order-semantics` asks the general question of whether a comparison, an order or a conversion pushed into a database server is promised to give the engine's answer. It was read first, as the ticket directed, and does not gate this work: the device-coverage corpus's own `ToString` expectations over all three types are the engine's rendering exactly, so there is an independent record of what this text should be, and none of the five outputs this change replaced is a defensible alternative under either answer to that question.
