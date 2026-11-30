description: Add commands to the new command-line program for hosting a server instance in the foreground, and for registering, removing, starting, stopping and listing the Windows services that run instances — so none of that needs the tray tool or the development environment.
prereq: tool-cli-skeleton
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/Dataphor.Cli.csproj, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/ServerCommands.cs (new), src/hosts/Host/ServiceUtility.cs, tests/DAE.Server.Tests/CliServerCommandTest.cs (new), tests/DAE.Server.Tests/ServiceUtilityTest.cs, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/migration-notes.md
difficulty: medium
----
# `dataphor server` — host an instance, and manage its Windows service

The second WS10 work item. Six verbs, exactly the ones the plan's command table names:

```
dataphor server run        [--instance <name>] [--logging on|off]
dataphor server install    [--instance <name>] [--image <path>]
dataphor server uninstall  [--instance <name>]
dataphor server start      [--instance <name>] [--timeout <seconds>]
dataphor server stop       [--instance <name>] [--timeout <seconds>]
dataphor server list       [--output text|json]
```

`--instance` defaults to `Engine.DefaultServerName` (`Dataphor`) throughout, which is what every other program in the product defaults to.

Everything these commands need already exists and is public. This ticket wires it to a command line; it does not add a mechanism.

## What each verb does

**`run`** hosts the named instance in the foreground, stopped with Ctrl+C — the same thing `DAEServer.exe` does. Build it through `DataphorHost.BuildHost(instanceName, factory)`, which is public for exactly this: the factory creates a `DataphorServiceHost`, sets `InstanceName`, calls `Start()` and returns it, and the hosted service stops it when the host stops. `Start()` reads this machine's instance list and **adds a default configuration for a name that is not in it**, which is the documented behaviour of the shipped host and must stay — say so in `--help`, because an operator who mistypes an instance name gets a new instance rather than an error.

`--logging on|off`, default `on`, sets `DataphorServiceHost.LoggingEnabled`. This is a **new** program, so adding a switch costs no compatibility, and it is the knob `DAEServer.exe` does not have: a logging server in an elevated session also creates the Windows event-log source `Dataphor Server` and writes to the Windows event log. See the interaction note below.

**`install`** and **`uninstall`** call `ServiceUtility.Install(instanceName)` and `ServiceUtility.Uninstall(instanceName)`. The single-argument `Install` registers `DAEService.exe` from the running program's own folder with `-name "<instance>"` — **the 3.1-shaped registration**, which is what makes an in-place file replacement of an existing installation need no re-registration. Do not register `dataphor.exe` instead: that would make every registration this command writes different from the one the installer and the tray tool write. `--image <path>` passes a caller's own binary and arguments through to the two-argument overload, which is the overload an installer wants.

Both need an elevated session. The service control manager reports `ERROR_ACCESS_DENIED` (5), which arrives as a `Win32Exception`; print its message and exit 1. Do not try to detect elevation and pre-empt it — the manager's own error is the diagnosis, and a check would be one more thing to be wrong.

**`start`** and **`stop`** drive `System.ServiceProcess.ServiceController`, as the tray utility does: start with the arguments `-n <instance>`, then wait for `Running` or `Stopped` with `--timeout`, default **30 seconds**, which is the tray utility's wait. Passing `-n <instance>` is parity with the tray utility; the registered command line normally already carries `-name <instance>`, and `HostCommandLine` takes the **first** match scanning forward, so the duplicate is harmless. Record that at the site.

**`list`** reads `InstanceManager.LoadConfiguration()` and prints one row per instance: name, port, whether it listens, its listener port override, library directories, instance directory, catalog store class, and the state of its Windows service. `--output json` emits the same fields as an array of objects, with the same no-other-output rule the `d4` commands follow.

## The one change outside the CLI

`ServiceUtility.GetServiceStatus` collapses too much for a listing: reading it (`src/hosts/Host/ServiceUtility.cs`) shows it returns `Running`, `Stopped`, or `Unavailable` for **everything else** — not registered, starting, stopping, paused, and "the service control manager could not be read" are one answer. `server list` has to distinguish at least "no service registered for this instance" from "a service is registered and is in a transitional state", or its output is misleading.

Add a new member rather than changing that one:

```
public static bool TryGetServiceStatus(string instanceName, out ServiceControllerStatus status);
```

false when no service is registered for the instance, and otherwise the manager's own status. `GetServiceStatus` is left exactly as it is: the tray utility uses it and it is a public member of a shipped assembly, so changing what it returns is a compatibility surface for a custom extension. `ServiceUtility` is in the `Alphora.Dataphor.DAE.Host` assembly, so the CLI project gains a reference to `DAE.Host.csproj` here (the skeleton deliberately left it out).

While in that file, add one `NOTE:` recording that `ServiceStatus.Unassigned` is never returned by anything — it is a dead member of a public enumeration, which is a compatibility surface and so is left in place. That is a note, not work.

## Edge cases & interactions

- **`install` when the service is already registered.** `CreateService` fails with `ERROR_SERVICE_EXISTS` (1073) and the registration is not touched. The command must say which service name already exists. *Test* is not possible without elevation; *verified by inspection* plus the by-hand check below.
- **`install` whose description call fails** leaves the service registered without a description and throws, and the next `install` then fails with `ERROR_SERVICE_EXISTS`. That hazard is already recorded as a `NOTE:` in `ServiceUtility.Install`; the CLI must not add a retry that would hide it. *By inspection*.
- **`uninstall` when nothing is registered** — `ERROR_SERVICE_DOES_NOT_EXIST` (1060). Report it as a plain message, exit 1. *By inspection*.
- **`uninstall` while the service is running.** The manager marks it for deletion and it goes when the last handle closes, so the command appears to succeed and the service is still there. Say so in the output: suggest `server stop` first. *By inspection*.
- **`start` on a service that is already running, `stop` on one already stopped.** Both must be successes that say nothing happened, not errors — a deployment script runs them unconditionally. *Test* over a fake service-control seam, or *by inspection* if no seam is worth building; say which in the handoff.
- **`start`/`stop` timing out.** `WaitForStatus` throws `System.ServiceProcess.TimeoutException`; the service may still be starting. Exit 1 with a message that says the wait expired and the service may yet reach the state — not "failed to start". *By inspection*.
- **`start` on a service whose instance is not in the machine's instance list.** The service starts, the host adds a default configuration, and the instance comes up pointing its library directory at the installation folder. That is the shipped host's behaviour; `server list` run afterwards shows the new entry. Mention it in the user guide. *No test* — it writes machine state.
- **`run` with Ctrl+C.** The Generic Host's console lifetime handles it; the stop is bounded by `DataphorHost.ShutdownTimeout` (60 s) and the two CoreWCF hosts' ten seconds each before the engine's own stop begins. Do not add a second signal handler. *By inspection*.
- **`run` of an instance whose port is already held** — by another instance, or by a second `dataphor server run` of the same instance. The host fails to start, the hosted service logs it and rethrows, and the program must exit 1 rather than sit there. That path is already pinned by `HostProgramTest.AServerThatFailsToStartFailsTheHost` for `DataphorHost`; the CLI inherits it. *No new test*.
- **`run` when the listener port is already held.** The instance's own endpoints still serve and the listener does not; the hosted service already logs the long explanatory line for that case. The CLI must not treat it as a failure. *By inspection*.
- **`list` with no instance list at all** (a clean machine, or `DATAPHOR_INSTANCE_DIRECTORY` pointing at an empty folder). `InstanceConfiguration.Load` returns an empty configuration for a file that does not exist, so this is an empty listing and exit 0, not an error. Reading the list must not **create** the folder — `InstanceManager.GetInstanceDirectory` does create it and `InstanceDirectory` does not, so which one `list` reaches through matters. *Test*: with `DATAPHOR_INSTANCE_DIRECTORY` pointed at a path under a temporary folder that does not exist, `server list` exits 0, prints nothing, and the folder is still absent afterwards.
- **`list` where the service control manager cannot be read** (policy, or an account with no query right). Report the service state as unknown per row and still list the instances. *By inspection*.
- **Windows-only annotations.** `ServiceUtility` and `DataphorHost` are both `[SupportedOSPlatform("windows")]` and the CLI project is plain `net10.0`, so the command class needs the same annotation or `CA1416` fires — and `CA1416` must never be suppressed. Annotate the class, as `DAEServer`'s entry point does. *Verified by the build.*
- **Garbage collection.** `DAEServer.csproj` sets `ServerGarbageCollection` and turns concurrent collection off, because that is what the service's old configuration file asked for and it is the right setting for a long-running server. `dataphor` mostly runs one short command, where workstation collection is the better default, so leave the project's defaults alone and put a tripwire at the `server run` site: `// NOTE: server run is the same workload DAEServer.exe sets ServerGarbageCollection for; this program keeps the workstation default because its other commands are short-lived. If a deployment ever hosts an instance through this program rather than through DAEService.exe, measure it and consider a separate host executable.`
- **Interaction with `debt-test-shipped-host-executable`.** That backlog ticket is blocked on exactly one thing: the shipped host has no way to be told to run without logging, so a test cannot start it on an elevated continuous-integration runner without creating the Windows event-log source. `--logging off` here gives that ticket a precedent and probably a cheaper route — covering `dataphor server run` instead of `DAEServer.exe`. It does **not** close it: the file an installer picks up is still `DAEServer.exe` and still has no such switch. An arm has been appended to that ticket.

## Tests

One fixture, `tests/DAE.Server.Tests/CliServerCommandTest.cs`, annotated `[SupportedOSPlatform("windows")]` as `HostProgramTest` and `ServiceUtilityTest` are. It must create no machine state: no case registers, starts or stops a service, and no case writes this machine's instance list. What it can cover:

- the parse-level decisions (unknown verb, bad `--timeout`, `--logging` with a value that is neither `on` nor `off`) — exit 2;
- `server list` against a private instance list written under a temporary folder with `DATAPHOR_INSTANCE_DIRECTORY`, in both output formats, including the empty case above. `tests/TestFixtures`' `TestFixtureEnvironment` and `OutOfProcessInstance` already write a private instance list this way;
- `TryGetServiceStatus` returning false for a service name nothing has registered — one case, beside the existing `ServiceUtilityTest`.

Not covered by a test, and to be said plainly in the handoff: `install`, `uninstall`, `start` and `stop` need an elevated session and change machine state, so they are checked by hand. Run them by hand against a throwaway instance name from an elevated prompt — install, list, start, list, stop, uninstall, list — and record the output in the handoff, as `ui-config-utility` recorded what it could and could not verify.

Run, and name in the handoff: `dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliServerCommand|FullyQualifiedName~ServiceUtility|FullyQualifiedName~InstanceManager|FullyQualifiedName~InstanceConfiguration|FullyQualifiedName~HostProgramTest"`.

## TODO

- Add the `DAE.Host.csproj` reference to `Dataphor.Cli.csproj`.
- `ServerCommands.cs`: the six verbs, `[SupportedOSPlatform("windows")]`, over `DataphorHost.BuildHost`, `ServiceUtility`, `ServiceController` and `InstanceManager`.
- Add `ServiceUtility.TryGetServiceStatus` and the `ServiceStatus.Unassigned` `NOTE:`; leave `GetServiceStatus` untouched.
- Add the `server run` garbage-collection tripwire `NOTE:` and the `-n` parity note.
- Register the `server` group in `CommandLine.cs`.
- Write `CliServerCommandTest` and the one `ServiceUtilityTest` case.
- Extend `docs/users-guide/command-line-tools.md` with the six verbs, the elevation requirement, the 30-second default wait, and the two surprising behaviours an operator should know: a `run` or `start` of an unknown instance name creates that instance, and an `uninstall` of a running service only marks it for deletion.
- Extend `docs/architecture/command-line-tools.md` with how `run` relates to `DAEServer.exe` and `DAEService.exe` — one program's worth of hosting, reached three ways — and check the page against `python tools/docs-size-check/check_size.py`.
- `docs/migration-notes.md`: the new `TryGetServiceStatus` member (a public member of a shipped assembly, which a custom extension may now use), and that `dataphor server install` writes the same registration the installer and the tray tool write.
- Mark the `tool-cli-server-commands` row of the WS10 table in `docs/modernization-plan.md` **Done**, saying which verbs were verified by test and which by hand.
