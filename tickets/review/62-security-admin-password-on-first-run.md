description: A new Dataphor instance can now be created with a password already on its built-in administrator account: the program starting the server hands the password in, and the server puts it on the account as it creates the instance's database. Nothing can reach it yet from a program a person runs — that is the next ticket.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, src/engine/Server.Hosting/DataphorServiceHost.cs, tests/DAE.Server.Tests/AdministratorPasswordOnFirstRunTest.cs, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
Decided by the product's owner, 2026-12-17: Option A of `security-admin-default`. First run of a server that is not an in-process engine takes an administrator password from its start-up configuration and applies it as it creates the catalog; where none is supplied the `Admin` account is created with no password and the instance warns in its own log, exactly as it does today. Nothing about logging in changes.

This is the first of three tickets and builds the mechanism only. `security-admin-password-cli` adds the two `dataphor server` verbs and `security-admin-default` adds Dataphoria's field, the installer's exit text and the documentation. The warning half shipped earlier as `security-admin-password-warning`.

# What landed

**`Server.SupplyAdministratorPassword(string password)`** (src/engine/Server/Server/Server.cs, above `InternalRegisterCoreSystemObjects`). Refuses unless the server is stopped, through the same `CheckState(ServerState.Stopped)` guard `CatalogStoreClassName` and `InstanceDirectory` use. Null or the empty string is normalized to "nothing supplied" at the call, so the held value has one representation and a caller passing on whatever an operator typed needs no branch. Called twice, the last call wins. A method rather than a property because the value must never be readable back off a running server. It is on `Server` and not `Engine` deliberately — a bare engine has no catalog store and creates no `Admin` row anybody can log in as.

**Applied where the catalog is created.** In `Server.InternalRegisterCoreSystemObjects`, immediately after the `catalogSession` local is taken and before the device grants, so it is inside the first-run transaction `RegisterCoreSystemObjects` opened:

```csharp
catalogSession.SetUserPassword(AdminUserID, Schema.SecurityUtility.EncryptPassword(_administratorPassword));
_administratorPassword = null;
```

Through `SetUserPassword` rather than by assigning `_adminUser.Password`, so the cached account object and the catalog store row move together and this takes the path the `SetPassword` operator takes. That method is only reached on a first run — `Engine.InternalInitializeCatalog` calls `RegisterCoreSystemObjects` when `DetermineFirstRun` is true and `Server.ResolveCoreSystemObjects` resolves the account from the store on every later start — so applying it there *is* the "first run only" rule rather than a test of it.

**`Server.InternalStarted` is overridden** (new; `Engine`'s was virtual and unoverridden) to call `ReportAdministratorPasswordNotApplied` after `base.InternalStarted()`. A password still held once a start has finished means that start created no catalog, so one `LogEntryType.Warning` is written saying an administrator password was supplied, that this instance already has a catalog so it was not applied, and how to change the password of an instance that already exists. The message is also exposed as **`Server.AdministratorPasswordNotAppliedWarning`** (null when there was none), for the reason `DataphorServiceHost.UnsetAdministratorPasswordWarning` exists: this suite runs its servers with logging off, so a test has no log to read. The plaintext is dropped before the message is built and never appears in it.

**`DataphorServiceHost.SupplyAdministratorPassword(string password)`**, guarded by `CheckInactive()` like the other host members, holding the value until `Start(ServerConfiguration)` hands it to the server it builds — immediately after `_server.LoggingEnabled = _loggingEnabled` and before `_server.Start()` — and clearing its own copy there. `IDataphorServiceHost` is untouched, as the ticket required.

**Not a `ServerConfiguration` setting**, with a `NOTE:` saying so at both new members: a `ServerConfiguration` is serialized to `%ProgramData%\Alphora\Dataphor\4\ServerConfigurations.config`, a world-readable file and a compatibility surface, so a password attribute there would trade one weak default for a worse one.

# One deviation from the ticket, and the reason

The not-applied warning names **both** remedies: `dataphor server set-admin-password` as the ticket specified, and `SetPassword('Admin', '<the password>')` executed against the instance. The verb does not exist until `security-admin-password-cli` lands, and a warning whose only instruction names a command the product does not yet ship is a warning an operator cannot act on. The second clause is the vocabulary the already-shipped blank-password warning uses, so the two messages now agree. **Check this is the wanted wording** — if the set is expected to land together and the `SetPassword` clause reads as noise afterwards, it is one string to cut.

# What a reviewer should check

- **The apply site is inside the first-run transaction and nothing else can reach it.** `RegisterCoreSystemObjects` opens an isolated transaction and rolls it back as a whole on failure, and `SetUserPassword` registers a `SetUserPasswordInstruction` when `ServerProcess.InTransaction`, so a failed first run takes the password back with the catalog. The held value is cleared immediately after the call, as the ticket directed, so a rolled-back first run reports neither applied nor not-applied — the server did not start at all, so nobody is misled, but it is the one state transition nothing asserts.
- **`ResolveUser` during the first run resolves the object `base.InternalRegisterCoreSystemObjects` just inserted**, not a store read: `CatalogDeviceSession.InsertUser` caches the user, and `ServerCatalogDeviceSession.InsertUser` writes the store row, which `SetUserPassword`'s `UpdateUser` then updates. This is why the second start in the first test case matters — it proves the value reached the store rather than only the cached object.
- **Compatibility.** No D4 semantics, operator signature, class name, file format, error code, contract shape, port or on-disk layout changed. Two public members were added and nothing was removed or renamed. `Server.SaveSecurity` already emits `SetEncryptedPassword` for `Admin` when the stored value is not the empty string, so an instance created with a password carries it into its catalog rebuild script with no change there (src/engine/Server/Server/Server.cs, the `Engine.AdminUserID` case of the Users cursor).
- **One new caller of `Schema.SecurityUtility.EncryptPassword`**, on the same path `SetPassword` uses — one more line for `security-password-storage-design` to move, and nothing it has to rethink.

# Known gaps

- **Nothing a person can run reaches the mechanism.** By design; `security-admin-password-cli` and `security-admin-default` add the callers. A reviewer will find no end-to-end path from a command line or a dialog, and should not file that as a finding.
- **The plaintext is an ordinary managed `string`.** It is let go of as early as it can be — on the host at `Start`, on the server inside the first-run transaction or at the not-applied report — but it is not a `SecureString`, is not zeroed, and can survive in the managed heap until collection. That is the same exposure every password that reaches this server already has (a `SessionInfo.Password` crosses the wire and sits on a session), so it was not treated as this ticket's problem; `security-password-storage-design` is where it belongs if it is anyone's.
- **`AdministratorPasswordNotAppliedWarning` is reset at the beginning of each start and is not cleared by `Stop`.** A reader of a stopped server object still sees the last start's warning, where `DataphorServiceHost.UnsetAdministratorPasswordWarning` is nulled in `Stop`. Harmless (a `Server` object is not reused across hosts in any shipped path) but asymmetric with the neighbouring property.
- **Three edge cases are covered by inspection only**, as the ticket directed: a call on a started server (the `CheckState` call), two calls before one start, and the impossibility of supplying one to an in-process engine (the method is on `Server`).
- **No pass-through property on the host for the not-applied warning.** The test reaches it as `((Server)host.Server).AdministratorPasswordNotAppliedWarning` because `DataphorServiceHost.Server` is typed `IServer`. The ticket put the member on the server and only there; if a host application is expected to show the warning, that cast is the seam to reconsider.

# Tests

New fixture `tests/DAE.Server.Tests/AdministratorPasswordOnFirstRunTest.cs`, built the way `AdministratorPasswordWarningTest` is — `HostedInstance.NewHost()` and `HostedInstance.Configuration(...)` over a directory from `TestEnvironment.NewDirectory`, ports from `HostedInstance.ReserveLoopbackPorts`, two starts over one instance directory per case, not `[Parallelizable]`.

| Test | What it verifies |
|---|---|
| `TestAnInstanceCreatedWithAnAdministratorPasswordHasIt` | A first run given a password creates the account with it: no blank-password warning and no not-applied warning; a login as `Admin` with that password runs `select 1;`; a login as `Admin` with the empty password is refused with `ServerException.Codes.InvalidPassword`. A second start of the same directory, supplying the empty string, is silent on both warnings — which proves the password reached the catalog store and that an explicit empty string means "nothing supplied" |
| `TestAnAdministratorPasswordIsNotAppliedToAnInstanceThatAlreadyExists` | An instance created with no password warns, as today. A second start of it supplying a password writes `AdministratorPasswordNotAppliedWarning`, leaves the stored password untouched (a blank-password `Admin` login still succeeds) and still writes the blank-password warning |

Neither warning's wording, level or write site is asserted — only whether each was written, an assertion on message text pinning prose rather than behaviour. `AdministratorPasswordWarningTest` was **not** changed; it is the record of what this must not disturb.

# Validation run

`dotnet build Dataphor.slnx` — 0 errors, 203 warnings, all pre-existing (the Dataphoria `WFDEV004`/`CS0672` set and the `Assert.Catch(TestDelegate)` obsoletions in `ApplicationTransactionTest`). Then the targeted filter the ticket named:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=AdministratorPasswordOnFirstRunTest|Name=AdministratorPasswordWarningTest" --logger "console;verbosity=normal"
```

3 of 3 passed in 14.7 s (`StatementChangeCheck: 0 statement(s) changed, 0 skipped, 446 compared`). No wider run was made — regression testing is review's, and the two fixtures above are the whole diff's test surface.

**For the review pass:** one ring wider is the other hosted-server fixtures of `tests/DAE.Server.Tests` that start a server through `DataphorServiceHost` and so cross the changed `Start(ServerConfiguration)` path and the changed `InternalRegisterCoreSystemObjects` — `CoreWcfProtocolTest`, `ConnectionSecurityModeTest`, `ConnectionKeepAliveTest`, `SystemRightRegistrationTest` (the other reader of the first-run registration), `StoreRebuildWorkflowTest` (the catalog rebuild script carrying `Admin`'s password) and the `Security.*` coverage scripts. No part commands: the change touches neither the build nor the test infrastructure, and nothing every script goes through.

# Documentation

One migration-note entry on `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` (the page was 1,856 words and is now 2,172 of the 4,000-word cap), with its `pages.tsv` line, key `98e513467609`. `Look for` uses the `nothing literal` form — an application contains nothing that refers to this — naming a host application that creates instances for a person as the way to tell instead. `python tools/docs-migration-notes/check_notes.py` reports 363 entries on 36 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 66 files, 0 over the limit.

No user's-guide page was touched and the plan was not edited: `docs/users-guide/security-posture.md` and `docs/users-guide/command-line-tools.md` are `security-admin-password-cli`'s and `security-admin-default`'s, and the plan's `security-admin-default` row already carries the decision and names all three work items, with no row of its own for this slug to mark done.
