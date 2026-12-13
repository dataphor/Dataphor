description: Error messages from the database connection layer used to come out with a raw placeholder where the detail belonged, and always claimed a SQL command was running; both are fixed, by removing the seven constructors of a public class that made the mistake possible.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Connection/ConnectionException.cs, tests/DAE.Server.Tests/ConnectionExceptionMessageTest.cs, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv
----
## What landed

Both defects were in `src/engine/DAE/Connection/ConnectionException.cs`, a few lines apart, and both were about the SQL statement a connection error optionally carries.

**Seven statement-taking constructors deleted.** The class had eight constructors keyed on its `Codes` enumeration that took the failed statement as a bare `string`, each ambiguous with the message-parameter (`params object[]`) constructor beside it. A caller passing one string therefore bound the *statement* overload: no message parameter was supplied, so the message rendered with its `{0}` still in it, and the detail text reported that parameter as the SQL command that had been executing. Seven call sites in six files did exactly that, and deleting the seven repairs all seven without touching one - which is why no call site was changed. A third shape of the trap threw instead of misreporting: a string plus further message parameters raised `FormatException` from inside the constructor, so raising the intended error would have raised a different one.

The one kept is `(Codes errorCode, ErrorSeverity severity, Exception innerException, string statement)`, called by `SQLConnection.InternalWrapException` and by `SQLStoreConnection`. Deleting it would not fail to compile at a third-party caller; it would silently re-bind to the `params` overload and, error 127105's text having no placeholder, drop the statement with no diagnostic. A `NOTE:` at it says so, and records the narrower ambiguity that survives.

**The detail guard.** `GetDetails()` asked `_statement != String.Empty`, and an exception built without a statement has a *null* one, so every statement-less connection error (`ConnectionBusy`, `ConnectionClosed`, `NoTransactionInProgress`) ended with an empty SQL-command line. It is now `!String.IsNullOrEmpty(_statement)`.

No error code and no message text changed. What changed is which arguments reach `String.Format` and when the detail line is produced.

Entries landed on `docs/migration-notes/extensions-engine.md` (with its `tools/docs-migration-notes/pages.tsv` line) and, in review, on `docs/modernization-plan/known-defects.md` as **K56**.

## Review findings

**Read first, then the handoff.** The diff of `ticket(implement): bug-connection-errors-misreport-what-failed` was read against the whole file, every `new ConnectionException(` call site in `src/`, `libraries/`, `tests/`, `samples/` and `external/`, and the fault path (`DataphorFaultUtility.ExceptionToFault`/`FaultToException`) before the handoff summary.

**Correctness - nothing found.** Confirmed sound rather than assumed:

- Overload resolution was re-derived for each of the 27 `new ConnectionException(` sites. Every one that passes a bare string now binds the message-parameter constructor; the two that pass a statement (`SQLConnection.cs:223`, `SQLStoreConnection.cs:501`) bind the kept four-argument form, because a non-`params` applicable candidate beats an expanded `params` one; `MSSQLServerCursor.cs:110` passes an `int` and bound correctly before and after. No site bound a deleted constructor *intentionally*, so nothing lost a statement it used to carry.
- The guard change cannot subtract a detail line anyone had: an empty-string statement produced none before and produces none now, and the only paths that set a non-null statement are the two above and the fault constructor.
- The NOTE at `GetObjectData` claims the statement's live path is `DataphorFaultUtility` through "the seven-argument constructor below"; that constructor does sit below it and is the one `FaultToException` calls. Accurate.

**One effect of the guard fix the handoff does not name, and it is a second repair rather than a risk.** `fault.Details` carries the exception's raw `Details` field, not `GetDetails()`, and a client rebuilds the exception and recomputes `GetDetails()` itself. So for a statement-less connection error raised on a remote server, the bogus empty SQL-command line was *displacing* the real detail text that had crossed the wire, on the client as well as on the server's own report. After the fix the client falls through to the details it was sent. Nothing regresses; the migration note's generic wording about the detail text already covers it.

**The class-level question was climbed before deciding anything needed filing, and the class is closed.** The invariant worth having is "no exception class offers a non-`params` `string` overload beside a `params object[]` one", since `string` is the commonest message-parameter type and the two are always ambiguous. Grepped every exception class in `src/` and `libraries/`: `ConnectionException` was the only one, and after this change its single remaining such overload is the deliberate, documented one. `RuntimeException` has the identical constructor *shape* in triplicate, but its extra parameters are `PlanNode` and `DebugLocator`, which are never a message parameter, so no call can mis-bind there. No `debt-` ticket: there is no class of instances left to retire.

**Minor, fixed in this pass.**

- **The defect register had no row.** Every connection-layer bug has one (K47, K51, K53, K54, K55), and the two before this added theirs in the implement or review commit. Added **K56**, in the same shape down to the "present in the 3.x source; not a port consequence" closer.
- **The migration note's `Change` cell undercounted the constructors.** It said "the eight constructors of `ConnectionException` that took the failed SQL statement as a `string`"; nine did - the eight keyed on `Codes` plus the fault constructor, which is still there. A reader counting what remains would have found the claim off by one. Now "the eight constructors ... keyed on its `Codes` enumeration", and the `pages.tsv` key re-keyed to `5fe9df92160f` for the reworded cell.
- **The same entry's `What to do` cell over-reassured one caller.** It said a class carrying its statement by overriding `InternalWrapException` "already calls that form and needs no change" - true of an override that delegates to `base.InternalWrapException` (both in-tree overrides do), false of one that builds the exception itself inside the override, which is precisely the extension that may have used a removed overload. The cell now distinguishes the two.

**Tests - one added, none cut.** Each of the implement stage's four cases was weighed against the bar and kept: three are the reproductions of the three observed shapes of the defect, and the fourth guards the kept overload against a silent re-removal that would not fail to compile. None restates the implementation or verifies a mock, and the fixture's insistence on bare, uncast string arguments is the test, not a tidiness lapse.

One was added, `AStatementSurvivesTheCrossingToAClient`, for the one contract left unverified - and it is the contract the central design decision rests on. Keeping the four-argument constructor is justified by the statement's journey across the client protocol, and nothing anywhere held that journey: `DataphorFaultChainTest` drives the same utility over the *levels of a chain* and never over a `ConnectionException`, so the handoff's description of it as "the other test over this exception's protocol surface" was an overstatement. The new case round-trips a statement-carrying error through `DataphorFaultUtility` and asserts it comes back a `ConnectionException` whose `Statement` and detail line still name the statement. It passed, so it documents rather than repairs.

**Major - none, and no ticket filed.** Nothing was found that needed one. The three gaps the handoff flagged were each weighed and none is a defect:

- *The public-surface claim was not probed against a real third-party assembly.* It does not need to be: that a call to a deleted constructor re-binds rather than failing to compile is the applicable-candidate rule of C# overload resolution, and the surviving `params` constructor is applicable to every argument list the deleted seven accepted. What the claim is *for* is the migration note's advice, and the one place that advice was loose about a caller shape is now fixed above.
- *The `[Obsolete(error: true)]` alternative.* Agreed with as filed: it would force the seven in-tree sites to box their argument, which leaves the next person writing such a call in the same trap. Deleting is what makes the mis-binding unrepresentable. A design call, and the right one.
- *Only `ConnectionBusy` is asserted for the no-statement detail line.* The three statement-less codes reach one `if` in one method, with nothing per-code between them. Two more assertions would pin the same line of code three times; not added.

**Tripwires - none new.** The two the implement stage parked are correctly placed and genuinely conditional: the surviving ambiguity of the kept constructor needs a severity, an inner exception and a one-parameter message together, which nothing in the class's code list is raised with, and the unread `Statement` in `GetObjectData` is unreachable rather than wrong while .NET has no `BinaryFormatter`. Both sit at their exact sites, tagged `NOTE:`.

**Accepted tradeoffs - none at these sites.** `ConnectionException.cs` carries no `NOTE: accepted tradeoff`, so no earlier decision was re-opened.

**Docs read, not assumed.** Every file the change touches was read, and the ones it should have touched: `docs/reference/error-codes.md` maps the 127 code range to this class and nothing in it changed; `AGENTS.md` needs nothing, because its fixture list is the set gated on `DATAPHOR_TEST_MSSQL` and this fixture needs no database (`DataphorFaultChainTest` is not listed either); `docs/migrating-to-4.0.md` was correctly left alone, since its *What will have changed under you* chapter tracks `nothing literal` entries and this entry names literal strings; no page under `docs/architecture/` describes how a connection error is constructed.

**Source hygiene.** The file is 130 lines. Its member order is odd - the `_statement` field and `Statement` property sit between `GetObjectData` and `GetDetails`, and the fault constructor sits below both - but that predates this change, the one NOTE that depends on it is accurate, and reordering public members of a public class buys a reader nothing against the diff noise. Left alone deliberately. The two new NOTEs say what the code cannot: why an overload that looks redundant cannot be removed, and why a write that looks live is unreachable.

## What was run

`dotnet build Dataphor.slnx` - **0 errors**, 203 warnings, unchanged from the implement stage. This is also the check that nothing in the tree depended on the seven deleted constructors.

One test ring, run once after the edits: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ConnectionExceptionMessageTest|FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~EngineResourceTest|FullyQualifiedName~SQLiteStoreContractTests"` - **51 passed, 0 failed, 0 skipped, 38 s.** That is the implement stage's set (the new fixture and the fault chain) one ring wider: the WCF protocol pass and the client error-value pass, which are where a regression in how an error crosses to a client would surface; the engine resource pass, which reads this class's own `.resx` among the rest; and the SQLite store contract, which drives `SQLStoreConnection`'s statement-carrying raise and `SQLConnection`'s statement-less guards (`ConnectionBusy`, `ConnectionClosed`) through a real store. No part commands: the change is one file in the connection layer, not infrastructure and not the lexer, parser or compiler.

`python tools/docs-migration-notes/check_notes.py` - 329 entries on 30 pages, **0 errors**, after re-keying. `python tools/docs-size-check/check_size.py` - 58 files checked, **0 over the limit**.

No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.
