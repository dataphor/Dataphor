description: Two of the permissions the database engine checks are never actually created, and an unknown permission counts as granted, so every ordinary account can make the server open a network connection to any address it likes — and no administrator can take that away. Create the two missing permissions, keep them granted to everyone so nothing an application does today breaks, and add a test that catches the next one that goes missing.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, src/engine/DAE/Schema/Security.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, src/engine/DAE/Server/Engine.cs, tests/DAE.Server.Tests/InProcessTestFixture.cs, docs/users-guide/security.md, docs/migration-notes/d4-transactions.md, docs/modernization-plan.md
repro: verified
difficulty: medium
----
## The defect, and the one site that fixes it

Dataphor protects an operation with a *right*: a named permission the compiler checks before it will compile the statement. `Schema.RightNames` (`src/engine/DAE/Schema/Security.cs`, lines 174-190) declares sixteen rights for operations that belong to no particular catalog object. `Server.InternalRegisterCoreSystemObjects` (`src/engine/Server/Server/Server.cs`, lines 769-812) creates fourteen of them. The two it omits are:

- **`System.CreateServer`**, checked for the `create server` statement — the statement that defines a *server link*, a catalog object naming another Dataphor server that this server will connect to over the network. Checked at `src/engine/DAE/Compiling/Compiler.cs:9353` and `src/engine/DAE/Runtime.Instructions/DDLNodes.cs:879`.
- **`System.CreateRight`**, checked for the `create right` statement. Checked at `src/engine/DAE/Compiling/Compiler.cs:10005`.

A right that is not in the catalog is not refused — it is *granted*. `CatalogStore.UserHasRight` (`src/engine/DAE/Device.Catalog/CatalogStore.cs`, lines 1438-1448) returns granted for a right it cannot find, deliberately: the comment at the site says that objects living only in the server's own internal cache (constraint check tables, and in some configurations application-transaction and session tables) have rights nothing ever created, and refusing those would make ordinary queries fail. So both statements are protected by nothing, and no right assignment can close them — there is no right object to revoke.

The consequence that matters is the first one: **any ordinary account can make the server open an outbound TCP connection to a host and port of its own choosing**, and an administrator has no way to stop it. That is a server-side request forgery surface in a system that holds medical data behind a server that is presumably allowed to reach more of the network than its clients are.

**The fix is at one site:** the registration block in `Server.InternalRegisterCoreSystemObjects`. Two `InsertRight` lines and two `GrantRightToRole` lines, plus the guard test that makes the omission impossible to repeat.

## Reproduced again on 2026-12-02, against this tree

`dotnet build Dataphor.slnx` (0 errors), then `artifacts/bin/Dataphor.Cli/debug/dataphor.exe d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, with `DATAPHOR_INSTANCE_DIRECTORY` and `--instance-directory` on a temporary folder. Three measurements:

**The two rights are absent from a new catalog.** `select Rights where Catalog_Object_ID < 0 order by { Name };` returns **exactly 14 rows** — the fourteen the registration block inserts. `System.CreateServer` and `System.CreateRight` are not among them. (`Catalog_Object_ID < 0` is the clean discriminator: a system right is inserted with no catalog object and stores -1, while every object right carries its object's id. On a bare server the whole `Rights` table is otherwise thousands of object rights of the form `System.Abs0000000643Execute`.)

**An ordinary account can run both statements.** After `CreateUser('TestUser', 'Test User', 'pw')`, both of these succeeded through `ExecuteAs(…, 'TestUser', 'pw')`:

```d4
create right TestOwnRight;
create server OutboundProbe tags { HostName = '127.0.0.1', InstanceName = 'NoSuchInstance', UseSessionInfo = 'true' };
```

`Rights` then holds `TestOwnRight` owned by `TestUser`, and `ServerLinks` holds `General.OutboundProbe`. The prior run additionally drove the link: `EvaluateOn('OutboundProbe', 'select 1')` failed with *TCP error code 10061* against `net.tcp://127.0.0.1:8060/…`, i.e. the account did not merely create a catalog object, it made the server attempt a connection to an address it chose. `EvaluateOn` and `ExecuteOn` are themselves granted to role `User`, so no second permission was needed.

**The recommended fix shape was validated by hand before being asked for.** On a fresh catalog, as `Admin`:

```d4
create right System.CreateServer;
create right System.CreateRight;
GrantRightToRole('System.CreateServer', 'System.User');
GrantRightToRole('System.CreateRight', 'System.User');
```

The same `TestUser` then still succeeded at both statements — **behaviour preserved**. After `RevokeRightFromRole('System.CreateServer', 'System.User')`, the same `create server` was refused with *User "TestUser" does not have access to right "System.CreateServer"* (`ServerException` code **106157**). That is the whole of what is missing today: the surface becomes visible in `Rights` and revocable per account or per role, and nothing an application does today changes.

## The decision, already taken

**Create both rights and grant both to role `User`.** The gardener settled this on 2026-12-02 and the reason is the project's standing rule: what an existing application sees does not change without an explicit decision. Granting to `_userRole` (the role `CreateUser` puts every account into) changes nothing an application does today, while making both rights revocable for any site that wants them closed.

Do **not** tighten the default to "granted to nobody" here. That is a deliberate behaviour change and the owner's call; it is filed as `backlog/NEXT/debt-tighten-create-server-and-create-right-defaults`.

## A fact the fix cannot close, and must therefore document

`RegisterCoreSystemObjects` runs **only on a first-time start for a given catalog store** — `Engine.InternalInitializeCatalog` is reached through `Server.InternalInitializeCatalog`, which calls it when `_firstRun` is true and otherwise calls `ResolveCoreSystemObjects`, and that method resolves the admin user, the `User` role and the two devices and touches rights not at all (`src/engine/Server/Server/Server.cs:842-876`). So **a catalog created before this change never gains the two rights**, and both statements stay unprotected there. An administrator closes it by hand with the two `create right` statements above, which is exactly what `docs/users-guide/security.md` already documents as a workaround.

Teaching the engine to insert missing system rights into an existing catalog at startup is a different change — a catalog write on every start, and a behaviour change for a running deployment — and is out of scope. Say the fact in the migration note and in the user's guide, and leave a `NOTE:` at the registration site so the next person adding a system right knows that their new right reaches new catalogs only.

## The class behind it — the part that should outlive the ticket

Two of sixteen constants were missed and nothing in the build or the suite could notice; the same mistake is available to anyone adding a seventeenth. The guard is a test that holds the two lists against each other, with the engine's own constants read by reflection so it is a guard and not a second hand-written list.

Design, measured against the probe above:

- A new fixture in `tests/DAE.Server.Tests` deriving `InProcessTestFixture` with no libraries — a bare server, nothing registered, so nothing but the registration block has created a right with no catalog object.
- Read the system rights with `select Rights where Catalog_Object_ID < 0 over { Name }`, through `Process.OpenCursor` as `ReferenceSignatureGoldenTest.Rows` does (`tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs:712`).
- Read the expected names by reflection over `typeof(Alphora.Dataphor.DAE.Schema.RightNames)`: the literal string fields whose **value** begins with `System.` are the system rights; the object-right suffixes in the same class are bare words (`Alter`, `Drop`, `Execute`, …) and are excluded by that rule. Say in a comment that the rule is on the value, not the declaration order, and that a future system right outside the `System` namespace would escape it.
- Assert **set equality** in both directions, with the missing and the extra names in the message. Measured: 14 names today, 16 after the fix.

A second case pins the decision this ticket takes — that the two new rights are *granted* and *revocable* rather than merely present. One test: create an account, have it run `create server` and `create right` successfully, revoke `System.CreateServer` from role `System.User`, and assert the same account is now refused with code 106157 (`InProcessTestFixture.FindError`).

**Gotcha for that second case.** `CreateUser` adds the account to the `User` role in the current transaction; a nested `ExecuteAs` opens a session of its own, which authenticates as the account but cannot see an uncommitted role membership, so it is refused the rights the role grants. This is why `tests/DAE.Server.Tests/coverage-manifest.json:101` runs the `ServerLink` script batch by batch. Submit the `CreateUser` and the `ExecuteAs` as separate statements (separate `ExecuteScript` calls on the fixture's process, which wraps each in its own implicit transaction) or the case fails for the wrong reason.

**Also record a verdict, either way, on whether `CheckRight` should complain** about a right the compiler checks and the catalog does not contain. The store's comment names the three kinds of internal-cache object that make a blanket refusal impossible, so this is only available if the two cases can be told apart at the call site. Do not change `UserHasRight`'s behaviour without measuring what starts refusing — a verdict in the handoff saying it was considered and why it was or was not done is a complete answer.

Both instances found so far are the evidence for the guard. File nothing further for them.

## Documentation owed

**`docs/users-guide/security.md`.** Add `System.CreateServer` and `System.CreateRight` to the system-rights list (the block ending at `System.HostImplementation`, around line 67), each with one line saying which statement it protects — `create server`, which defines a server link, and `create right`. Then **replace** the `#### Rights the server checks but never creates` section (line 71 and the paragraphs under it, including the *Creating the right changes behaviour* caution). The replacement says: both rights are created on a new catalog and granted to `System.User`, so every account has them as before; a site that exposes its server to untrusted accounts should revoke them (`RevokeRightFromRole('System.CreateServer', 'System.User')`, and the same for `System.CreateRight`), and `System.CreateServer` is the one that reaches the network; and a catalog created before this release does not have the two rights at all — `create right System.CreateServer;` and `create right System.CreateRight;` run once as an administrator create them, after which they behave like any other right. This page is not word-capped.

**`docs/migration-notes/d4-transactions.md`** — the page that owns rights and ownership (2,954 of its 4,000 words as measured on 2026-12-02, so there is room). One `done` row: the two rights now exist on a new catalog and are granted to `System.User`, so no statement that works today fails; what is new is that an administrator can revoke them, and that a catalog created before this release does not have them and must create them by hand. `Look for` names `create server`, `create right`, `System.CreateServer`, `System.CreateRight`. `What to do`: nothing, unless the site wants the statements closed — then revoke, after working out which accounts need them. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.

**`docs/modernization-plan.md`** — the WS11 finding bullet at line 750 states this defect as open and points at `tickets/fix/system-rights-the-catalog-never-creates.md`. Rewrite it to record what landed: the two rights created and granted to `System.User`, the guard test, and the existing-catalog gap with its hand statement.

## TODO

- Write the guard test first, on a bare `InProcessTestFixture`, and watch it fail naming `System.CreateServer` and `System.CreateRight`.
- Add the two `InsertRight` lines and the two `GrantRightToRole(…, _userRole.ID)` lines to `Server.InternalRegisterCoreSystemObjects`, beside the other fourteen, keeping the file's tabs and line endings.
- Add a `NOTE:` at that site saying rights added there reach catalogs created by this build only, because `RegisterCoreSystemObjects` runs on a first-time start.
- Add the behaviour case: an ordinary account still runs both statements, and is refused `create server` with code 106157 once `System.CreateServer` is revoked from role `System.User`. Keep the `CreateUser` and the `ExecuteAs` in separate statements.
- Record a verdict in the handoff on whether `CheckRight` can tell a missing-by-mistake right from an internal-cache right, and what was done about it.
- Replace the *Rights the server checks but never creates* section of `docs/users-guide/security.md` and add the two rights to its system-rights list.
- Add the migration-notes row to `docs/migration-notes/d4-transactions.md`, then run `check_notes.py` and `check_size.py`.
- Update the WS11 finding bullet in `docs/modernization-plan.md` (line 750) to record the fix.
- Build (`dotnet build Dataphor.slnx`), then run the new fixture and the neighbouring tests, naming the filters in the handoff: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~<new fixture>|FullyQualifiedName~ServerLinkConnectionTest|FullyQualifiedName~ServerLinkUserRollbackTest|Name=ServerLink|Name=Security|Name=SecurityLibrary"`. `ServerLink.d4` is the one coverage script that creates server links; its `create server` statements all run as the script's own `Admin` session and its `ExecuteAs` blocks only call `EvaluateOn`, so it should be unaffected — say so, or say what broke.
- Say in the handoff that the compatible option was taken, and why.
