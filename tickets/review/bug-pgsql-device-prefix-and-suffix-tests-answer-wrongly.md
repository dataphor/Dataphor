description: For a table held in a PostgreSQL database, Dataphor answered "does this text begin with that text" and "does this text end with that text" wrongly in three cases; both are now written as a plain prefix and suffix test, and a new live test holds this family of operators to what the engine itself answers.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql, docs/migration-notes/devices-and-connections/the-postgresql-device.md, tools/docs-migration-notes/pages.tsv, tickets/blocked/device-corpus-expectations-the-engine-contradicts.md
difficulty: medium
repro: verified
----
## What changed

Two translation tags in `libraries/PGSQLDevice/Source/SystemCatalog.d4` (now lines 887 and 888, after a comment block): `System.StartsWith(System.String, System.String)` and `System.EndsWith(System.String, System.String)`. Each was arithmetic over the position at which the pattern was found and each is now a prefix or a suffix test:

```
System.StartsWith   case when left({{0}}, char_length({{1}})) = {{1}} then 1 else 0 end
System.EndsWith     case when right({{0}}, char_length({{1}})) = {{1}} then 1 else 0 end
```

Everything else in the diff follows from that: the new live test case, the regenerated golden, the migration-notes entry with its `pages.tsv` line, and one appended evidence section on a blocked ticket (below).

## The three defects, measured before and after

The fix ticket's table was re-measured end to end rather than taken on trust. Running the new test case against a live PostgreSQL 16.2 server **before** the catalog change reported exactly ten disagreements between what the device answers and what the engine answers for the same value. Six are this ticket's:

| expression | device before | engine | device after |
|---|---|---|---|
| `EndsWith("", "")` | False | True | True |
| `StartsWith("", "")` | False | True | True |
| `EndsWith("xyz", "")` | False | True | True |
| `StartsWith("xyz", "")` | False | True | True |
| `EndsWith("abcabc", "abc")` | False | True | True |
| `EndsWith("ab", "ab ")` | **True** | False | False |

The first four are the empty-pattern guard, the fifth is `position` reporting the first occurrence where the comparison wanted the last, and the sixth is the defect the fix ticket found by reading and this run confirms: `position` answers 0 for a pattern it does not find, and the old right-hand side `char_length(value) - char_length(pattern) + 1` is *also* 0 exactly when the pattern is one character longer than the value, so the two agreed and `EndsWith` said yes. Measured separately in `psql`: `EndsWith('ab', 'xyz')` was 1 before and 0 after.

**After** the change the case passes: 1 passed, 1 skipped (the SQL Server sibling, no `DATAPHOR_TEST_MSSQL` configured), 575 ms for the case and about 17 s for the fixture start.

## The other four disagreements, which are not this ticket's and were not fixed

The remaining four of the ten are `LastIndexOf` and `LastPos` over an **empty pattern**: the device answered `0` over an empty value and `3` over `"xyz"`, where the engine answers `-1` in both cases. That is the ruling `tickets/blocked/device-corpus-expectations-the-engine-contradicts` already owns — it names `LastPos` and `LastIndexOf` explicitly, and its check 722 records the device's answer rather than the engine's for the same question about `Pos`. The cause is that PostgreSQL's `position('' in x)` is **1** where T-SQL's `CharIndex('', x)` is 0, which is the whole reason the SQL Server device's two maps answer `-1` and agree with the engine by accident.

So, following the precedent that ticket itself records for `IndexOf` and `Pos` in the SQL Server sibling: the new case leaves `LastIndexOf` and `LastPos` out where the pattern is empty, **and only there**, with a comment at that point saying why, and the measurement is an appended arm of the blocked ticket (section dated 13 December 2026). Covering it would have decided an open ruling by accident, in a ticket about two other operators.

**This is the one place a reviewer should push hardest.** The alternative reading is that this is a plain defect in two more maps with a local fix, and that it should have been fixed here with its reproduction. The case for not doing that is that neither candidate answer in the ruling (`-1` or `0`) is what those maps give today, so any fix picks a side; the case against is that `3` is not a defensible answer under *either* side. Nothing in the roll-up moves either way — checks 611 and 612, the only two over these operators, are the blocked ticket's arm two and have never compiled.

## Tests, and what each verifies

One test case added, no test removed or weakened.

- **`LivePGSQLDeviceTest.EveryCharacterCountingMapReturnsWhatTheEngineReturns`** — the reproduction, and the guard over the whole family. Eleven rows × the eleven expressions, each asked twice: once as an extend over a table held on the device (translated and answered by the server) and once over the same value written as a literal (answered by the engine). It asserts nothing of its own, so it is not a second oracle beside the device-coverage corpus. Rows 4, 8, 9 and 11 are the four reproductions; the other seven make it a guard over `Length`, the four pads, `LastIndexOf` and `LastPos` as well. One `String` column rather than the sibling's two, and no nil row — both choices are argued in the remarks.

Run (Bash, with a throwaway PostgreSQL 16 cluster on port 15418 — `initdb` a trust-auth cluster from `C:\Program Files\PostgreSQL\16\bin`, no Docker):

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15418;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests"
```

**Result: 28 tests, 27 passed, 1 skipped, 1.83 minutes.** The skip is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which is reported as Skipped either way and whose roll-up comes back as a warning. Build: 0 errors, 2 warnings (both pre-existing, in Dataphoria).

Filters used, and why: the whole `LivePGSQLDeviceTest` fixture, because the catalog file it drives is the file changed and because the new case lives in it; `PGSQLDeviceTranslationGoldenTests`, because the golden is the other half of this case's guard and the change moves it. No part command and no wider run — this change touches one device's map table and nothing every script goes through.

## The corpus roll-up, and the one number that moved for a different reason

`TestFramework.Coverage.Base.TestDevice`: **936 applicable device cases, 936 recorded a result, 769 succeeded, 167 failed (3 Type, 164 Operator).**

Checks **195, 196, 749 and 750** — verified by grep over `tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4` to be the *only* four corpus cases that name either operator — are **not** in the failure list, so they passed over the old maps and pass over the new ones, and no recorded expectation moved. None of them uses an empty pattern, a repeated pattern or a pattern one character longer than the value, which is why all three defects survived a passing corpus.

The roll-up is one failure above the **166** last recorded for this device in the blocked ticket on 12 December. The extra one is check **992** (`ToString(Decimal)`), which that same ticket records as having joined its set when `bug-sql-devices-render-a-decimal-with-trailing-zeros` landed *after* that measurement; it is in this run's failure list. **This was not re-measured at HEAD**, so if a reviewer wants the 167 pinned to a baseline rather than reasoned from the record, a worktree run at HEAD is the way — the four-check grep above is conclusive about *this* change either way.

## The golden

`tests/goldens/devices/PGSQL/Query.Extend.OperatorTranslation.sql`, regenerated with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` over `PGSQLDeviceTranslationGoldenTests` (43 written, 0 deleted; an update run always fails on purpose). The diff is **one file, one line**: the two `case when (char_length(...) <> 0 and position(...) ...)` expressions replaced by `right(...) = ...` and `left(...) = ...`, and nothing else. No other PostgreSQL golden mentions either operator.

## Documentation

- `docs/migration-notes/devices-and-connections/the-postgresql-device.md` — one entry, `done`. `python tools/docs-migration-notes/check_notes.py`: **332 entries on 30 pages, 0 errors**. `python tools/docs-size-check/check_size.py`: **58 files checked, 0 over the limit**. The page measured **3,382 words** afterwards (2,747 before), so **about 618 words of headroom are left** under the 4,000-word cap — less than the fix ticket's estimate of roughly 1,250, and worth knowing for whoever owes this page the next entry.
- `tools/docs-migration-notes/pages.tsv` — the entry's page assignment line, key `02b2a1304f11`.
- **One deviation from the fix ticket, deliberate.** It specified the `Look for` cell as `` `EndsWith(` `` and `` `StartsWith(` ``, with the parentheses. `tools/docs-migration-notes/README.md` says an operator's name is the term and its argument list is not — the empty parentheses belong only to an operator that takes no arguments — and every other operator term on this page is a bare name, so the cell is `` `StartsWith`, `EndsWith` ``. Worth a reviewer's glance: a grep for `EndsWith(` would in fact match more precisely, and the rule is the project's rather than mine.
- No architecture page changed: this adds no architecture text, and the supported-minimum-version fact the comment cites is already on `docs/architecture/devices/postgresql-device.md`.

## Known gaps, honestly

- **The `LastIndexOf`/`LastPos` empty-pattern hole is recorded, not fixed.** Argued above; it is the judgement call in this ticket.
- **The comment block on the two maps is twelve lines for two lines of code.** It carries five things the fix ticket asked for (why not arithmetic over a position, the one-character-longer case, why no empty-pattern guard, why no appended character unlike the SQL Server pair, and that the collation question is elsewhere). A reviewer who thinks it over-explains should cut it rather than leave it half-trimmed — the SQL Server pair carries ten lines for the same reasons, so the pair is at least symmetrical.
- **Case sensitivity is untouched and untested.** Both comparisons remain the column collation's, exactly as `position` was. `tickets/blocked/device-pushdown-comparison-and-order-semantics` owns it and names these two operators among its evidence.
- **Nil propagation is untouched.** Both maps answer D4 false where either argument is nil and the engine answers nil. `bug-a-device-boolean-map-answers-false-over-a-nil-value` in `tickets/backlog` owns it, and the new case deliberately has no nil row: it would fail for that defect rather than this one.
- **`SubString`, `Insert` and `Remove` are not in the new case**, although this device maps all three and the golden pins them. They have the position-clamping defect `bug-a-device-text-position-outside-the-value-answers-wrongly` owns. The row list and the expression list are named static members so that ticket's PostgreSQL arm can add the operators and the rows that reach them here rather than build a second case; the remarks say so.
- **No pre-existing failure surfaced**, so `tickets/.pre-existing-error.md` was not written. Everything that ran, passed.

## What a reviewer should check

- That `right(x, char_length(p)) = p` is sound where `x` is shorter than `p`: `right` clamps rather than raising, and the comparison then fails, which is the answer wanted. Row 9 and the separate `EndsWith('ab','xyz')` measurement are the two rows that reach it.
- That a `char(n)` column asked for by name with `Storage.NativeDomainName` is genuinely out of scope. The reasoning kept from the fix ticket: `char(n)` is blank-padded and `char_length` strips the padding, so a pattern that is the value plus a trailing blank compares equal there — but such a column cannot hold the trailing blank in the first place, so the engine over the *stored* value answers the same thing. This is the reason the new case has one column where the sibling has two, and it is recorded on `CharacterCountColumnName`. It was not measured against a real `char(n)` column.
- The blocked ticket's appended section, for whether it says the right thing in the right place — it is the only file this ticket touched that a human reads to make a decision.
