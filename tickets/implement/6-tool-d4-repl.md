description: Add an interactive prompt to the new command-line program, so a developer can type Dataphor's query language a statement at a time and see results, with recall of what they typed earlier.
prereq: tool-cli-skeleton
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CommandLine.cs, src/hosts/Cli/ReplCommand.cs (new), src/hosts/Cli/LineReader.cs (new), tests/DAE.Server.Tests/CliReplTest.cs (new), docs/users-guide/command-line-tools.md
difficulty: easy
----
# `dataphor d4 repl` — an interactive D4 prompt

The last of WS10's five committed work items, and the smallest. Today the only way to type D4 at a server and see a result is Dataphoria, a Windows program with a docking shell and a form designer. A developer on a server with no desktop, or one who wants three lines of D4 and an answer, has nothing.

```
dataphor d4 repl [connection options]
```

The connection options are the shared set `tool-cli-skeleton` defined, so the prompt runs against a remote instance, a saved alias, or an engine inside the tool.

## What it does

Reads a D4 script from the keyboard, executes it, prints the result, repeats. Each submission goes through the same `ScriptExecutionUtility` path `d4 run` uses and prints with the same text writer, so a table looks the same at the prompt as it does from a script. The session and process are opened once for the whole prompt and reused, which is what makes a sequence of statements useful: a table created at one prompt is there at the next, and a transaction begun at one is still open.

```
dataphor (Dataphor@localhost) 1> select 1;
…
dataphor 2> create table T { I : Integer, key { I } };
dataphor 3> \q
```

The prompt carries the instance and host it is connected to, because the first mistake at a prompt like this is typing into the wrong server.

### When a submission is complete

This is the one piece of real logic in the ticket, and it must not be "the line ends with a semicolon": a semicolon inside a string constant or a block comment is not a terminator, and a developer pasting a script will hit both.

Use the engine's own **lexer** (`Alphora.Dataphor.DAE.Language.Lexer`, `src/engine/DAE/Language/Lexer.cs`) to decide. Tokenize the buffer accumulated so far:

- The lexer reaches end of input and the **last token is the symbol `;`** → the buffer is a complete script; submit it.
- The lexer reports an error whose code is `UnterminatedString` (102100) or `UnterminatedComment` (102107) → the buffer is mid-token; show the continuation prompt and read another line. Those two codes are the whole of "the text is incomplete" — `LexerException.Codes` has no others that mean it.
- The lexer reaches end of input with any other last token → incomplete; continuation prompt.
- Any other lexer error → it is a real syntax error; submit anyway and let the compiler report it with its line and position, which is a better message than anything the prompt could invent.

An empty line submits whatever is buffered as it stands, which is the escape hatch for a buffer the rule gets wrong.

### Prompt commands

Backslash commands, so they cannot collide with D4:

| Command | Meaning |
|---|---|
| `\q` | Leave. End of input (Ctrl+Z then Enter on Windows) does the same. |
| `\h` | The list of commands. |
| `\c` | Discard the buffer being built. |
| `\o text`, `\o json` | Switch the output format for the rest of the session. |

### Line editing and history

No package. A reader over `Console.ReadKey(intercept: true)` handling: printable characters, Backspace, Delete, Left, Right, Home, End, Up and Down through the history of submitted buffers, Escape to clear the line, Ctrl+C to abandon the line (not to kill the process), and Enter to return it.

History is in memory for the session only: nothing is written to disk. A prompt that saved history would be writing a file holding whatever a developer typed, which on this product includes `create user … with password …` — so this one does not, and the help text says so.

Taking a package for this was considered and rejected: this repository justifies every package it takes in `Directory.Packages.props`, and a hand-written reader of this size costs less than that justification plus a dependency. Record that choice at the site.

## Edge cases & interactions

- **Where there is no console** — output redirected, input piped, or a service session. `Console.ReadKey` throws `InvalidOperationException` when standard input is redirected. Detect `Console.IsInputRedirected` and fall back to `Console.ReadLine` with no editing and no history, which makes `echo "select 1;" | dataphor d4 repl` work. *Test*: redirected input runs a submission and exits at end of input.
- **A semicolon inside a string, and inside a block comment.** The two cases the completeness rule exists for. *Test* both, over the completeness function alone with no server: `select 'a;b';` is complete, `/* ; ` is not.
- **A buffer that is only whitespace or only a comment.** Submitting it executes nothing and must not print an error or an empty table. *Test*.
- **A statement that returns nothing, and one that returns a table with no rows.** Both print their normal `ScriptExecutionUtility` form; neither is an error. *By inspection* — covered by the `d4 run` tests of the same writer.
- **A D4 error at the prompt must not end the session.** An error prints and the prompt comes back, with the session and process still open. This is the behaviour that distinguishes a prompt from a script runner, and the one most easily got wrong by reusing `d4 run`'s error path, which exits. *Test*.
- **A statement that leaves a transaction open, and `\q` with one open.** Leaving must dispose the process and session, which rolls the transaction back. Warn on the way out that an open transaction is being rolled back, and *test* that a table created inside an uncommitted transaction is not there on a fresh connection afterwards.
- **A statement that runs for a long time, and Ctrl+C during it.** Ctrl+C at the prompt clears the line; Ctrl+C **during execution** should stop the running statement and come back to the prompt, not kill the process. The engine can stop a process — `Engine.TerminateProcessThread` is what the coverage harness settled on after `StopProcess` raced with the worker's own disposal (recorded in `test-harness-inprocess`'s completion notes). Wire the console cancel handler to that, or, if that turns out not to be reachable from the client-side session interface, print the honest message that a running statement cannot be interrupted and leave Ctrl+C killing the process — and say which was done in the handoff. *By inspection*; a test that depends on console signals is not worth building.
- **An in-process engine with a prompt open.** The engine must be stopped when the prompt ends, by any route including an unhandled exception. Same `finally` the other commands use. *By inspection*.
- **A very long line, and a line longer than the window is wide.** The reader redraws from the cursor; wrapping across console rows is where a hand-written reader usually breaks. Keep the redraw simple — rewrite from the start of the input to the end of the buffer — and accept that a line longer than the window scrolls rather than wrapping neatly. *Test* the reader over an injected key sequence (the reader's key source is a seam so this is testable with no console at all): type, move left twice, insert, delete, press Up to recall, press Enter, and assert the string returned.
- **History recall of a multi-line buffer.** Up returns the whole submitted buffer, newlines included, which cannot be edited as one console line. Return it as the buffer being built rather than as an editable line, and show it before the prompt. *By inspection*.
- **`--output json` at a prompt.** Each submission is one JSON object on its own line. That is useful for a piped session and useless to a person; `\o` is how they switch. *By inspection*.

## Tests

One fixture, `tests/DAE.Server.Tests/CliReplTest.cs`, with three groups, and the first two need neither a server nor a console:

- the completeness rule, called directly on strings — the branching logic this ticket adds;
- the line reader, over an injected sequence of key presses;
- a handful of end-to-end submissions against an in-process engine with redirected input: a statement, an error that does not end the session, and the open-transaction rollback on exit.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliRepl|FullyQualifiedName~CliD4Command"`.

## TODO

- `LineReader.cs`: the reader, its key-source seam, the redirected-input fallback, and the in-memory history; the `NOTE:` recording why no package and why no history file.
- `ReplCommand.cs`: the loop, the prompt text, the completeness rule over the lexer, the backslash commands, the one session and process for the whole prompt, and the teardown.
- Register `repl` under the `d4` group in `CommandLine.cs`.
- Write `CliReplTest`'s three groups.
- Extend `docs/users-guide/command-line-tools.md`: the prompt, the completeness rule stated plainly (a submission ends at a semicolon outside a string or comment; an empty line forces it), the backslash commands, the editing keys, that history is not saved anywhere and why, and that leaving rolls back an open transaction.
- Mark the `tool-d4-repl` row of the WS10 table in `docs/modernization-plan.md` **Done**, saying what happened with Ctrl+C during execution.
