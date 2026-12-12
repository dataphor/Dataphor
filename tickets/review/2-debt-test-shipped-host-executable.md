description: The automated tests now start the server program the product actually ships, connect to it over the network and stop it, so a build whose server executable would not launch can no longer look green.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/ShippedHostExecutableTest.cs, tests/TestFixtures/ShippedHostInstance.cs, tests/TestFixtures/ChildOutput.cs, tests/TestFixtures/OutOfProcessInstance.cs, tests/TestFixtures/TestInstanceLayout.cs, tests/TestHarness/Program.cs, tests/TestHarness/DAE.Test.Harness.csproj, tests/TestFixtures/Dataphor.TestFixtures.csproj, tests/DAE.Server.Tests/HostLoggingVariableTest.cs, tests/DAE.Server.Tests/LibraryUpgradeRestartTest.cs, AGENTS.md, docs/modernization-plan.md
difficulty: hard
----
## What landed

Everything the implement ticket asked for. Build clean (`dotnet build Dataphor.slnx`, 0 errors, no new warning), and the two new cases plus their neighbours pass.

**`tests/DAE.Server.Tests/ShippedHostExecutableTest.cs`** — two cases, as specified.

- `EveryShippedHostExecutableLaunchesAndRejectsAnArgumentItDoesNotKnow` starts `DAEServer.exe` and `DAEService.exe` **in place** out of `TestEnvironment.BinDirectory` with `-nosuchswitch`, and holds each to the host assembly's own `InvalidCommandLine` string on standard error and exit code 1. 0.3–0.7 s for both. The string is read through the alias `HostStrings = Alphora.Dataphor.DAE.Service.Strings`, not the unqualified name: `Alphora.Dataphor.DAE.Strings` is nearer the fixture's namespace and would have won it and returned null. The case asserts the resource is non-empty first, so a renamed resource fails loudly rather than making the comparison vacuous.
- `TheShippedHostServesTheShippedClientAndStopsOnAConsoleBreak` starts `DAEServer.exe` through the new helper, evaluates `1 + 1` over the wire with `ProtocolClient` on the loopback literal, stops it with the console break, and asserts exit code 0, no `Log` folder under the instance directory, and a catalog folder holding the store file alone. About 6–7 s.

**`tests/TestFixtures/ShippedHostInstance.cs`** — the third of the family beside `HostedInstance` and `OutOfProcessInstance`, shaped like the latter: temporary root from `TestFixtureEnvironment.NewDirectory`, a copy of the layout's `bin`, a `Libraries` copy with no library named, one reserved loopback port, a private one-instance list written with `InstanceConfiguration.Save` (never `InstanceManager.Save`), the child started with `CreateNoWindow` and both `DATAPHOR_INSTANCE_DIRECTORY` and `DATAPHOR_SERVER_LOGGING=off` in its own environment, both output streams drained asynchronously from the start, bounded readiness that ends on the child's exit as well as on the port appearing, a console-break stop with a bounded `Kill(entireProcessTree: true)` behind it, and a diagnostic carrying the problem, what became of the child and everything it printed.

**`tests/TestHarness/Program.cs`** — a third mode, `break <pid>`: capture the standard-error writer, `FreeConsole`, `AttachConsole(pid)`, install a control handler that returns true, `GenerateConsoleCtrlEvent(CTRL_BREAK_EVENT, 0)`, exit 0; any failed call is reported on standard error with the Win32 message and exits 1. Usage line in the shape of the other two.

**`ChildOutput`** moved out of `OutOfProcessInstance` into `tests/TestFixtures/ChildOutput.cs` as a top-level `internal` class.

## Three deviations from the implement ticket, each deliberate

**`ChildOutput.Diagnostic` gained a parameter, so this is not a pure move.** The ticket said to move the body unedited. The body baked `TestFixtureEnvironment.TestHarnessPath` into the message it formats, so a shipped-host child's diagnostic would have read "The shipped host process (…\DAE.Test.Harness.exe) exited with code 0" — naming a program that had nothing to do with the failure. The signature is now `Diagnostic(problem, what, path, state)` and the two existing call sites pass `TestFixtureEnvironment.TestHarnessPath`. Nothing else in the body changed. **Reviewer: this is the one place to second-guess me** — the alternative was to keep the body and fold the path into `what`, which produces the same wrong text.

**The catalog store file is `DAECatalog`, not `DAECatalog.sqlite`.** The ticket's measurement was taken against an instance with no `catalogstoreconnectionstring`, which gets `Server.GetCatalogStoreDatabaseFileName()` and its `.sqlite`. Every instance of this suite is configured with `TestInstanceLayout.CatalogStoreConnectionString`, which names `%CatalogPath%\DAECatalog` with no extension — so the first run of the case failed on the expected value, not on the behaviour. Fixed by naming the file once: `TestInstanceLayout.CatalogStoreFileName`, with the connection string composed from it so the two cannot drift, and the case asserting against that constant. The folder did hold exactly one file, which is what the measurement was really about.

**The `bin` copy is 269 files and 68.5 MB in Debug, not 138 files and 81 MB.** Re-measured 2026-12-12 (`os.walk` over `artifacts/layout/debug/bin`); 81 MB is the whole layout including `Libraries`. The `NOTE:` at the site carries the measured figures.

## Verified by hand, once, as the ticket asked

From a **non-elevated** session, Debug layout, 2026-12-12:

- `artifacts/layout/debug` is **byte-for-byte unchanged** after two runs of the fixture: `diff -rq` against a full copy taken beforehand reported no difference at all.
- `%ProgramData%\Alphora` is **unchanged**: 104 files, same names and same MD5 sums before and after.

The snapshot used for both was written under `%TEMP%` and deleted; nothing was left in the tree.

## Tests, and what each verifies

| Test | What it pins |
|----|----|
| `ShippedHostExecutableTest.EveryShippedHostExecutableLaunchesAndRejectsAnArgumentItDoesNotKnow` | That each of the two published host files launches at all — its native host, its `.runtimeconfig.json`, the dependency closure needed to reach `Main`, and that its string resources load — and that it rejects an argument it does not know with the syntax message and exit code 1, which is what an operator's script reads. No server, no port, no instance list, nothing written. |
| `ShippedHostExecutableTest.TheShippedHostServesTheShippedClientAndStopsOnAConsoleBreak` | That a server started as the shipped program, from the machine's instance list as any program outside the test process reads it, serves the shipped client over a socket; that a console break stops it by itself with exit code 0; that `DATAPHOR_SERVER_LOGGING=off` really reaches the shipped host (no `Log` folder written — this is `host-logging-variable`'s characterization arm, and the only thing that distinguishes the variable working from the member that reads it working); and that the catalog store was closed rather than abandoned (no `-wal`, no `-shm`). |

No other test was added. The `ChildOutput` move, the harness mode and the two helper classes are reached by these two cases and need no cases of their own.

## Tripwires parked, not filed

- **`ShippedHostInstance.WaitForThePortOrExit`** — `NOTE:` at the site: each poll enumerates every listening TCP socket on the machine, which a five-second start does about a hundred times. Unmeasurable beside the start; if several fixtures ever wait this way at once, or a start gets much longer, poll with a connect attempt instead of reading the machine's table.
- **The `bin` copy** — `NOTE:` at the site: a second fixture wanting a copy of `bin` should share this one rather than take another, with the measured size beside it. (`WindowsClientProcess` in `tests/UI.Tests` already takes one of its own; the two never run in the same fixture.)

## What to look at in review

- **The `ChildOutput` signature change**, above. It is the one edit the ticket told me not to make.
- **`CreateNoWindow` is load-bearing.** It is what gives the child a console of its own, which is what the stop attaches to. There is no assertion that protects it: a future edit that drops it would leave the child sharing the test runner's console where there is one, and the break would then reach the runner too. The comment at the site says so; whether that is enough is a judgment call.
- **The stopper reports only through its exit code and standard error, and `Stop()` does not fail on it** — a break that was not delivered leaves the child running, the kill behind the bounded wait takes it, and the exit-code assertion then fails with the stopper's message in the diagnostic. That chain is by design and is the thing most likely to be mis-read as a swallowed error.
- **`TextWriter report = Console.Error` is taken before `FreeConsole`** in the harness, because attaching to another console can reset the process's standard handles. Not independently measured — reasoned from the Windows console API and kept as the cautious order. A reviewer who wants it measured would have to make the stopper fail on purpose and check the message still reaches the pipe.

## Known gaps, honestly

- **The service path is not covered and was not in scope.** `DAEService.exe` is only ever launched here with a bad argument; nothing starts it under the service control manager, and `-i`/`-u` still need an elevated session and change machine state. `HostProgramTest` and `ServiceUtilityTest` are where that line is drawn.
- **Only Ctrl+Break is sent.** .NET maps `CTRL_BREAK_EVENT` to `SIGQUIT` and `CTRL_C_EVENT` to `SIGINT`, and the Generic Host's console lifetime takes both, so the Ctrl+C path is reasoned to be the same and is not exercised. A break is what can be delivered to a child without a console of the sender's own getting in the way.
- **Never run elevated.** The no-`Log`-folder assertion is exactly the arm that matters on an elevated continuous-integration runner (that is where a logging server creates the Windows event-log source), and this machine's runs were all non-elevated. CI is where that gets its first elevated exercise.
- **The launch case runs the published executables in place.** That they write nothing is a by-hand verification, not an assertion; if a future change made a rejected command line touch disk, this case would not notice and `tools/layout/Layout.csproj`'s mirroring would be what complains.
- **Timing was not measured repeatedly.** 6–7 s for the serving case and 0.3–0.7 s for the launch case over five runs on this machine, which is in line with the ticket's estimate of about five seconds; AGENTS.md's own caution about single measurements applies.

## Documentation corrected

- **`AGENTS.md`**, *Out-of-process client/server tests*: the "deliberately not the shipped `DAEServer.exe`" passage now gives the four reasons the harness child is still the right child for those cases (the `READY` line, the stop on end of standard input, the listen address on its command line, `--idle-seconds`) instead of the logging reason that `host-logging-variable` removed, and describes the new fixture, the helper, the break mode and the port exposure. Two smaller corrections in the same paragraph: the harness has three modes, not "a mode for each side", and the listening child is now the **first** of two exceptions to "no port another machine can reach".
- **`docs/modernization-plan.md`**: the `test-client-server` hand-on under *Generic host* (WS5) is settled, with the break mechanism, the exit code and why the sender needs a handler of its own; *Client/server tests* (WS3) gained a short paragraph for the sixth ticket and its intro and exception paragraph were corrected to match; the `tool-cli-server-commands` row no longer calls the signal mechanism this ticket's open question.
- **`HostLoggingVariableTest`** and **`LibraryUpgradeRestartTest`** name the new fixture instead of the ticket slug; the latter's prediction that this work item would grow a host restart is corrected — it did not, and the comment now says so.
- Both project files whose comments described the harness or the fixture family were brought up to date.
- **No migration note.** Nothing an application, a deployment script or a custom extension can notice changed: the product's source is untouched, and everything added is test-only.

## How to run it

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ShippedHostExecutableTest" --logger "console;verbosity=normal"
```

The targeted set this stage ran, all passing (17 cases, 51 s):

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ShippedHostExecutableTest|FullyQualifiedName~HostProgramTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~AbandonedClientProcessTest|FullyQualifiedName~HostCommandLineTest|FullyQualifiedName~HostLoggingVariableTest|FullyQualifiedName~LibraryUpgradeRestartTest"
```

`HostProgramTest`, `OutOfProcessProtocolTest` and `AbandonedClientProcessTest` cover the files the `ChildOutput` move and the harness change touch; `HostCommandLineTest` and `HostLoggingVariableTest` are the in-process halves of what the new fixture asserts out of process; `LibraryUpgradeRestartTest` is in because its comment changed. `tests/UI.Tests` also compiles against `tests/TestFixtures` and builds clean, but no case of it was run — `TestInstanceLayout.CatalogStoreConnectionString` is the one member this ticket changed that it reads, and the change keeps its value identical. **Review should widen to the other `Host*`, `Cli*` and `Instance*` fixtures** of this project, which are the neighbours a regression in the instance-list or host-command-line surfaces would show up in.

Also worth a reviewer's eye: `DATAPHOR_TEST_LOGGING=1` keeps the fixture's temporary root (an 81 MB folder, mostly the `bin` copy) as every fixture in this suite does, and was not exercised this stage.
