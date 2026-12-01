description: Review the new interactive prompt in the command-line tool, where a developer types Dataphor's query language a statement at a time and sees results.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ReplCommand.cs (new), src/hosts/Cli/LineReader.cs (new), src/hosts/Cli/ScriptResultWriter.cs, src/hosts/Cli/D4Commands.cs, src/hosts/Cli/Dataphor.Cli.csproj, tests/DAE.Server.Tests/CliReplTest.cs (new), docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools/command-groups/d4-group.md (new), docs/architecture/command-line-tools/command-groups.md, docs/architecture/command-line-tools.md, docs/migration-notes.md, docs/modernization-plan.md
difficulty: easy
----
# Review: `dataphor d4 repl`

`dataphor d4 repl` is an interactive D4 prompt. It is WS10's last committed work item and the whole of it is in two new files plus one interface change.

## What was built

- **`src/hosts/Cli/ReplCommand.cs`** — the command, the loop, the prompt text, the backslash commands, the completeness rule, and one session and one process for the whole prompt. Two classes beside the command: `Repl` (the loop) and the public `D4Submission` (the completeness rule, public because it is tested directly and the repository has no `InternalsVisibleTo` convention).
- **`src/hosts/Cli/LineReader.cs`** — `ILineSource` with two implementations: `LineReader` (editing and in-memory history over an `IKeySource` seam) and `PlainLineSource` (whole lines from a `TextReader`, for a redirected standard input). `LineSource.New` picks between them on `Console.IsInputRedirected`.
- **`src/hosts/Cli/ScriptResultWriter.cs`** — `IScriptResultWriter` gained a `Write(IServerProcess, …)` overload; the session overload now starts and stops a process around it, which is what `run` and `eval` want. The JSON writer's `Read` took the process as a parameter instead of starting one, which is where most of that file's diff comes from (a dedent, no logic change).
- `repl` is registered under the `d4` group in `D4Commands.NewCommand`, and `NewOutputOption` became `internal` so the prompt takes the same `--output`.

The architecture reasoning is in the new `docs/architecture/command-line-tools/command-groups/d4-group.md` (the D4 group had no page before); the operator-facing description is a new `### dataphor d4 repl` section in the user's guide; `docs/migration-notes.md` has an entry; the plan's WS10 row is marked **Done**.

## Three of the ticket's premises were wrong, and the corrections are the thing to check hardest

1. **D4 spells a line comment `//`, not `--`.** `-- ;` is two minus symbols, so it is a submission and not a comment. Two test assertions were written on the wrong spelling and corrected.
2. **An unterminated block comment raises `UnexpectedEOF` (102106), never `UnterminatedComment` (102107).** `Tokenizer.SkipComments` calls `SkipLineComments` inside its block-comment loop, and that reads `Tokenizer.Peek`, which raises at the end of the input — so the `if (PeekEOF) throw UnterminatedComment` line beneath it cannot be reached. The ticket's "those two codes are the whole of the text is incomplete" was therefore wrong and `/* ; ` was called complete until the set was corrected to three codes. The lexer was **not** changed to reach its dead line: an error code is a compatibility surface. The measurement and the reasoning are a `NOTE:` at `D4Submission.IsComplete`.
3. **A prompt cannot leave a transaction open with `BeginTransaction();`.** The engine wraps each statement in an implicit transaction and `EndTransactionalCall` commits back down to the depth the statement started at, so a standalone `BeginTransaction()` is committed with its own statement. `SetUseImplicitTransactions(false);` is what leaves one open — it turns the flag off inside the implicit transaction that was begun for it, so that transaction is never committed — and that is what the rollback case submits, with the reasoning in a comment.

## Ctrl+C: the honest message shipped, not the interrupt

The ticket offered a choice. **A running statement cannot be interrupted**: neither `IServerProcess` nor `IServerSession` nor `IServer` carries a stop (`src/engine/DAE/CLI.cs`), so `Engine.TerminateProcessThread` is not reachable from the client side at all, and the second-process stop `library test` uses (`StopProcess(<id>)` from another process of the same session, plus a thread to run the document on) is more machinery than a prompt is worth. So:

- Ctrl+C **at the prompt** clears the line and the buffer under it. `ConsoleKeySource` sets `TreatControlCAsInput` for the one key read and puts it back, so a Ctrl+C outside a read still reaches the default handler.
- Ctrl+C **during a statement** ends the program, through the `Console.CancelKeyPress` handler `ConnectedSession` already installs for every command — which rolls back an open transaction and stops an engine started with `--in-process`.

The help text, the user's guide, the migration note and the plan row all say this plainly. If a reviewer disagrees with the call, the piece to add is named in the `NOTE:` on `ReplCommand`.

## Use cases to exercise

The prompt's behaviour, worth driving by hand at a **real console**, which the implementing agent could not (see *Known gaps*):

- `dataphor d4 repl --in-process --instance Scratch --library-directory <copy> --instance-directory <temp>` and then: `select 6 * 7;`, `create table T { I : Integer, key { I } };`, `insert row { 1 I } into T;`, `select T;` — the table created at one prompt must be there at the next.
- A submission split over several lines, with the continuation prompt under the first line, and the same thing typed with the semicolon inside a string (`select 'a;b';`) and inside a block comment (`/* ; */ select 1;`).
- A buffer the rule holds open — `select 1` with no semicolon — ended with an **empty line**.
- `select NoSuchThing;` and then another submission: the error must print and the prompt must come back with the session intact.
- Every editing key: Backspace, Delete, Left, Right, Home, End, Escape, Ctrl+C on a half-typed line, Up and Down through the history, and Up onto a submission of several lines (it is shown and loaded as the buffer, not offered as a line).
- A line longer than the console window, which is the case the drawing deliberately does not handle well.
- `\h`, `\c` with a buffer part-built, `\o json` then a submission then `\o text`, `\o nonsense` (refused on standard error), `\x` (unknown command), `\q`, and Ctrl+Z then Enter.
- `SetUseImplicitTransactions(false);` then a `create table` then `\q` — the warning, and the table gone afterwards.
- Piped: `echo select 6 * 7; | dataphor d4 repl …`, and the same with `--output json`, where standard output must carry one object per submission and nothing else.
- A remote connection (`--host`, `--instance`, `--port`), which no case here uses: every end-to-end case is in-process.

## Tests added

One fixture, `tests/DAE.Server.Tests/CliReplTest.cs`, 8 cases, about 12 s, in the ticket's three groups:

| Case | What it pins |
|---|---|
| `ASubmissionEndsAtASemicolonThatIsNotInAStringOrAComment` | The completeness rule: plain cases; a semicolon inside a string constant and inside a block comment; an unterminated string; a line comment; and an illegal character, which is called complete so that the compiler reports it |
| `AnEmptyOrCommentOnlySubmissionRunsNothing` | `HasNothingToRun` over whitespace, both comment forms and a real statement — the guard that stops a comment-only buffer printing a success line |
| `TheReaderEditsTheLineAndRecallsASubmittedOne` | The reader over an injected key sequence: type, Left twice, insert, Delete, Enter; then Up/Home/Backspace/End/Enter; then Escape clearing the line |
| `RecallOfASubmissionOfSeveralLinesComesBackAsTheBufferRatherThanALineToEdit` | Up onto a multi-line submission returns `LineKind.Recalled` without waiting for Enter, and shows the text |
| `CtrlCAbandonsTheLineAndCtrlZEndsTheInput` | The two control keys' outcomes |
| `APipedSessionRunsEachSubmissionAndEndsAtTheEndOfTheInput` | Three submissions sharing one session and one process; no prompt and no banner on a redirected input |
| `AD4ErrorDoesNotEndTheSession` | The behaviour that separates a prompt from a script runner, and exit 0 for a prompt that ended normally |
| `LeavingWithATransactionOpenRollsItBack` | The warning on the way out, and a table created in an uncommitted transaction gone on the next connection |

No test was added for registering the command, for the help text or for the backslash dispatch: the first is wiring, and the other two were run by hand against the built program.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors; the `Dataphor.Cli` project itself reports **0 warnings** (checked with `-t:Rebuild` on that project alone).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliRepl"` — 8/8.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliD4Command|FullyQualifiedName~CliCommandLine"` — 17/17 (the fixtures over the two files this change edits).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliCatalogCommand|FullyQualifiedName~CliLibraryCommand|FullyQualifiedName~CliServerCommand|FullyQualifiedName~CliOutputEncoding"` — 34/34 (the other callers of `ScriptResultWriter`).
- `python tools/docs-size-check/check_size.py` — 23 files, 0 over the cap.
- **By hand** against `artifacts/layout/debug/bin/dataphor.exe`: `d4 repl --help`, and one piped in-process session covering a statement, an expression, a table, an error, a two-line submission, a semicolon inside a string, a comment-only submission, `\o json`, `\o text`, `\h` and `\q` — exit 0, and the JSON submission one object on its own line.

No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## Known gaps — treat this as a starting point

- **Nothing that needs a real console was run.** The key-by-key editing, the history keys, the Ctrl+C paths and the wrapped-line drawing were exercised only through the `IKeySource` seam or not at all. The drawing itself (carriage return, backspace, pad spaces) has no test and was never seen on a terminal.
- **No case connects over a socket.** Every end-to-end case is `--in-process`. The prompt reaches a server through `ConnectionOptions` like every other command, so this is argued rather than measured.
- **`--output json` at a prompt is only half checked.** The piped case was run by hand; there is no automated case asserting one object per submission.
- **The prompt's exit code is 0 whatever the submissions did.** That is a deliberate choice (a prompt has no single outcome) and it is documented, but it means a piped session that fails every submission still exits 0 — worth a second opinion, because a piped session is the shape where a caller might want otherwise.
- **`\o` and the other prompt commands are recognized at the start of any line**, buffer or no buffer, so a D4 line that begins with a backslash can never be typed. D4 has no use for a leading backslash, so this is believed safe rather than proven.
- The `Repl` class carries the loop and the command dispatch together; if the review wants the dispatch split out, now is cheaper than later.

## Tripwires parked at their sites

- `ReplCommand.cs`, on `D4Submission.IsComplete`: the measured lexer codes, and that the lexer's `UnterminatedComment` throw is unreachable — kept in the set for the day it is reached, and the lexer deliberately not changed.
- `ReplCommand.cs`, on `ReplCommand`: what would have to be built to interrupt a running statement.
- `LineReader.cs`, on `LineReader`: the drawing calls nothing on `Console` so that it can be tested, and the price is the wrapped line; the named fix is `Console.SetCursorPosition` and a second seam, not a change to the drawing.
- `LineReader.cs`, on `ConsoleKeySource`: why `TreatControlCAsInput` is set per key read rather than for the whole prompt, and the window that leaves.
