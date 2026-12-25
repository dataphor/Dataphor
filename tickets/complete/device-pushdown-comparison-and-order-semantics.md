description: Dataphor now has a stated rule for tables kept in SQL Server or PostgreSQL - the database's own way of comparing and sorting is what an application gets. The user's guide, the test records and the comments in the code state that rule instead of calling it an open question.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md
files: docs/architecture/devices/whose-answer-a-device-gives.md, docs/users-guide/dataphor-service.md, docs/reference/system-library/operators/System.CompareText.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceNilTruthMapProbe.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/StringNodes.cs, AGENTS.md
difficulty: medium
----
# Whose comparison and order a device gives: the ruling, applied

*Decided, applied 2026-12-24: none of the listed options; the owner's note was "Analyze the implementation and give a reasonable judgement; do not send this back for a ruling."*

**The judgement.** A device answers a comparison, an order or a range by its database's rules. An operator whose meaning does not depend on comparing two values still owes the engine's answer. The rule is in [Whose answer a device gives](../../docs/architecture/devices/whose-answer-a-device-gives.md) and in the plan's WS7 section.

## What was done

- The user's guide has a section, *Comparing and sorting in a database*: what an application gets and what to do about it. The passages that called this an open question link to it.
- `DeviceCoverageCorpus.DatabaseAnswerRule` stands beside `EngineAnswerRule`, and the live fixtures' known failures name one of the two rules instead of this ticket. The two PostgreSQL `UserID` checks, 1017 and 1018, are under `EngineAnswerRule`, because the engine agrees with PostgreSQL there.
- The `CompareText` reference page promises the sign of the result and not -1 or 1.
- Accepted-tradeoff `NOTE:` lines are at `MSSQLGuid`, at the text comparison maps of both SQL devices, at PostgreSQL's `Byte` type map and at `StringCompareTextNode`.

No operator map, engine code or corpus check changed, so there is no migration note and no new test.

| Server | Apply | Fail | Engine's answer is right | Database's rules | `feat-let-a-sql-device-key-a-binary-column` |
|---|---|---|---|---|---|
| SQL Server 2016 LocalDB | 962 | 57 | 44 | 10 | 3 |
| PostgreSQL 16.2, `English_United States.1252` | 936 | 57 | 32 | 22 | 3 |

## Review findings

**Checked.** The whole of `ticket(implement): device-pushdown-comparison-and-order-semantics`, before the handoff; each factual claim in the new guide section, against live servers through the product where it could be; the failure families against the roll-up of a fresh run; every remaining mention of this ticket's slug, and every "open question", "ruling" and "blocked ticket" in `docs/`, `src/`, `libraries/`, `tests/` and `AGENTS.md`; links, page sizes and the other documentation gates.

**Found and fixed here (minor).**

- **The guide's advice on `CompareText` was wrong for some PostgreSQL databases.** It said the operator ignores case wherever it runs, apart from a few letters outside ASCII. In a database created with the `C` locale, PostgreSQL's `lower()` folds only A to Z. Measured through a PostgreSQL device: a `CompareText` of `É` with `é` matches in the engine and does not match in that database. The guide, the architecture page and the comment at the PostgreSQL map now say so.
- **SQL Server ignoring blanks at the end of text was not mentioned.** `'a'` equals `'a '` there under every collation tried, a case-sensitive and a binary one included, and in `CompareText` as well; the engine and PostgreSQL tell them apart. It is a comparison, so the rule covers it, but a reader told only to choose a case-sensitive collation would have been misled. The guide and the architecture page now say it.
- **A contradictory comment on `MSSQLGuid`.** Its summary said SQL Server compares a `uniqueidentifier` "using string semantics", directly above the new note saying it compares from the last six bytes. The old line is removed.

**Checked and right.**

- The guide's advice to copy rows into a session table holds when the statement names no device, even where the library's default device is a SQL Server: the table is created in `System.Temp` and compares as the engine does.
- `UserID('bob') = UserID('BOB')` is false in the engine.
- The ten SQL Server failures under the database rule are eight over letter case and two over `Guid` order, as stated.

**Major findings: none, so no ticket was filed.** The code change is comments and the names of owners in test tables. The `C`-locale difference was weighed as a possible defect and not filed: the fold is the server's own table, as already recorded for a dotless `i` on SQL Server, and no other fold is available on every PostgreSQL installation.

**Tripwires: none new.** Each accepted-tradeoff `NOTE:` the implement stage added states what was declined, why, and when to look again.

**Tests: none added or cut.** Nothing the product does changed, and the live fixtures already pin the behaviour.

**Left alone.** A history row in `docs/modernization-plan.md`, K71 in `known-defects.md` and two open tickets still name this slug; all use it as history or as a commit title. The reference pages for `StartsWith`, `EndsWith` and `System.String` describe D4 and do not mention devices.

### What was run

After the fixes, Debug: `dotnet build Dataphor.slnx`, 0 errors. Then one set, in four processes at once, about 3 minutes together, each with exit code 0:

- `LiveDeviceTest` against SQL Server 2016 LocalDB: 25 passed, and the corpus case gave its recorded warning (962 apply, 57 fail).
- `LivePGSQLDeviceTest` against PostgreSQL 16.2: 34 passed, and the corpus case gave its recorded warning (936 apply, 57 fail).
- `DeviceTranslationGoldenTests` for both devices, `ReferenceSignatureGoldenTest`, `MetadataTagNameTest`, `EngineResourceTest` and the whole of `ParserRoundTripCorpusTest`: 697 passed, 19 skipped, none failed.
- The neighbouring coverage scripts `StringLibrary`, `Globalization`, `Sorts`, `Aggregates`, `AggregateOperators`, `GuidLibrary` and `LongAggregates`: 7 passed.

`check_links.py`, `check_size.py`, `check_notes.py`, `check_d4.py`, `check_quotes.py` and `check_paths.py`: 0 errors. The Release configuration was not built here; CI builds it.

## Known gaps

- Checks 388, 423 and 659 on PostgreSQL have no pattern, on purpose, because they turn on the cluster's locale. The corpus itself was not run on a cluster with another locale.
