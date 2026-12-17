description: A new Dataphor instance can be created with a password already on its built-in administrator account instead of without one — the program starting the server hands the password in, and the server puts it on the account as it creates the instance's database.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, src/engine/DAE/Server/Engine.cs, src/engine/Server.Hosting/DataphorServiceHost.cs, src/engine/DAE/Schema/Security.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, tests/DAE.Server.Tests/AdministratorPasswordWarningTest.cs, tests/TestFixtures/HostedInstance.cs, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md
difficulty: medium
----
Decided by the product's owner, 2026-12-17: **Option A** of `security-admin-default`. First run of a server that is not an in-process engine takes an administrator password from its start-up configuration and applies it as it creates the catalog; where none is supplied the `Admin` account is created with no password and the instance warns in its own log, exactly as it does today. Nothing about logging in changes. The decision is now in the plan's WS11 target and in the `security-admin-default` row, which also records why the installer is not the place for this: the installer never creates a catalog, and four of the five ways an instance comes into existence do not involve the installer at all.

This is the first of three tickets. It builds the mechanism and nothing else: there is no way for a person to reach it until `security-admin-password-cli` adds the two `dataphor server` verbs and `security-admin-default` adds Dataphoria's field and the documentation. The warning half shipped already, as `security-admin-password-warning`.

# What exists now

`Engine.InternalRegisterCoreSystemObjects` (src/engine/DAE/Server/Engine.cs:739) creates the `Admin` account with `String.Empty` as its password and inserts it. That method runs on a first start against an empty catalog store and never again — `Engine.InternalInitializeCatalog` calls it when `DetermineFirstRun` is true, and `Server.ResolveCoreSystemObjects` resolves the account from the store on every later start. `Server.InternalRegisterCoreSystemObjects` (src/engine/Server/Server/Server.cs:968) overrides it to add the device grants and the system rights.

`ServerCatalogDeviceSession.SetUserPassword` (src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs:1980) is what the `SetPassword` D4 operator calls. It resolves the account, assigns the stored form onto that same cached `Schema.User` instance, and writes the store row when the server is not an engine. The stored form is `Schema.SecurityUtility.EncryptPassword`, and `EncryptPassword("")` returns `""` — the empty string *is* the stored form of no password, which is the test `Server.SaveSecurity` and the blank-password warning both make.

`DataphorServiceHost.Start(ServerConfiguration)` (src/engine/Server.Hosting/DataphorServiceHost.cs) constructs the `Server`, applies the configuration to it, applies `LoggingEnabled`, starts it, and then writes the two start-up warnings before the endpoints open.

# What to build

**A one-shot administrator password on `Server`.** A public method, not a property — the value must never be readable back off a running server, and the semantics are one-shot rather than a setting:

```csharp
// On Alphora.Dataphor.DAE.Server.Server
public void SupplyAdministratorPassword(string password)
```

- Refuses unless the server is stopped (`CheckState(ServerState.Stopped)`), as `CatalogStoreClassName` and `InstanceDirectory` do.
- A null or empty `password` is the same as never having called it, so that a caller handing on "whatever the operator typed" needs no branch of its own.
- Called twice, the last call wins.
- It is on `Server` and not on `Engine` deliberately: `Engine.IsEngine` is true and `Server.IsEngine` is false, so "a server that is not an in-process engine" is exactly the set of objects that have this method. A client's catalog-cache engine has no store, creates no `Admin` row anybody can log in as, and gains nothing from the capability.

**Applied where the catalog is created.** In `Server.InternalRegisterCoreSystemObjects`, after `base.InternalRegisterCoreSystemObjects()` and in the same first-run transaction `RegisterCoreSystemObjects` opened, when a password is held:

```csharp
catalogSession.SetUserPassword(Engine.AdminUserID, Schema.SecurityUtility.EncryptPassword(password));
```

Through `SetUserPassword` rather than by assigning `_adminUser.Password` directly, so that the cached account object and the store row move together and this takes the same path `SetPassword` takes — which is what keeps a later change to how passwords are stored (`security-password-storage-design`) a change in one place. Clear the held value as soon as it is applied, so the plaintext does not sit on a server object for the life of the process.

**A password that could not be applied is reported, not swallowed.** If `Start` finishes with the value still held, this start did not create a catalog — the instance already existed — and the password was not applied. Report it and clear it: override `Server.InternalStarted` (src/engine/DAE/Server/Engine.cs:699, which `Server` does not override today and which runs after the state reaches `Started`), log one `LogEntryType.Warning` saying that an administrator password was supplied, that this instance already has a catalog so it was not applied, and that `dataphor server set-admin-password` is how to change the password of an instance that already exists. Expose the message as `Server.AdministratorPasswordNotAppliedWarning` — null when there was none — for the same reason `DataphorServiceHost.UnsetAdministratorPasswordWarning` exists: this suite runs its servers with logging off, so there is no log for a test to read.

**A supplied password never changes an existing administrator password.** That is the whole point of applying it only on first run. An operator who means to change one uses the command that says so.

**The host passes it through.** `DataphorServiceHost.SupplyAdministratorPassword(string password)`, guarded by `CheckInactive()` as the other host properties are, holding the value until `Start(ServerConfiguration)` hands it to the server it builds — beside `_server.LoggingEnabled = _loggingEnabled`, before `_server.Start()` — and clearing its own copy there. Do **not** add it to `IDataphorServiceHost`: that interface is a public seam a host application implements, and nothing in this chain needs the member through the interface (`ServerConnection` only calls `Start`).

**Never on `ServerConfiguration`.** `ServerConfiguration` is serialized to `%ProgramData%\Alphora\Dataphor\4\ServerConfigurations.config`, which is a world-readable file and a compatibility surface; a password attribute there would trade one weak default for a worse one. That is the reason this is a host-and-server property rather than an instance setting, and it is the same reason `ConnectionIdleTimeInSeconds` is one — say so in a `NOTE:` at the new member, because it is the first thing a later reader will want to "fix".

# Edge cases & interactions

| Case | What must happen | How it is verified |
|---|---|---|
| Nobody supplies a password | Byte-for-byte today's behaviour: `Admin` created with `String.Empty`, blank-password login works, the hosted instance warns | The existing `AdministratorPasswordWarningTest` still passes unchanged |
| A password is supplied on a first run | The account is created with it; a login with that password succeeds, a login with the empty password fails, and no blank-password warning is written | New fixture, case one |
| A password is supplied on a start that is not a first run | Nothing is applied, the stored password is untouched, and one warning says so | New fixture, case two |
| The instance list has an entry but the catalog does not exist, or has no entry but the catalog does | The two conditions are allowed to disagree: only the engine decides "first run", from an empty catalog store. The caller's guess at newness never overrides it | By construction - the apply site is inside the first-run-only method - plus case two |
| `String.Empty` or null supplied | Treated as nothing supplied; no warning, no application. An explicit "no password" and silence are the same thing to the server | New fixture asserts the empty-string arm writes no not-applied warning |
| Supplied to an in-process engine | Cannot happen: the method is on `Server`, and `Engine` does not have it | By the type |
| Supplied twice before `Start` | Last call wins, documented on the method | By inspection |
| Called on a started server | `ServerException` for the wrong server state, as every other start-up property gives | By the `CheckState` call |
| The first-run transaction rolls back | The password goes with the catalog: `SetUserPassword` runs inside `RegisterCoreSystemObjects`'s transaction, which is rolled back as a whole on failure, and the held value has not been cleared yet only if the clear is placed after the call - place the clear immediately after `SetUserPassword` returns and accept that a rolled-back first run then reports neither applied nor not-applied, because the server did not start at all | By inspection |
| The plaintext in memory | Held on the host from the call until `Start`, and on the server from `Start` until the first-run transaction; cleared at both. Never logged, never echoed, never put in an exception message, and never in the not-applied warning | By inspection, and by reading the new warning's text |
| A catalog rebuild script | Unaffected. `Server.SaveSecurity` already emits `SetEncryptedPassword` for `Admin` when the stored value is not the empty string, so an instance created with a password carries it into its rebuild script exactly as one that was given a password later does | By inspection of src/engine/Server/Server/Server.cs:413 |
| `security-password-storage-design` | That ticket replaces `EncryptPassword` with a hash and depends on `HashPassword("")` staying `""`. This ticket adds exactly one new caller of `EncryptPassword`, on the same path `SetPassword` uses, so it is one more line for that design to move and nothing it has to rethink. Do not invent a different storage form here | By using `SetUserPassword` |

# Tests

One new fixture, `tests/DAE.Server.Tests/AdministratorPasswordOnFirstRunTest.cs`, built the way `AdministratorPasswordWarningTest` is built — `HostedInstance.NewHost()` and `HostedInstance.Configuration(...)` over a directory from `TestEnvironment.NewDirectory`, ports from `HostedInstance.ReserveLoopbackPorts`, two starts over one instance directory, and not `[Parallelizable]` because each case starts a server.

- **A new instance created with an administrator password has it, and has no blank-password warning.** Supply a password, start, assert `UnsetAdministratorPasswordWarning` is null, connect as `Admin` with that password and run something trivial, and assert that a connect as `Admin` with the empty password is refused. Then stop, start the same directory again supplying nothing, and assert it is still silent — which is what proves the password reached the catalog store rather than only the cached account object.
- **A password supplied to a start that is not a first run is not applied and is reported.** Create the instance with no password, stop, start again supplying one, assert `AdministratorPasswordNotAppliedWarning` is not null and that a login as `Admin` with the empty password still succeeds — the existing password must be untouched.

Assert behaviour, not prose: the warning's wording, its level and where it is written from are read rather than asserted, as `AdministratorPasswordWarningTest` records.

**Do not change `AdministratorPasswordWarningTest`.** It is the record of the behaviour this ticket must not disturb; it should pass untouched.

# Documentation

One migration-note entry, in the same commit, on `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` (1,856 words of the 4,000-word cap on 2026-12-17, so there is room). It is a change a custom host application can notice — a new public member on `Server` and on `DataphorServiceHost` — and a change a deployment can notice, in that an instance can now be created with an administrator password. `Look for` has no literal an existing application would contain; use the `nothing literal - <how to tell instead>` form, naming a host application that creates instances for a person. Read `tools/docs-migration-notes/README.md` first and run `python tools/docs-migration-notes/check_notes.py` after.

No user's-guide page yet: `security-admin-password-cli` amends `docs/users-guide/security-posture.md` and `docs/users-guide/command-line-tools.md` when there is a command for an operator to run, and `security-admin-default` finishes the set.

# Source hygiene

`src/engine/Server/Server/Server.cs`, `Engine.cs` and `DataphorServiceHost.cs` are tab-indented with CRLF line endings; `DataphorServiceHost.cs` carries a UTF-8 byte-order mark. Preserve each file's state and reformat nothing you are not changing.

# Validation

`dotnet build Dataphor.slnx`, then the targeted tests only — the new fixture and the one it must not disturb:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=AdministratorPasswordOnFirstRunTest|Name=AdministratorPasswordWarningTest" --logger "console;verbosity=normal"
```

Name the filter in the handoff. No part commands and no whole test project: the wider run belongs to review.

# TODO

- Add `Server.SupplyAdministratorPassword(string)`, stopped-state-guarded, null-or-empty tolerant, with the `NOTE:` saying why this is not a `ServerConfiguration` setting.
- Apply it in `Server.InternalRegisterCoreSystemObjects` through `catalogSession.SetUserPassword` with `Schema.SecurityUtility.EncryptPassword`, and clear the held value there.
- Override `Server.InternalStarted` to report and clear a password that was still held, and expose `Server.AdministratorPasswordNotAppliedWarning`.
- Add `DataphorServiceHost.SupplyAdministratorPassword(string)`, applied to the server in `Start(ServerConfiguration)` beside `LoggingEnabled` and cleared there. Leave `IDataphorServiceHost` alone.
- Write `tests/DAE.Server.Tests/AdministratorPasswordOnFirstRunTest.cs` with the two cases above.
- Add the migration-note entry and run `python tools/docs-migration-notes/check_notes.py`.
- Build, run the two fixtures, and hand off to review naming the filter used and anything left for the two tickets downstream.
