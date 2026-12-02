description: A Dataphor server being put on the network with no password on its built-in administrator account now says so in its own log, every time it starts, and says how to fix it.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server.Hosting/DataphorServiceHost.cs, tests/DAE.Server.Tests/AdministratorPasswordWarningTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/deployment-and-hosting.md, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, docs/migration-notes/extensions-client-and-protocol.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/migration-notes.md, docs/README.md, docs/modernization-plan.md
----
# The administrator-password warning — landed

A hosted instance whose built-in `Admin` account has no password now writes one warning to its own log on every start, naming the account, saying that no right can be revoked from it, and giving both remedies: `SetPassword('Admin', '<the password>')` executed against the instance, or the `Admin` user edited in Dataphoria's Manage Users form. Nothing about logging in changed — a blank-password `Admin` login works exactly as it did. Whether a *new* instance must have an administrator password is untouched and still waits on an owner decision in `tickets/blocked/62-security-admin-default.md`.

The check is `ReportUnsetAdministratorPassword()` in `DataphorServiceHost.Start`, immediately after the existing `ReportUnhonouredSecuritySettings` call and before any endpoint opens, so it fires when and only when the server is being put on the network: the in-process harness and the server fixtures also start a full server and log in as `Admin` with no password, and are reachable by nobody. It reads `Server.AdminUser.Password` and tests it against the empty string, which is the test `Server.SaveSecurity` makes, because `Schema.SecurityUtility.Encrypt` returns `String.Empty` unchanged. The warning text this start wrote is also readable from the host as the new read-only `DataphorServiceHost.UnsetAdministratorPasswordWarning`, which is the seam the test asserts through; it is not on `IDataphorServiceHost`, so no interface a host application implements changed.

Implemented by `ticket(implement): security-admin-password-warning`, with one new fixture (`tests/DAE.Server.Tests/AdministratorPasswordWarningTest.cs`, one case, both arms of the branch: a fresh instance warns and names `Admin`; the same instance after `SetPassword`, started again over the same catalog, does not). That commit also split `docs/migration-notes/deployment-and-hosting.md` — it stood at 3,964 words against the 4,000-word gate, so seven installation-and-service entries moved to the new child page `deployment-and-hosting/installing-and-the-service.md` before the new entry was appended.

## Review findings

### Verified end to end, which the handoff had left open

The handoff's largest stated gap was that nothing confirmed the warning reaches a real log file, the suite running its servers with logging off. Closed by hand in this pass rather than by a new test: the fixture was run once with `DATAPHOR_TEST_LOGGING=1`, which turns the engine's logging on and keeps the instance directory, and the instance's own log was read. The first start's log carries `Warning: This instance's Admin account has no password, ...` between `ServerStarted` and `Creating WCF Service...`; the second start's log — the same instance, now with an administrator password — carries no warning at all. Run unelevated, so no Windows event-log source was created; that is exactly the reason the suite keeps logging off, and why this stays a by-hand check instead of an assertion in the fixture.

### Fixed in this pass

**The new public property was missing from the migration notes.** The project's rule adds an entry for a public member a custom C# extension or host application could notice, and every earlier addition to this same class is recorded that way — `HostName`, `LoggingEnabled`, `IsListening`, `ConnectionIdleTimeInSeconds`, `NativeServer`, and `ListenerServiceHost`'s own `IsStarted` and `StartFailureMessage`. `UnsetAdministratorPasswordWarning` had none: the implement commit's entry is on `deployment-and-hosting.md` and describes the operator-visible warning, not the host's surface. Added one entry to `docs/migration-notes/extensions-client-and-protocol.md`, the declared page for the hosts, with its `pages.tsv` line, and corrected that tool's entry-count sentence to 249 for the append.

### Parked as a tripwire, not a ticket

The warning is written *before* the endpoints open, so a start that then fails to take its port leaves a warning in the log about an instance that never came up. It is conditional, not a defect — `ReportUnhonouredSecuritySettings` has the same property and the same placement, and a failed start also logs its own error — so it is recorded as a `NOTE:` at the site saying to move both reports after `_host.Start()` if an operator is ever misled by one, rather than only this one.

### Weighed and left alone

- **The product property as a test seam.** Accepted. The alternatives are worse: a static decision function would test the decision without testing that the host makes it, and reading the log needs a logging server, which in an elevated process (a CI runner) also creates and writes the Windows event-log source — the reason this suite runs its servers silent. The precedent is on the same class and is recorded in these notes the same way. Holding the message text rather than a `bool` is what lets the test assert that the warning names `Admin`, and lets a host application show an operator the exact text.
- **One test case with two arms.** The second arm needs the first arm's server to have set the password, so splitting it would mean starting three servers instead of two for no new coverage.
- **The message wording is unasserted prose**, except the one term `Admin`. Correct: an assertion on the rest would pin prose, and the wording is now in three documents a reader checks instead.
- **The `Look for` cell uses the `nothing literal` form** rather than the message text. Agreed with the implementer, against the ticket's own suggestion: nobody's deployment contains the text of a message this release is the first to write, so a literal there would be a search term that cannot hit.
- **The migration-notes cut** leaves the configuration utility with one entry on the child (it registers and controls the service) and three on the parent. Checked and left: those four are independent facts about one program, the child's own description states the boundary, and moving entry `9789098f9b00` back would be a preference, not a correction.

### Checked and sound

- `Server.AdminUser` cannot throw after a successful `_server.Start()`: `_adminUser` is assigned on a first run by `Engine.InternalRegisterCoreSystemObjects` and on every later start by `Server.ResolveCoreSystemObjects`, which are the two arms of `Server.InternalInitializeCatalog`. The empty-string test matches `Server.SaveSecurity` and `SecurityUtility.Encrypt`'s own first line, as the comment claims.
- A **null** stored password would make the warning silent, and the store's password column is nullable — but nothing writes null (`InsertUser` and `SetUserPassword` always write at least `String.Empty`), and a null there would already throw in `Server.ValidateLogin` through `DecryptPassword` long before this check mattered. Matching `SaveSecurity` exactly, as the comment requires, is the right call; no guard added.
- Both remedies the message names exist and are reachable: `System.SetPassword` is a shipped operator with a signature golden, and Dataphoria's Manage Users command is the live branch of `UserNode.cs`, loading `Form('Security', 'UserBrowse')`. The `ALLOWMANAGEUSERS` variant, which no longer compiles, is the *other* branch and is not what the message points at.
- Nothing suppresses anything: the two warnings are two guarded calls in sequence, and an instance that trips both gets both, in the order a monitoring setup already sees.
- No public-surface or contract-parity test covers the host's members, so the new property needed no golden update; `ContractParityTest` compares WCF contracts only.
- **The split is faithful.** The seven moved rows are byte-identical on the child, every `pages.tsv` key is unchanged, both indexes link the child as they link the other children, and the measured sizes are parent 3,051 and child 1,184 words. The README's rewritten "next child" claim re-measures correctly: `d4-language.md` at 3,597 and `extensions-user-interface.md` at 3,565 are now the fullest pages. The flag it newly documents, `check_size.py --limit 0`, exists and prints what it says.
- **No architecture text was owed.** No page under `docs/architecture/` owns the `Admin` account — none so much as mentions it — and `hosting-protocol-discovery.md`, which does cover what a starting host reports, is about hosting mechanics; it also stands at 1,453 of its 1,500-word cap, so text there would have needed a split first. `docs/admin/security.md` is `security-threat-model-doc`'s to write.
- `tickets/blocked/62-security-admin-default.md` reads as though the warning is still being built. Left as it is: it is a human's decision file, its `prereq:` resolves against this ticket, and nothing in its substance or its recommendation depends on the tense.

### No tickets filed

Nothing reached the filing bar. The one fixable finding was documentation and is fixed above; the one latent concern is conditional and is a tripwire; and the requiring-half question — whether a new instance must *have* an administrator password — is already a human's decision in `tickets/blocked/`, not a ticket this pass should duplicate.

## Validation

```
dotnet build Dataphor.slnx                                  # 0 errors, 204 warnings (all pre-existing)
dotnet test tests/DAE.Server.Tests --no-build --filter "AdministratorPasswordWarningTest|HostBindingHookTest|ConnectionSecurityModeTest|CoreWcfProtocolTest|ServerConnectionHostSeamTest|HostStopSynchronizationContextTest|InstanceConfigurationTest|InstanceManagerTest|ServiceUtilityTest" (each as FullyQualifiedName~)
                                                            # 41 passed, 50 s
dotnet test tests/DAE.Server.Tests --no-build --filter "HostProgramTest|HostCommandLineTest|OutOfProcessProtocolTest|CliServerCommandTest" (each as FullyQualifiedName~)
                                                            # 14 passed, 18 s
DATAPHOR_TEST_LOGGING=1, AdministratorPasswordWarningTest    # 1 passed; the instance's own log then read by hand (above)
AdministratorPasswordWarningTest, HostBindingHookTest, ConnectionSecurityModeTest, after this pass's edits
                                                            # 12 passed, 21 s
python tools/docs-migration-notes/check_notes.py            # 249 entries on 19 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes   # 9 tests, OK
python tools/docs-size-check/check_size.py                  # 43 files, 0 over the limit
python tools/docs-link-check/check_links.py                 # 4,011 links, 0 errors
```

The implement stage's targeted set is the first command, one ring wider: the hosting fixtures it ran plus the instance-configuration, instance-list and service-utility fixtures a change at this site could disturb, and the `dataphor server` commands that start a host out of process. The engine fixtures and the D4 coverage scripts were not run and are not owed: nothing under `src/engine/DAE` or `src/engine/Server` changed, which is the point of the chosen site. No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.
