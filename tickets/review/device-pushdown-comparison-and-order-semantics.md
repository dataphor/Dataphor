description: Dataphor now has a stated rule for tables kept in SQL Server or PostgreSQL - the database's own way of comparing and sorting is what an application gets. The user's guide, the test records and the comments in the code called this an open question and now state the rule; check that they do it correctly.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md
files: docs/users-guide/dataphor-service.md, docs/reference/system-library/operators/System.CompareText.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceNilTruthMapProbe.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/StringNodes.cs, AGENTS.md
difficulty: medium
----
# Whose comparison and order a device gives: the ruling, applied

*Decided, applied 2026-12-24: none of the listed options; the owner's note was "Analyze the implementation and give a reasonable judgement; do not send this back for a ruling."*

**The judgement.** A device answers a comparison, an order or a range by its database's rules. An operator whose meaning does not depend on comparing two values still owes the engine's answer. The rule is in [Whose answer a device gives](../../docs/architecture/devices/whose-answer-a-device-gives.md) and in the plan's WS7 section, both written by the plan stage and not changed here.

This stage changed documentation, comments and which rule each known failure is filed under. No operator map, engine code or corpus check changed, so there is no migration note and no new test.

## What changed

- **`DeviceCoverageCorpus.DatabaseAnswerRule`** is new, beside `EngineAnswerRule`, and names the architecture page. The live fixtures' entries that named this ticket now name a rule. No pattern changed.
- **`UserID` moved to the other rule.** Checks 1017 and 1018 record that two `UserID` values differing only in case are equal. The engine answers `false` for `UserID('bob') = UserID('BOB')`, measured again here, so PostgreSQL agrees with the engine and the two are under `EngineAnswerRule`. They pass on SQL Server only where the collation ignores case.
- **The user's guide** has a new section, *Comparing and sorting in a database*: what an application gets, and what to do about it. The passages that called this open now link to it. The PostgreSQL text also said that both kinds of type-check failure fail the same way on SQL Server. That was wrong for the `UserID` pair and is corrected.
- **The `CompareText` page** promises the sign and not -1 or 1. Its declaration and examples are unchanged; the three examples were run in the engine and are right.
- **The migration-notes introduction, `AGENTS.md` and the comments** state the rule or point at the page.
- **Accepted-tradeoff `NOTE:` lines** are at `MSSQLGuid`, at the text comparison maps in each `SystemCatalog.d4`, at PostgreSQL's `Byte` type map and at `StringCompareTextNode`.

## The failures by owner, measured 2026-12-25

| Server | Apply | Fail | Engine's answer is right | Database's rules | `feat-let-a-sql-device-key-a-binary-column` |
|---|---|---|---|---|---|
| SQL Server 2016 LocalDB | 962 | 57 | 44 | 10 | 3 |
| PostgreSQL 16.2, `English_United States.1252` | 936 | 57 | 32 | 22 | 3 |

The set of failing checks on each server is the same before and after the change.

## The owner's application

`tickets/.logs/target-application.txt` now exists, so the application the owner's note points at was looked at, read only and briefly, by counting patterns. Nothing seen contradicts the judgement. This was not a study of what its queries depend on.

## What was run

Debug build: 0 errors. Everything below passed, or gave the recorded known-failure warning.

- `LiveDeviceTest`: 25 passed, plus the corpus case. `LivePGSQLDeviceTest`: 34 passed, plus the corpus case.
- `DeviceTranslationGoldenTests` (both devices), `ReferenceSignatureGoldenTest`, `MetadataTagNameTest`, and the `SystemCatalog` cases of `ParserRoundTripCorpusTest`: 30 passed, no golden changed.
- `check_links.py` with the workflow's options, `check_size.py`, `check_notes.py`, `check_d4.py`, `check_quotes.py`, `check_paths.py`: 0 errors.

After those test runs one doc comment in `DeviceCoverageCorpus.cs` was rewrapped, and the solution was built again.

## Known gaps

- Checks 388, 423 and 659 on PostgreSQL still have no pattern, on purpose, so nothing fails if one starts passing. The remark says they turn on the cluster's locale. That is reasoned from what they compare; no cluster with another locale was run.
- The guide advises a case-sensitive collation to tell case apart on SQL Server. This repository has measured that only for `StartsWith` and `EndsWith` (2026-12-11) and for `CompareText`. The guide does not claim such a database matches D4 in every way.
- The reference pages for `StartsWith`, `EndsWith` and `System.String` say comparison is case-sensitive and do not mention a device. They describe D4 and were left alone.
- Two places still name this ticket's slug outside `tickets/`, besides the plan's WS7 paragraph: a history row in `docs/modernization-plan.md` and K71 in `known-defects.md`, which quotes a commit title. Neither calls the question open.
- The Release configuration was not built.
