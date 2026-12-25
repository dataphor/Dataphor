description: Dataphor now has a stated rule for tables kept in SQL Server or PostgreSQL - the database's own way of comparing and sorting is what an application gets. The user's guide, the test records and the comments in the code still call this an open question, so bring them into line.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md
files: docs/users-guide/dataphor-service.md, docs/reference/system-library/operators/System.CompareText.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceNilTruthMapProbe.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/StringNodes.cs, AGENTS.md
difficulty: medium
----
# Whose comparison and order a device gives: apply the ruling

*Decided, applied 2026-12-24: none of the listed options; the owner's note was "Analyze the implementation and give a reasonable judgement; do not send this back for a ruling."*

**The judgement.** A device answers a comparison, an order or a range by its database's rules. No operator map changes. An operator whose meaning does not depend on comparing two values still owes the engine's answer. The text is in [Whose answer a device gives](../../docs/architecture/devices/whose-answer-a-device-gives.md) and in the plan's WS7 section, both written by the plan stage. This ticket removes the "open question" wording everywhere else. It changes no behaviour, so it needs no migration note.

The owner's note pointed at a target application's source for what an existing application does. The file that gives its location, `tickets/.logs/target-application.txt`, did not exist when this was planned, so **no application was consulted**. The judgement rests on the code, on measurement, and on the WS3 rule that a device's long-standing answer is left alone where correcting it could change which rows an application sees.

## What planning changed from the earlier proposal

**The `Guid` order is not corrected.** The proposal was to have SQL Server order `cast(g as binary(16))`, as exact and free. It is neither. Over the corpus's four values the cast gives `68de…, 1d00…, 3816…, d5fc…` where D4 gives `1d00…, 3816…, 68de…, d5fc…`, because SQL Server stores the first three groups byte-reversed. `convert(char(36), g) collate Latin1_General_BIN2` does give D4's order, at 1,174 logical reads against 3 for the first row of a 200,000-row table keyed on the column, and the same again for each browse restart. The device adds the clustering key to the order of everything it reads, so every read of a `Guid`-keyed table would pay that.

**`IsCaseSensitive` is not a dead setting; it is not there.** The property is inside `#if USEISTRING`, which nothing defines. No opt-in is planned.

**`CompareText` stays as it is on both sides.** The engine returns the difference between the first differing characters, and a device returns -1, 0 or 1. Changing the engine would change a D4 operator, and only the sign was ever dependable. The reference page's remarks are what is wrong: it promises -1 and 1. Say instead that the result is negative, zero or positive, that a device returns -1, 0 or 1, and that a program should test the sign. The page's declaration block and its three examples are correct and must not change; `ReferenceSignatureGoldenTest` compares the declaration.

## Where the old wording is

Find the rest with `grep -rn "device-pushdown-comparison-and-order-semantics" AGENTS.md docs libraries src tests`.

- **The two live fixtures.** 10 checks on SQL Server and 24 on PostgreSQL name this ticket as their owner. They go on failing, now by decision. Give them a rule of their own beside `EngineAnswerRule` in `DeviceCoverageCorpus`, naming `docs/architecture/devices/whose-answer-a-device-gives.md`, and rewrite the counts and remarks to match. Change no pattern and no check. On PostgreSQL 388, 423 and 659 have no pattern on purpose, and the ordering pair 706 and 707 passes on some servers.
- **`dataphor-service.md`**: the paragraph beginning "Ten are genuine disagreements" for SQL Server; the "Another 22 are the open question" sentence, the *Case-insensitive comparison* bullet and the paragraph on sorting for PostgreSQL. Say plainly what an application gets and what to do about it. That page is installed, so it may not link to `docs/architecture/`; name the document in a code span.
- **`operators-pushed-into-a-device.md`**: its introduction says a device "is not entitled to its own answer for an operator D4 defines". That is now true of everything except comparison, order and range.
- **Comments** in both `SystemCatalog.d4` files, `MSSQLTypes.cs`, `AggregateNodes.cs` and `DeviceNilTruthMapProbe.cs`: point at the architecture page instead of the ticket.
- **`AGENTS.md`**: the `LiveDeviceTest` and `LivePGSQLDeviceTest` bullets.

## `UserID` is not case-insensitive in D4

Found by `engine-algorithms-assume-a-devices-order-is-their-own`, 2026-12-25. The user's guide says D4's `UserID` ignores case, and so did the architecture page until that ticket corrected it. It does not: `iEqual(UserID, UserID)` is `System.StringEqualNode`, `UserID('bob') = UserID('BOB')` is `false` in the engine, and an in-memory table keyed on a `UserID` holds both. So PostgreSQL **agrees** with the engine on cases 1017 and 1018, and it is the corpus's expectation that differs. They belong with the settled checks under `EngineAnswerRule`, not with the new rule this ticket adds, which leaves 22 on PostgreSQL for that one. The *Case-insensitive comparison* bullet of `dataphor-service.md` should say so.

## Accepted-tradeoff notes to add

One `NOTE:` line each, saying what was declined, why, and when to revisit:

- at `MSSQLGuid`: D4's `Guid` order, for the cost above; revisit if a deployment needs the two orders to match;
- at the text comparison maps in each `SystemCatalog.d4`: leaving the comparison to the engine, folding, and naming a collation;
- at PostgreSQL's `Byte` type map: enforcing D4's range at the server;
- at `StringCompareTextNode`: narrowing the result to a sign.

## Edge cases & interactions

- **`SystemCatalog.d4` is a format string.** A brace in a comment there must be doubled, or the device does not register. The translation goldens of both devices show it, and must not change.
- **Quoted counts go stale.** Take the corpus figures from a run, not from this ticket: the prerequisite adds cases to both live fixtures.
- **`feat-let-a-sql-device-key-a-binary-column` keeps its three checks.** They are about a missing capability and not about this rule.
- **Line endings, tabs and byte-order marks** differ between these files. Preserve each.

## Verification

No new test: nothing changes behaviour, and the fixtures already hold every check named here. Run `LiveDeviceTest` and `LivePGSQLDeviceTest` with a server each, both devices' translation goldens, `ReferenceSignatureGoldenTest`, and the documentation checks: `check_links.py` with the options in `.github/workflows/docs.yml`, `check_size.py`, `check_notes.py` and `check_d4.py`.

## TODO

- Add the rule to `DeviceCoverageCorpus`, move both fixtures' entries to it and rewrite their remarks
- Correct the user's guide, the `CompareText` page and the migration-notes introduction
- Repoint the comments and add the four `NOTE:` lines
- Update `AGENTS.md` from a fresh run
- Finish with the grep above: no hit outside `tickets/` may call this open or blocked
