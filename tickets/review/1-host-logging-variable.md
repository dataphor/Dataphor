description: A Dataphor server can now be told not to write a log by setting one environment variable before it starts, so the two server programs the product ships can be run from a script, a test or a container without leaving a log or a Windows event-log source behind on the machine.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/hosts/Host/DataphorHost.cs, src/hosts/Cli/ServerCommands.cs, tests/DAE.Server.Tests/HostLoggingVariableTest.cs, docs/users-guide/dataphor-service.md, docs/users-guide/command-line-tools.md, docs/migration-notes/deployment-and-hosting.md, docs/migration-notes/command-line-tools.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
## What landed

`DATAPHOR_SERVER_LOGGING`, an environment variable taking `on` and `off`, read by the program both shipped host executables (`DAEServer.exe`, `DAEService.exe`) are a `Main` over. Unset means `on`, which is what a hosted server has always done. It is a variable and not a command-line switch for the reason the two existing variables are: that command line is 3.1's and is frozen.

**`src/hosts/Host/DataphorHost.cs`**

- `LoggingVariableName`, `LoggingOn`, `LoggingOff` — the vocabulary, now stated once for both programs.
- `LoggingEnabledFromValue(string value, out string report)` — the decision, over one value. Null, empty or whitespace, and `on` in any letter case with surrounding space: logging on, nothing reported. `off`, likewise: logging **off**, one line reported. Anything else: logging **on**, one line reported naming the value and the two accepted values. A value that is not understood deliberately does not fail the start.
- `LoggingEnabledFromEnvironment(out string report)` — the same, from this process's environment.
- `RunServer` reads it and `StartServer` applies it to `DataphorServiceHost.LoggingEnabled`, so both executables honour it.
- `BuildHost` gained a four-argument overload carrying the reported line and whether logging was left on; the two-argument overload is unchanged in behaviour and still what `HostProgramTest` and a host application call. The level is decided in one private place (`LoggingReportLevel`): a line reported *with logging still on* is the not-understood case and is a warning, a deliberate `off` is information.
- `DataphorHostedService` logs the line at that level, before it starts the server, so the decision is on the record even for a start that then fails.

**`src/hosts/Cli/ServerCommands.cs`** — its own `LoggingOn`/`LoggingOff` constants are gone, replaced by `DataphorHost`'s. `dataphor server run --logging` keeps refusing a value outside the two, and the precedence is: the switch decides where it was *given* (`parseResult.GetResult(logging) != null`), the variable where it was not. The `--help` description says so (verified by running `dataphor server run --help` from the layout).

**Where the read deliberately is not**: `DataphorServiceHost.LoggingEnabled`'s default. A non-embedded in-process alias in the Windows client and in Dataphoria hosts a server through that same property and leaves it at its default (`ServerConnection`, `src/client/DAE.Client/ServerConnection.cs:57`), so a default that read the environment would silence a user's own in-process server as a side effect of a machine setting. The comment at the constant says this.

## How to validate it

- **The decision table** — `HostLoggingVariableTest`, which is the whole specification in one case and needs no server.
- **The `dataphor` tool** — `dataphor server run --help` names the variable and says the switch wins. `dataphor server run --logging maybe` is still refused with exit code 2 (`CliServerCommandTest`).
- **By hand, and not done here** (see the gap below): from a *copy* of `artifacts/layout/<config>`, with `DATAPHOR_INSTANCE_DIRECTORY` pointed at a temporary folder, `DATAPHOR_SERVER_LOGGING=off bin/DAEServer.exe -n <throwaway>` should print the "Logging is off for this instance" line, create no `Log` folder under the instance folder, and (from an elevated session, on a machine with no `Dataphor Server` event-log source) create no source. With the variable set to `1` it should print the not-understood warning and log as usual.

## Tests

| Test | What it verifies |
|---|---|
| `tests/DAE.Server.Tests/HostLoggingVariableTest.EveryValueOfTheLoggingVariableDecidesAndReportsAsSpecified` | Every row of the mapping table over `LoggingEnabledFromValue`: 17 values (unset, empty, whitespace, `on`/`off` in three letter cases each and with surrounding space and a tab, and six values that are not understood including `1`, which is what the suite's own `DATAPHOR_TEST_LOGGING` takes) → the decision, whether a line is reported, that every reported line names the variable, and that a not-understood line also names the value and both accepted values |

Nothing else is new, and the ticket says why: `LoggingEnabledFromEnvironment`, the `BuildHost` overload and the switch's precedence are wiring over that one function, and the behaviour at the other end — that a shipped host started with the variable set to `off` really writes no log and creates no event-log source — belongs to `debt-test-shipped-host-executable`, which lands next and is this work item's characterization test. **Please do not ask for a second test for that here.**

Run (build first):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --filter "Name=HostLoggingVariableTest|Name=HostProgramTest|Name=HostCommandLineTest|Name=CliServerCommandTest"
```

11 tests, all passing, about 4 s. Build: 0 errors (203 warnings, all pre-existing). No pre-existing test failure was met.

## Gaps and judgement calls, honestly

- **Nothing here starts a shipped executable.** The end-to-end effect is unverified by test *and* unverified by hand in this ticket: running the host writes into its library directory and adds an instance to whichever list it resolves, so it wants the copied-layout dance above, and `debt-test-shipped-host-executable` (sequence 2, with `prereq: host-logging-variable`) exists to do exactly that. What *is* verified is the decision function, the build, and the tool's help.
- **The report-line level is derived, not passed.** `BuildHost` takes `(loggingReport, loggingEnabled)` and `LoggingReportLevel` turns the pair into a level, because "a line reported with logging left on" is exactly the not-understood case. That derivation is stated in a comment at the one place it happens. The alternative — a third parameter, or a value type for the decision — was weighed and rejected as more surface for one bit; say so if you disagree, it is a five-line change.
- **The two-argument `BuildHost` passes `loggingEnabled: true`** although its caller's server may well have logging off (`HostProgramTest`'s does). It is read for nothing but the level of a line that is null in that overload, and both the parameter's documentation and the overload's remarks say so.
- **A Windows service with logging off, on a machine with no `Dataphor Server` event-log source, records nowhere why its instance has no `Log` folder.** Accepted by the ticket; recorded as an accepted-tradeoff `NOTE:` where the line is logged (`DataphorHostedService.StartAsync`) with its revisit condition.
- **Tripwire parked**: a future structured-log destination (`backlog/feat-host-structured-logs`) must be gated on the same `LoggingEnabled`, or an elevated run with logging off would write to the machine again. `NOTE:` at `DataphorHost.StartServer`, where the property is applied.

## Documentation

- `docs/users-guide/command-line-tools.md` — the false sentence ("the one thing `DAEServer.exe` cannot be told") is gone, replaced by the variable and the precedence.
- `docs/users-guide/dataphor-service.md` — one paragraph at the console-run bullet: what the variable is for, its two values, that unset logs as always, that logging off means no `Log` folder and no event-log source, that child processes inherit it, and that the `--logging` switch wins. **Deviation from the ticket**: no new heading was added for it, so the cross-reference from `command-line-tools.md` points at the enclosing section (`#installing-multiple-instances`) rather than a heading of its own — the link checker validates anchors, and inventing a `###` heading for one paragraph under *Installing Multiple Instances* read worse than the imprecise link. Say if you would rather have the heading.
- `docs/migration-notes/deployment-and-hosting.md` — one entry, `Look for` `DATAPHOR_SERVER_LOGGING`, with a line in `tools/docs-migration-notes/pages.tsv`. `check_notes.py`: 323 entries, 0 errors. `check_size.py`: 0 over the limit (the page measured 3,051 words before the entry). `check_links.py`: 0 errors.
- `docs/modernization-plan.md` — one sentence under *Generic host*, in the paragraph that records `HostCommandLine` as a surface not worth widening.
- **Two corrections the ticket did not list**, both statements this change makes false, fixed in the same commit: `AGENTS.md` (the out-of-process tests paragraph said the shipped host "has no way to be told otherwise - neither a command-line switch nor an instance setting"), and the parenthetical in the existing `docs/migration-notes/command-line-tools.md` entry about `dataphor server`, which called logging "the one thing `DAEServer.exe` cannot be told". The second re-keyed that entry's `pages.tsv` line, which is the documented procedure for an edited entry.
- No architecture page was touched; the ticket says none is required for an operational knob, and `docs/architecture/hosting-protocol-discovery.md` has only ~47 words of room.
