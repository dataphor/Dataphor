description: Review the six new command-line commands for hosting a Dataphor instance and for registering, removing, starting, stopping and listing the Windows services that run instances.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/Dataphor.Cli.csproj, src/hosts/Host/ServiceUtility.cs, tests/DAE.Server.Tests/CliServerCommandTest.cs, tests/DAE.Server.Tests/ServiceUtilityTest.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/architecture/hosting-protocol-discovery.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
# `dataphor server` — review

The six verbs the plan's WS10 command table names are in, over the existing public mechanisms and adding none:

```
dataphor server run        [--instance <name>] [--logging on|off]
dataphor server install    [--instance <name>] [--image <path and arguments>]
dataphor server uninstall  [--instance <name>]
dataphor server start      [--instance <name>] [--timeout <seconds>]
dataphor server stop       [--instance <name>] [--timeout <seconds>]
dataphor server list                           [--output text|json]
```

`--instance` defaults to `Engine.DefaultServerName` everywhere. `run` builds a host through the public `DataphorHost.BuildHost` with a factory of its own, which is how it sets `DataphorServiceHost.LoggingEnabled`; `install`/`uninstall` call `ServiceUtility.Install`/`Uninstall`; `start`/`stop` drive a `System.ServiceProcess.ServiceController` with the tray utility's own arguments and its 30-second wait; `list` reads the machine's instance list and the service control manager. The CLI project gained references to `DAE.Host.csproj`, `Server.Hosting.csproj` and the `System.ServiceProcess.ServiceController` package.

One member was added outside the CLI: `ServiceUtility.TryGetServiceStatus`. `GetServiceStatus` and the `ServiceStatus` enum are untouched.

## What to run

Build first; a build error is never left for CI.

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CliServerCommand|FullyQualifiedName~ServiceUtility|FullyQualifiedName~InstanceManager|FullyQualifiedName~InstanceConfiguration|FullyQualifiedName~HostProgramTest|FullyQualifiedName~CliCommandLineTest|FullyQualifiedName~CliD4CommandTest|FullyQualifiedName~HostCommandLineTest"
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py
```

That filter is the implement stage's targeted set plus the neighbours a regression here would show up in: the other two `Cli*` fixtures (the root command's description and subcommand set changed), `HostCommandLineTest` (the `-n <instance>` parity claim rests on how that parser scans), and `HostProgramTest`, which is what checks that `dataphor.deps.json` — now naming the host and hosting assemblies — is satisfied by the runtime layout. **38 cases, all passing, about 19 s.** Nothing else in the suite touches these files, and the change is not one that cuts across the build or the compiler, so the five-part run is not called for.

## Use cases, and how to check them

**The listing, which is the one verb with real output.** Point `DATAPHOR_INSTANCE_DIRECTORY` at a folder of your own holding a `ServerConfigurations.config` (the shape is in [the user's guide](../../docs/users-guide/dataphor-service.md#an-example); a hand-written file needs the two `xmlns` declarations or BOP reads nothing and the listing comes back silently empty — that cost ten minutes here). Then:

- `dataphor server list` — one block per instance, eight fields each, with the service named and its state.
- `dataphor server list --output json` — one array, one object per instance, same fields; a setting the instance leaves empty is `null`, not `""`.
- The same with the variable pointed at a path that **does not exist** — exit 0, nothing printed, and the folder still absent afterwards. That last part is the whole reason the code does not call `InstanceManager.LoadConfiguration`.

**Hosting.** `dataphor server run --instance <throwaway> --logging off` against a private instance list whose entry has a library directory and an instance directory of its own. The instance starts and serves its port; with `--logging off` it writes no `Log` folder at all, with the default `--logging on` it writes `Log\Dataphor.log`. Never point it at an instance whose library directory is the runtime layout's own `Libraries`: a running server writes into its library directory.

**The service verbs need an elevated prompt.** `install`, `list`, `start`, `list`, `stop`, `uninstall`, `list` against a throwaway instance name is the sequence that exercises all of them, and it is the sequence that was *not* run here (see below).

## Deliberate deviations from the implement ticket — check these first

Three places where the ticket's prose and its own edge cases pulled in different directions, and the edge case won:

- **`list` does not call `InstanceManager.LoadConfiguration()`**, although the ticket's prose says it does. That method reaches the file through `InstanceManager.GetInstanceDirectory`, which **creates** the instance folder, and the ticket's own edge case and test require that listing create nothing. It reads `InstanceConfiguration.Load(Path.Combine(InstanceManager.InstanceDirectory, InstanceManager.InstanceConfigurationFileName))` instead, which resolves without creating and answers a missing file with an empty configuration. The reason is at the site.
- **`TryGetServiceStatus` throws where the service control manager cannot be read**, rather than answering false. The ticket's one-line contract was "false when no service is registered … otherwise the manager's own status", and false covering *both* "not registered" and "could not be read" would have left `server list` unable to report the state as unknown per row, which the ticket also asks for. So false means exactly "no such service" (`ERROR_SERVICE_DOES_NOT_EXIST`, read off the `Win32Exception` under the framework's `InvalidOperationException`), and `ServerCommands.ServiceStateOf` catches the rest and reports `unknown`. Worth a second opinion: it is a `TryGet…` that can throw.
- **The text listing is a block per instance, not a line.** Eight fields, one of them a semicolon-separated list of absolute paths, do not fit a line anyone can read; `--output json` is the format for a script. The output is in the user's guide so a reviewer can judge it.

Two more choices worth a look:

- **`CommandLine.NewRootCommand` registers the group behind `if (OperatingSystem.IsWindows())`.** `ServerCommands` is `[SupportedOSPlatform("windows")]` as the ticket asked, and the project is plain `net10.0`, so without the guard `CA1416` would fire — and the alternative, annotating the call site, propagates to `Program.Main`, `Program.Run` and both existing `Cli*` fixtures. The guard is the analyzer's own supported pattern and keeps the change off four files that have nothing to do with services. Nothing suppresses `CA1416`. The cost: on a non-Windows run `dataphor server` would report an unrecognized command, which is academic for a Windows-only product.
- **The instance's `catalogstoreconnectionstring` is in neither output format.** It is the one instance setting that can carry a password, and a listing is what an operator pastes into a support request. Recorded as a `NOTE:` at the site saying to give it a switch of its own if a caller ever needs it. If the reviewer disagrees, that is the line to argue with.

## Tests added

| Case | What it verifies |
|---|---|
| `CliServerCommandTest.EveryRefusedCommandLineExitsWithTheUsageCodeAndSaysWhy` | Seven command lines that must not run: the group with no verb, an unknown verb, a `--timeout` that is not a number, `--timeout 0`, `--timeout -5`, a `--logging` that is neither `on` nor `off`, an unknown `--output`. Each exits 2 and says what is wrong. The zero and negative waits matter most: `WaitForStatus` with a deadline already past reports a timeout for a service that is starting perfectly well |
| `CliServerCommandTest.EveryAcceptedCommandLineParsesWithNoError` | The other side of that boundary — `--timeout 1` and `--timeout 600` are waits, both `--logging` spellings parse, `--image` takes a quoted path with arguments — parsed and not invoked, because invoking would host a server or change this machine's services |
| `CliServerCommandTest.TheListingCarriesEverySettingOfEveryInstanceAndTheStateOfItsService` | Both output formats against an instance list of the run's own: every setting of an instance that sets everything, `null` rather than `""` for each setting the second instance leaves alone, the service name, and `none` for a service nothing has registered — the state the listing exists to tell apart from a transitional one |
| `CliServerCommandTest.AnInstanceListThatIsNotThereIsAnEmptyListingAndIsNotCreated` | Exit 0, nothing on either stream, and the instance folder still absent — the one case that pins the first deviation above |
| `ServiceUtilityTest.UnregisteredServiceIsReportedAsHavingNoServiceRatherThanAStatus` | `TryGetServiceStatus` answers false for a fresh GUID instance name. Small, and it is the branch the listing's `none` depends on: it also proves the `ERROR_SERVICE_DOES_NOT_EXIST` detection reaches through whatever the framework wraps it in |

No case registers, starts or stops a service, and none reads or writes this machine's instance list; the two listing cases redirect `DATAPHOR_INSTANCE_DIRECTORY` to a run folder and restore what was there, as `InstanceManagerTest` does.

**No test was written for** the `start`/`stop` "already in that state" and "already in transition" branches. The ticket offered a fake service-control seam as an option; building one means abstracting `ServiceController` behind an interface this product has no other use for, and the test would then be a test of the mock. They are verified by inspection, and the branching is six lines in `Control`.

## What was not verified, and why

Honest list; the reviewer should treat all of it as unmeasured.

- **`install`, `uninstall`, `start` and `stop` succeeding.** They need an elevated session and change machine state, and the session that did this work was **not elevated** (measured: `WindowsPrincipal.IsInRole(Administrator)` false). What *was* run unelevated, against a throwaway instance name, each exiting 1 with the service named:
  - `server install` → `The Windows service Alphora Dataphor (<name>) could not be registered. Access is denied.`
  - `server uninstall` (nothing registered) → `… could not be removed. The specified service does not exist as an installed service.`
  - `server start` / `server stop` (nothing registered) → `… could not be started. Service 'Alphora Dataphor (<name>)' was not found on computer '.'.` with `caused by: The specified service does not exist as an installed service.`
  So the elevation refusal, the not-registered refusal and the exit codes are measured; the success paths, the `ERROR_SERVICE_EXISTS` message for a second `install`, and the "only marked for deletion" line after uninstalling a running service are **by inspection only**. Running the seven-step sequence above from an elevated prompt is the single most valuable thing this review can add.
- **The console-break stop of `server run`.** The start-and-serve was measured by hand (see below); the Ctrl+C stop was not, because sending a console control event to a child that shares this console would hit the parent too. `HostProgramTest.TheBuiltHostStartsAndStopsTheServer` pins the stop of the same host object built the same way, and the signal mechanism is `debt-test-shipped-host-executable`'s own open question.
- **That a `run` or `start` of an instance name not in the list adds it to the list.** This is `DataphorServiceHost.Start()`'s unchanged, documented behaviour, and checking it means letting a server write into the runtime layout's own `Libraries` folder (the default configuration points there). Documented in the user's guide as one of two surprises instead.
- **A service control manager that cannot be read at all**, which is the `unknown` row state. By inspection.
- **Release.** Only Debug was built and run locally; CI covers Release.

**What was run by hand, and what it showed:** `--help` at the group and verb level for all six; `server list` in both formats against a hand-written private instance list (output in the user's guide) and against an absent folder; `server run --instance CliRunCheck --logging off` and the same with the default `--logging on`, each against a private instance list with its own library and instance directories — the instance started, served 127.0.0.1:18761, created `Catalog\DAECatalog.sqlite`, and wrote `Log\Dataphor.log` **only** with logging on; and the four unelevated failure paths above. Every scratch folder was deleted afterwards and `git status` is clean of them.

## Notes parked in the code (the tripwire index)

- `ServerCommands.Run` — the garbage-collection tripwire the implement ticket specified verbatim: this program keeps the workstation default because its other commands are short-lived; if a deployment ever hosts an instance through it rather than through `DAEService.exe`, measure it and consider a separate host executable.
- `ServerCommands.Start` — why `-n <instance>` is harmless beside a registration that already carries `-name "<instance>"`: the manager appends it and `HostCommandLine` takes the first match scanning forward, so it is ignored for an ordinary registration and only decides anything for one carrying no instance name at all. **It can never override the instance a registration names** — the implement ticket's wording suggested otherwise and this is the corrected reading; `HostCommandLineTest` is where the scan is pinned.
- `ServerCommands.WriteAsText` — the catalog store connection string is in neither format, because it can carry a password.
- `ServiceUtility`, at the enum — `ServiceStatus.Unassigned` is returned by nothing and read by nothing, and is kept because the enumeration is public and a custom extension may name it in a switch. A note, not work, as the implement ticket said.

## Documentation changed

- `docs/users-guide/command-line-tools.md` — a *Hosting and managing instances* section with the six verbs, the elevation requirement, the 30-second default wait, the listing's own output and state words, and the two surprises (an unknown instance name is created, not refused; an uninstall of a running service only marks it for deletion). The JSON section gained the listing's shape and the exit-code section the new causes of 1 and 2.
- **The architecture text is split across two pages, deliberately.** `docs/architecture/command-line-tools.md` was at 1,404 words of a 1,500-word cap, and the subject divides cleanly: the "one program's worth of hosting, reached three ways" statement went to `docs/architecture/hosting-protocol-discovery.md`, which already owns `DataphorHost`, `DAEServer` and `DAEService` and had the headroom, and the tool page got a lean *server group* section (what it reaches, why `TryGetServiceStatus` exists, the platform guard) with a link to the other. Both pass `check_size.py`.
- **That still needed about 55 words trimmed from existing text on the tool page, which a reviewer should check**: the exit-code table, which was a verbatim copy of the user's guide's, is now one sentence pointing at it, and three sentences lost a redundant clause each (the `System.Internet` mapping rationale, the store-reference mechanism, the `ConnectionOptions` reuse example). No reasoning was dropped — each trimmed clause is recorded in the user's guide, in a project file comment, or in the plan — but that judgement is exactly what a second reader is for.
- `docs/migration-notes.md` — two entries: the new command group (with the fact that `install` writes the same registration the installer, the tray utility and `DAEService.exe -i` write), and `TryGetServiceStatus` as a new public member of a shipped assembly with `GetServiceStatus` untouched.
- `docs/modernization-plan.md` — the WS10 row marked **Done**, saying which verbs were verified by test and which by hand; and the `tool-cli-server-commands` hand-on paragraph under *Generic host* corrected, because this item built on `ServiceUtility` and `DataphorHost.BuildHost` and **not** on `HostCommandLine`, so the string-table cleanup that paragraph expected is not part of it.
- `AGENTS.md` — the `Cli` layout row now names the six verbs, the two new project references and the third fixture.
- `tickets/backlog/debt-test-shipped-host-executable.md` — its existing WS10 arm updated to say the `--logging off` switch has landed and was measured, so the cheaper route it describes is available now rather than conditional. Nothing else about that ticket changed; it is still open.

## Compatibility

Nothing on the compatibility list was touched. No D4 semantics, no registered class name, no assembly name or namespace, no file format, no error code, no WCF contract, no default port, no on-disk layout. `HostCommandLine`, `GetServiceStatus`, `ServiceStatus` and all four existing executables are byte-for-byte unchanged in behaviour; the registration `install` writes is the same one `ServiceUtility.Install` has always written.
