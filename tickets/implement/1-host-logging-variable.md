description: A Dataphor server writes a log unless the program hosting it says otherwise, and the two shipped server programs have no way to be told that — so a server started from a script or a test cannot be kept from writing to the machine's Windows event log. Give them one.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/hosts/Host/DataphorHost.cs, src/hosts/Cli/ServerCommands.cs, tests/DAE.Server.Tests/HostLoggingVariableTest.cs, docs/users-guide/dataphor-service.md, docs/users-guide/command-line-tools.md, docs/migration-notes/deployment-and-hosting.md
difficulty: medium
----
## What is missing, and why it matters

A hosted Dataphor server logs. It writes a rolling text file in the instance's own folder, and when the process is elevated it also **creates the Windows event-log source `Dataphor Server` and writes entries to the Windows event log** (`src/engine/Server/Server/Server.cs`, in `StartLog` and `LogMessage`, both gated on an administrator check).

Whether it logs is a property of the host object, `DataphorServiceHost.LoggingEnabled`, set by whatever code builds the host. That is fine for a host application that writes its own start-up code. It leaves the two programs the product ships for hosting a server — `DAEServer.exe` and `DAEService.exe`, which are one program (`DataphorHost`) under two names — with no way at all to be told to run without logging:

- not a command-line switch: the command line those two take is the one release 3.1 took, and existing scripts, shortcuts and service registrations depend on it, so it is deliberately frozen (recorded under *Generic host* in [the plan](../../docs/modernization-plan.md#generic-host), and the user's guide promises it twice over — see *What the documentation currently says* below);
- not an instance setting: `ServerConfiguration` is the shape of an entry in the machine's instance list, a file operators edit and three other programs read and write, and logging is a per-start decision rather than something an instance carries. The accepted-tradeoff note on `DataphorHost.BuildHost` records that;
- not an environment variable: there is none for this today.

The consequence that prompted this work item: nothing can start the shipped server program without risking machine state. An elevated session — which is what a continuous-integration runner is — gets a new event-log source on the machine the first time such a server starts. That is why the test suite starts a server program of its own rather than the one the product ships, and why `debt-test-shipped-host-executable` cannot proceed until this lands. It is not only a test's problem: a deployment that runs a server in a container, or an operator trying a configuration out on a machine they do not want to leave marked, has the same need and the same absence.

## What to add

**One environment variable, `DATAPHOR_SERVER_LOGGING`, with the values `on` and `off`.** Unset means `on`, which is what a hosted server has always done.

An environment variable rather than a switch, for the reason this repository has already chosen one twice. `DATAPHOR_INSTANCE_DIRECTORY` (added by `host-instance-directory`) and `DATAPHOR_ALIAS_DIRECTORY` (added by `test-ui-smoke`) exist because a process started from outside needs to be told something its command line cannot carry, and in both cases the recorded reason was that the command line is a compatibility surface not worth widening. This is the third instance of the same shape. A switch was weighed and rejected: it would be purely additive and so would break no existing caller, but it would make two statements in the shipped user's guide false (below), it would have to be spelled in the syntax message, and a service registration could then carry it — three new surfaces where an environment variable adds none.

**Where it is read.** In `DataphorHost`, the program the two executables are a `Main` over — so the variable reaches exactly those two programs and nothing else. Deliberately **not** in `DataphorServiceHost.LoggingEnabled`'s default: that property is also what an in-process alias inside the Windows client and the IDE uses, and nobody asked for an ambient setting to reach those. State that choice in the comment at the site.

**The shape to add**, so that both the host program and the `dataphor` tool read one implementation of it:

```csharp
public static class DataphorHost
{
    /// <summary>The environment variable that turns a hosted server's logging off; the remarks say what it does not reach.</summary>
    public const string LoggingVariableName = "DATAPHOR_SERVER_LOGGING";

    /// <summary>The two values that variable and the dataphor tool's --logging switch take.</summary>
    public const string LoggingOn = "on";
    public const string LoggingOff = "off";

    /// <summary>Whether a server should log, given one value of that variable; <paramref name="report"/> is the one line to log about the decision, or null where there is nothing to say.</summary>
    public static bool LoggingEnabledFromValue(string value, out string report);

    /// <summary>The same, read from this process's environment.</summary>
    public static bool LoggingEnabledFromEnvironment(out string report);
}
```

`LoggingEnabledFromValue` takes the value rather than reading the variable itself so that the cases below need no environment of their own. `ServerCommands` in `src/hosts/Cli` already declares its own `LoggingOn` and `LoggingOff` constants for the `--logging` switch: point it at these and delete its copies, so the vocabulary is stated once.

**How the value maps.**

| Value | Logging | What is reported |
|----|----|----|
| unset, or empty | on | nothing |
| `on`, any letter case, surrounding space ignored | on | nothing |
| `off`, any letter case, surrounding space ignored | **off** | one line: logging is off for this instance because the variable says so |
| anything else | on | one line: the value was not understood, naming the value and the two values accepted |

A value that is not understood leaves logging **on** rather than failing the start. A server that loses its log because of a typo in a machine's environment is worse than one that keeps it, and the strict answer already exists where strictness belongs: the `dataphor server run --logging` switch refuses a value outside its two with `AcceptOnlyFromAmong`. The reported line is what keeps the mistake from being silent.

**Where the report line goes.** Through the host's own logger, so it reaches a console session's standard output and, for a Windows service, the event-log provider the host already installs. The logger lives in `DataphorHostedService`, so the line has to reach it: add a `BuildHost` overload carrying it and keep the existing two-argument `BuildHost` working unchanged — `HostProgramTest` and `ServerCommands.Run` both call it. An unrecognized value is a warning; a deliberate `off` is information.

**Precedence in the `dataphor` tool.** `dataphor server run` keeps its `--logging on|off` switch, and the switch wins: where the switch was given (`parseResult.GetResult(logging) != null`) its value decides, and otherwise the variable does. Say so in the switch's `--help` description. Without this the two programs built over the same `DataphorHost` would disagree about the same environment, which is the kind of inconsistency that returns later as a bug ticket.

## What the documentation currently says, and must stop saying

Two statements in the shipped user's guide become false and must be corrected in the same commit:

- `docs/users-guide/command-line-tools.md`, in the `dataphor server run` section: "`--logging off` runs the instance without writing its log; the default is `on`. **This is the one thing `DAEServer.exe` cannot be told.**" The last sentence goes, replaced by a pointer to the variable.
- `docs/users-guide/dataphor-service.md`, at the console-run bullet under *Manual Installation*, is where `DAEServer.exe` and its switches are described for an operator. The variable belongs there: one short paragraph saying what it is for, its two values, that unset means a server logs as it always has, and that with logging off the instance writes no `Log` folder and an elevated session creates no event-log source.

The sentence at the top of `docs/users-guide/command-line-tools.md` — "The older programs are unchanged. `D4Runner.exe`, `DAEServer.exe`, `DAEService.exe` and `DAEConfigUtil.exe` keep their names, their switches and their behaviour" — stays true, which is one of the reasons for choosing a variable.

Keep `DATAPHOR_SERVER_LOGGING` and `DATAPHOR_TEST_LOGGING` clearly apart wherever both could be read together: the second is the test suite's own diagnosis switch, is not a product surface, and has the opposite sense (it turns logging **on** for a test run). `AGENTS.md` documents that one; the user's guide must not mention it.

**Migration note.** `docs/migration-notes/deployment-and-hosting.md` is the page for a change a deployment could notice, and it already carries the `DATAPHOR_INSTANCE_DIRECTORY` entry to follow. One entry, with `Look for` naming the literal `DATAPHOR_SERVER_LOGGING` (a deployment affected by it is one that happens to have the name set), and a remediation saying that nothing needs doing unless that name is already in use for something else. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

**Architecture pages.** No edit is required: this is an operational knob, not a change to how the pieces fit. If one is written anyway it belongs in `docs/architecture/hosting-protocol-discovery.md`, which already names `DATAPHOR_INSTANCE_DIRECTORY` — but that page measured **1453 words of its 1500-word cap** (2026-12-12), so there is room for one short clause and no more, and the cap is not to be raised. Run `python tools/docs-size-check/check_size.py` if the page is touched.

**The plan.** Under *Generic host* in `docs/modernization-plan.md`, the paragraph that records `HostCommandLine` as a surface not worth widening is where this decision belongs: one sentence saying the variable landed, with the reason it is a variable rather than a switch.

## Edge cases & interactions

| Case | How it is covered |
|----|----|
| Unset, empty, `on`, `off`, mixed letter case, surrounding space, and a value that is not understood | The cases below, over `LoggingEnabledFromValue` — four-way branching, which is why this one gets a test |
| `dataphor server run --logging on` with the variable set to `off`, and the reverse | By inspection of three lines of precedence; a test here would be testing glue |
| A Windows service with logging off whose event-log source does not exist | Nothing records *why* the instance has no `Log` folder: the host's only destinations are a console it does not have and an event-log provider it does not install. Accepted; say so where the report line is logged |
| A machine with the variable set for an unrelated reason | Every Dataphor server started on it runs without a log. This is the cost of an ambient switch, and the report line is the whole mitigation: a console session and a service with an event-log source both say which decision was taken and why |
| The variable is inherited by child processes | Intended — that is how a test and a container deployment use it — and the reason the name is distinctive |
| An in-process alias in the Windows client or the IDE | Unaffected, because the read is in `DataphorHost` and not in the host object's property. Assert nothing; the absence of a read in the hosting assembly is the whole of it |
| `ServerConfiguration`, the instance list and `dataphor server list` | Unchanged. No setting is added, so the file's shape, the listing's fields and its JSON are untouched |
| That the server creates the event-log source at all | Out of scope here, and parked as `debt-server-creates-an-event-log-source` in `backlog/`: the host program's own logger already refuses to create a source it does not find, and the engine inside it still does. This work item turns the whole log off rather than changing that rule |
| `feat-host-structured-logs`, if it ever lands | A second, structured log destination must be gated by the same `LoggingEnabled`, or an elevated run with logging off would start writing to the machine again. Leave a `NOTE:` at the site saying so |

## Tests

One new fixture, `tests/DAE.Server.Tests/HostLoggingVariableTest.cs`: one case over `LoggingEnabledFromValue`, covering every row of the mapping table above — the value, the resulting decision, and whether a line is reported. It needs no server, no environment of its own and no elevation. This is what the project's testing rule asks for: the specification of a new behaviour pinned on logic with real branching.

Nothing else is new. `LoggingEnabledFromEnvironment`, the `BuildHost` overload and the `dataphor server run` precedence are wiring over it. The behaviour at the other end — that a shipped host started with the variable set to `off` really writes no log and creates no event-log source — is covered by `debt-test-shipped-host-executable`, which lands next and is this work item's characterization test; say so in the handoff so review does not ask for a second one.

## TODO

- Add `LoggingVariableName`, `LoggingOn`, `LoggingOff`, `LoggingEnabledFromValue` and `LoggingEnabledFromEnvironment` to `DataphorHost`, with the mapping table's behaviour and a comment at the site saying why the read is here rather than in `DataphorServiceHost.LoggingEnabled`'s default.
- Add the `BuildHost` overload that carries the report line to `DataphorHostedService`, keeping the existing two-argument overload exactly as it is; log the line at start, as a warning for a value that was not understood and as information for a deliberate `off`.
- Apply the decision in `DataphorHost`'s own `StartServer`, so `DAEServer.exe` and `DAEService.exe` honour the variable.
- Point `src/hosts/Cli/ServerCommands.cs` at `DataphorHost`'s two value constants, delete its own copies, and make the `--logging` switch override the variable when it is given; extend the switch's `--help` description to say so.
- Add the `NOTE:` tripwire for a future structured-log destination at the site that applies `LoggingEnabled`.
- Write `tests/DAE.Server.Tests/HostLoggingVariableTest.cs`.
- Correct the two user's-guide statements and document the variable at the console-run bullet in `docs/users-guide/dataphor-service.md`.
- Add the migration-notes entry to `docs/migration-notes/deployment-and-hosting.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Record the decision in one sentence under *Generic host* in `docs/modernization-plan.md`.
- `dotnet build Dataphor.slnx`, then run the targeted tests only: the new fixture, plus `HostProgramTest`, `HostCommandLineTest` and `CliServerCommandTest`, which cover the files changed. Name the filter used in the handoff.
