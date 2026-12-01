description: The command-line tool can now host a Dataphor instance in a console window and register, remove, start, stop and list the Windows services that run instances, so neither the tray configuration utility nor the development environment is needed for any of it.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/ServerCommands.cs, src/hosts/Cli/CommandLine.cs, src/hosts/Cli/Dataphor.Cli.csproj, src/hosts/Host/ServiceUtility.cs, src/hosts/Host/DataphorHost.cs, tests/DAE.Server.Tests/CliServerCommandTest.cs, tests/DAE.Server.Tests/ServiceUtilityTest.cs, docs/users-guide/command-line-tools.md, docs/architecture/command-line-tools.md, docs/architecture/hosting-protocol-discovery.md, docs/migration-notes.md, docs/modernization-plan.md, AGENTS.md
----
# `dataphor server` — landed

Six verbs, over mechanisms that all already existed and were public:

```
dataphor server run        [--instance <name>] [--logging on|off]
dataphor server install    [--instance <name>] [--image <path and arguments>]
dataphor server uninstall  [--instance <name>]
dataphor server start      [--instance <name>] [--timeout <seconds>]
dataphor server stop       [--instance <name>] [--timeout <seconds>]
dataphor server list                           [--output text|json]
```

`--instance` defaults to `Engine.DefaultServerName` everywhere. `run` hosts an instance through the public `DataphorHost.BuildHost` with a factory of its own, which is how it can set `DataphorServiceHost.LoggingEnabled` from `--logging` — the one knob the two shipped host executables have no way to be told. `install`/`uninstall` call `ServiceUtility`; `start`/`stop` drive a `System.ServiceProcess.ServiceController` with the tray utility's own arguments and its 30-second wait; `list` reads the machine's instance list and the service control manager. One member was added outside the tool, `ServiceUtility.TryGetServiceStatus`; `GetServiceStatus` and the `ServiceStatus` enum are untouched.

The implement stage is commit `ticket(implement): tool-cli-server-commands`. Review changed six files; everything it changed is below.

## Review findings

The implement diff was read first, then the handoff. Nothing was taken on trust: the two deviations the handoff flagged were checked against the code they rest on, the parser's refusals were re-measured against the built executable, and the listing was run by hand against a private instance list. One finding was a silent omission in the listing, one was a comment asserting a mechanism that no longer exists; both are fixed here.

### Fixed in this pass

- **The listing claimed every instance setting and carried seven of ten.** `ServerConfiguration` holds ten settings and the user's guide tabulates all ten; the text and JSON listings had seven, while the `NOTE:` at `WriteAsText` said "Everything else an instance carries is here" and the test was named `…CarriesEverySettingOfEveryInstance…`. The two missing booleans are the ones that matter most to show: `requiresecureconnection` and `requiresecurelistenerconnection` are what `DataphorServiceHost.ReportUnhonouredSecuritySettings` writes a warning about, and that warning tells the operator **to remove the setting from the instance configuration** — so a listing that cannot show them is the wrong tool for the one job the server's own log sends an operator to do. Both are now in both formats (`secure connection` / `secure listener`, `required` or `not required`; `requireSecureConnection` / `requireSecureListenerConnection` in JSON), measured by hand against a two-instance list, one of which sets one of them. The third omission, `devicesettings`, is a list of per-device property values and genuinely does not fit a field of a row: left out, but now **named** as a deliberate exclusion beside the connection string in the code's `NOTE:`, in the user's guide and in the plan, rather than being covered by a claim of completeness. The test's name and a stale "eight fields" comment were corrected with it.
- **A `NOTE:` asserted a Windows mechanism that does not hold.** The note at `ServerCommands.Start` explaining why `-n <instance>` beside a registration's own `-name` is harmless said "the service control manager appends them to the registered command line, and `HostCommandLine` takes the first match scanning forward … it only decides anything for a registration that carries no instance name at all". The conclusion is right and the reason is not. A start's arguments go to the service's own `ServiceMain`, not into the process command line; and — the half that needs no knowledge of Windows at all — `DataphorHost.RunServer` parses `Main`'s arguments and calls `BuildHost(instanceName, …)` **before** `host.Run()` starts the service, and nothing in the program reads a start's arguments anywhere. So the second claim is false too: those arguments cannot supply an instance name to a registration that carries none. Rewritten to the real reason. The argument is still passed, because parity with the shipped tray utility (`MainForm.cs`, `serviceController.Start(new string[] { "-n", … })`) is a real reason to pass an inert one, and it would mean something again if the fallback below were ever restored.
- **That led to an undocumented behaviour change, which is now documented.** 3.1's `DAEService` read the start parameters in `ServiceBase.OnStart` as a *fallback* instance name, used only where the registration carried no `-name` (the removed code and its own comment are in commit `ticket(implement): host-generic-host`). The generic-host move dropped that path and no migration note recorded it. The entry that removed `OnStart` now carries the consequence and the operator's remedy, and `DataphorHost.RunServer` carries an accepted-tradeoff `NOTE:` saying what was given up, that recovering it means a host lifetime of our own in place of `UseWindowsService`, and when to revisit. Not filed as a ticket: every registration the installer, the tray utility, `DAEService.exe -i` and `dataphor server install` write carries `-name "<instance>"`, so only a hand-made registration without one can reach it, and the remedy is to put the name in the registration — a maintainer would decline the fix and keep the note.
- **Two assertions, and one contract that nothing verified.** The listing case pins the two new fields, matching the exact field line rather than containing a word: "required" is a substring of "not required", so a containment assertion would have passed on either value. The one that is not bookkeeping is the third: that the catalog store connection string appears in **neither** output format. That is the password-leak claim the code's `NOTE:` makes, and nothing checked it; the fixture's instance list now carries a marker value in that setting and both formats are asserted not to contain it.

### Checked and sound

- **Both deviations the handoff flagged are right.** `InstanceManager.InstanceDirectory` resolves through `ResolveInstanceDirectory`, which creates nothing, where `GetInstanceDirectory` calls `Directory.CreateDirectory`; and `InstanceConfiguration.Load` answers a missing file with an empty configuration. Measured: `server list` against an absent folder exits 0, prints nothing in text and `[]` in JSON, and the folder is still absent afterwards.
- **`TryGetServiceStatus`'s false branch works against a real service control manager**, not only against a fresh GUID in a fixture: `server list` on this machine reported `none` for both instances of a private list, which is that branch.
- **The `--timeout` validator cannot be bypassed.** It reads `Tokens[0]`, which would be the wrong token if an option could be given twice — so that was measured: `--timeout 5 --timeout 0` and `--timeout 0 --timeout 5` are both refused by the library before any validator runs ("expects a single argument but 2 were provided", exit 2), as are `1e3` and a value past `Int32`. There is no command line on which a zero or negative wait reaches `WaitForStatus`.
- **House idioms.** Option-absence through `GetResult(option) == null` matches `ConnectionOptions` and `D4Commands`; the JSON scaffolding (a `MemoryStream`, a `Utf8JsonWriter` disposed before the stream is read, `Encoding.UTF8.GetString`) is the same shape as `ScriptResultWriter`, and the two format names come from its constants rather than new literals.
- **The help text is accurate where it makes a claim about the server.** `--logging`'s claim about the Windows event-log source matches `Server.StartLog` and `LogMessage`, both gated on `LoggingEnabled` and an administrator check. `--image`'s "path and arguments" matches `ServiceUtility.Install(instanceName, imagePath)`, whose default sibling builds `"<path>" -name "<instance>"`.
- **The platform guard is this repository's convention, not a workaround.** Every host project targets plain `net10.0` and annotates its Windows-only members; `Dataphor.Cli` builds with 0 warnings and nothing suppresses `CA1416`.
- **Error paths re-measured unelevated** (`install` → *Access is denied*; `uninstall`, `start` and `stop` of nothing registered → *does not exist*), each exit 1 with the service named — matching the handoff exactly.
- **Resource cleanup and error handling.** Every `ServiceController` and the `IHost` are in `using`; a failure to build the host is reported before anything has a logger, and a failure inside `host.Run()` is left to the hosted service that already logged it; `ServiceStateOf` catches a manager it cannot read and still lists the instance.
- **Source hygiene.** CRLF, the UTF-8 byte-order mark and tab indentation preserved in every file edited (measured). `ServerCommands.cs` is 683 lines, the largest in `src/hosts/Cli/` — `ScriptResultWriter.cs` is 505 — and most of it is help text and reasons; no run of statements is narrated by a comment, and this repository has no source-size rule. No file was reformatted or re-encoded.
- **Documentation.** The architecture text really is split rather than trimmed of reasoning: the exit-code table it dropped is tabulated in the user's guide it now points at, and the three shortened sentences each kept their reason. `check_size.py` reports 0 of 17 pages over the 1,500-word cap and `check_links.py` 0 errors of 3,840 links, after this pass's additions.

### Checked and deliberately left alone

- **A `TryGet…` that can throw.** The handoff asked for a second opinion. Kept: `false` has to mean exactly *no such service*, or `server list` cannot report `unknown` for a row whose manager could not be read, which the ticket also asks for; the alternative is a four-case public enum in a shipped assembly for one caller. The behaviour is in the XML remarks and in a migration-note entry.
- **`ServerCommands.Run` is a near-copy of `DataphorHost.RunServer`** — about twenty lines. Not factored: the two differ in where they report (a `TextWriter` the parser supplies versus `Console`), in their exit-code constants, and in setting `LoggingEnabled`, so sharing them means widening `DataphorHost`'s public surface or passing writers through it. The shared part is `BuildHost`, which *is* shared, and which is what the architecture page claims.
- **`ServerCommands.IsWin32Error` duplicates `ServiceUtility.IsServiceDoesNotExist`'s chain walk** — about eight lines, in two assemblies. Promoting it would add a public member to a shipped assembly, and a migration note, for eight lines.
- **`overridelistenerportnumber` is `(default)` in text and `0` in JSON.** Deliberate: `0` is the stored value a script wants, and the text format tells a person what it means.
- **`dataphor server` is not registered at all on a non-Windows run**, so it reports an unrecognized command there. Academic for a Windows-only product, and already on the architecture page.
- **No test was cut and no case added.** The five existing cases were read as code under review: none restates the implementation, none verifies a mock, and the two parse-level ones cover a boundary that matters (a wait of zero reports a timeout for a service that is starting perfectly well). The `start`/`stop` "already in that state" branches still have no case, for the reason the fixture gives — a fake service-control seam would test the mock — and the suite's no-machine-state rule is what forbids the real thing.

### Tripwires

None added. Four inherited, all read and still valid: the garbage-collection one at `ServerCommands.Run`; the `-n <instance>` one at `Start`, whose text is corrected above; the connection-string one at `WriteAsText`, which now also names `devicesettings`; and `ServiceStatus.Unassigned` at the enum in `ServiceUtility`. One accepted-tradeoff `NOTE:` was added, at `DataphorHost.RunServer`, for the dropped start-parameter fallback.

### Still unverified, and why there is no ticket for it

**`install`, `uninstall`, `start` and `stop` succeeding.** They need an elevated session and they change machine state. The implement session was not elevated, and **this review session is not either** (measured: `WindowsPrincipal.IsInRole(Administrator)` false), so the four success paths, the *already registered* message for a second `install`, and the *only marked for deletion* line after uninstalling a running service are all still by inspection alone. No automated test can close this: the suite's own rule is that a test must not create machine state, and registering a Windows service is machine state — which is why the fixture says so at the top rather than mocking a service control manager. So this is not a ticket; it is hand work for a human with an elevated prompt, and this is the sequence:

```
dataphor server install   --instance Throwaway
dataphor server list
dataphor server start     --instance Throwaway
dataphor server list
dataphor server install   --instance Throwaway    (expect: already registered, nothing changed)
dataphor server uninstall --instance Throwaway    (expect: marked for deletion, still running)
dataphor server stop      --instance Throwaway
dataphor server uninstall --instance Throwaway
dataphor server list
```

Two smaller things also stayed unverified, for the reasons the handoff gives, which hold up: the console-break stop of `server run` (sending a console control event to a child that shares this console hits the parent too; `HostProgramTest.TheBuiltHostStartsAndStopsTheServer` pins the stop of the same host object, and the signal mechanism is `debt-test-shipped-host-executable`'s own open question), and that a `run` or `start` of an unknown instance name adds it to the list (checking it means letting a server write into the runtime layout's own `Libraries`; it is documented in the user's guide instead). Release was not built or run locally either — CI covers it.

## What was run

Build first, then the implement stage's targeted set widened by one ring: the two other `Cli*` fixtures, `HostCommandLineTest` (the `-n` scan the corrected note rests on), `HostProgramTest` (the dependency file, which now names the host and hosting assemblies), `InstanceManagerTest` and `InstanceConfigurationTest` (the instance-list reader the listing goes through), and then the fixtures that share the process-wide instance-directory state, or the host objects a regression here would surface in — `CoreWcfProtocolTest`, `HostStopSynchronizationContextTest`, `HostBindingHookTest`, `ServerConnectionHostSeamTest`, `TerminalServiceUtilityTest`, `AliasManagerTest`, `D4RunnerCommandLineTest`.

```
dotnet build Dataphor.slnx                                              0 errors; Dataphor.Cli 0 warnings
dotnet test tests/DAE.Server.Tests --no-build --filter "<the 14 above>" 76 passed, 38 s
dotnet test … --filter "CoreWcfProtocolTest|CliServerCommand|CliD4CommandTest"   34 passed, 48 s
python tools/docs-size-check/check_size.py                              17 files, 0 over the limit
python tools/docs-link-check/check_links.py                             3,840 links, 0 errors
```

The five-part run was not called for: the change touches no build or test infrastructure, no package or property file, and nothing the lexer, parser or compiler sees.

**By hand**, against the built `dataphor.exe`: `--help` at the root and group level; `server list` in both formats against a private two-instance list written by hand, and against an absent folder; the four unelevated failure paths; and the four refused command lines that probe the `--timeout` validator's token reading. Every scratch folder was under the session scratchpad, and `git status` is clean of artifacts.

## Compatibility

Nothing on the compatibility list was touched: no D4 semantics, no registered class name, no assembly name or namespace, no file format, no error code, no WCF contract, no default port, no on-disk layout. `HostCommandLine`, `GetServiceStatus`, `ServiceStatus` and all four existing executables behave exactly as before, and the registration `install` writes is the one `ServiceUtility.Install` has always written. The one compatibility *statement* this pass changed is a correction rather than a change: the start-parameter fallback 3.1 had was already gone, and `docs/migration-notes.md` now says so.
