description: Two of the permissions the database engine checks are never actually created, and an unknown permission counts as granted, so every ordinary account can make the server open a network connection to any address it likes — and no administrator can take that away.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server/Server/Server.cs, src/engine/DAE/Schema/Security.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, docs/users-guide/security.md
repro: verified
difficulty: medium
----
## What is wrong

Dataphor protects an operation with a *right*: a named permission the compiler checks before it will compile the statement. The engine declares sixteen such names for operations that belong to no particular catalog object (`Schema.RightNames` in `src/engine/DAE/Schema/Security.cs`, lines 175-190), and a server creates fourteen of them when it builds a catalog (`Server.InternalRegisterCoreSystemObjects` in `src/engine/Server/Server/Server.cs`). The two it does not create are:

- `System.CreateServer`, which `Compiler.cs` and `DDLNodes.cs` check for the `create server` statement — the statement that defines a **server link**, a catalog object naming another Dataphor server that this server will connect to over the network.
- `System.CreateRight`, which `Compiler.cs` checks for the `create right` statement.

That omission would normally mean "nobody may do this". It means the opposite, because of a second, deliberate rule: `CatalogStore.UserHasRight` returns **granted** for a right it cannot find in the catalog. Its comment at the site says why — objects that live only in the server's own internal cache (constraint check tables, application-transaction and session tables) have rights nothing ever created, and refusing those would make ordinary queries fail. So a right that no catalog contains is granted to everyone, and these two statements are protected by nothing.

The consequence worth caring about is the first one. **Any ordinary account can make the server open an outbound TCP connection to a host and port of its own choosing**, and there is no right assignment that stops it, because there is no right object to revoke. In a system that holds medical data behind a server that is presumably allowed to reach more of the network than its clients are, that is a server-side request forgery surface. It also sits oddly beside the rest of the picture that `security-operator-rights-review` measured: the `System.Internet` network operators are open to every account too, but at least an administrator can see those grants and revoke them.

## How it was reproduced

Verified 2026-12-01 against a server started from this tree, through `dataphor d4 run --in-process` over a copy of the runtime layout's library folder, with `DATAPHOR_INSTANCE_DIRECTORY` and `--instance-directory` pointed at a temporary folder. An account was created with `CreateUser('TestUser', 'Test User', 'pw')`, which is the only way an ordinary account comes into existence, and each statement below was then run through `ExecuteAs(…, 'TestUser', 'pw')`.

- `create right TestOwnRight;` — **succeeded**. The right appears in `Rights` owned by `TestUser`.
- `create server OutboundProbe tags { HostName = '127.0.0.1', InstanceName = 'NoSuchInstance', UseSessionInfo = 'true' };` followed by `EvaluateOn('OutboundProbe', 'select 1')` — the `create server` **succeeded** and the `EvaluateOn` failed with `Could not connect to net.tcp://127.0.0.1:8060/listener/service … TCP error code 10061`. So the account did not merely create a catalog object: it drove the server into a connection attempt against an address it chose. `EvaluateOn` and `ExecuteOn` are themselves granted to role `User`, so no second permission was needed.
- For contrast, in the same catalog `PlatformExecute` is refused for the same account, naming the right (`System.Platform.PlatformExecute0000003304Execute`), which is what a right that *does* exist looks like.

**There is a workaround, also verified.** Creating the missing right by hand closes the hole: after `create right System.CreateServer;` run as `Admin`, the same `create server` as `TestUser` fails with *User "TestUser" does not have access to right "System.CreateServer"*. The right then behaves like any other — granted to its owner and to `Admin` and `System`, revocable, visible in `Rights` and in the Security library's forms. `docs/users-guide/security.md` records this under *Rights the server checks but never creates*, so an administrator has something to do today; that passage comes out when this lands.

## What the fix has to settle

The code change is small. Creating the two rights makes them enforceable, and then **who holds them is a default**:

- **Create them and grant both to role `User`** — the role every account joins. Nothing an application does today starts failing, and the surface becomes visible in `Rights` and revocable per account or per role, which is the whole of what is missing now. **This is the recommended default**: it is the only one of the two that preserves behaviour, and this project's rule is that D4 semantics for existing applications do not change without a ticket that says so explicitly. Take it unless something found while fixing says otherwise, and record in the handoff that it was taken.
- Create them and grant them to nobody, matching `System.CreateUser` and the rest of the administrative rights. Safer by default, but an application that creates a server link or a right as a non-owner account stops working with no warning — which is exactly the compatibility surface the rule above protects. Choosing this is a deliberate behaviour change and needs the owner's agreement, so route it to `blocked/` with the proposed wording rather than taking it in the handoff.

Either way, `docs/users-guide/security.md` needs its *Rights the server checks but never creates* passage replaced — including the caveat it now carries about what creating one of these rights by hand can break — and the system-rights list on that page needs `System.CreateServer` and `System.CreateRight` added to it. A migration-notes entry is owed only if the chosen default can make a statement that works today fail, so not for the recommended default; for the other, the `Look for` cell names `create server` and `create right`.

## The class behind it, which matters more than the two instances

Two of sixteen constants were missed, and nothing in the build or the test suite could notice. The same mistake is available to anyone who adds a seventeenth: declare the constant, check it in the compiler, forget the `InsertRight` line, and the new statement ships unprotected — and *looks* protected to every reader of `Security.cs`. So fix the class, not just the pair:

- **A test that holds the two lists against each other.** On a bare in-process server — no library, the way `ReferenceSignatureGoldenTest` works — read `Rights` and assert that every system-right constant in `Schema.RightNames` is there, and that nothing is there that is not a constant or an object's right. Reflection over the constants is what makes it a guard rather than a second hand-written list. This is the part that should outlive the ticket.
- Consider, and record a verdict on either way, whether `CheckRight` should be the thing that complains: a right the compiler checks and the catalog does not contain is either a bug or an internal-cache object, and the store's comment says the second case is why it cannot simply refuse. If the two cases can be told apart at the call site, the invariant can be enforced at run time as well as in a test. Do not change that store behaviour without measuring what refuses — the comment names three kinds of object that would start failing.

Both instances found so far are the evidence for the guard; file nothing further for them.

## TODO

- Re-run the reproduction above before changing anything, so the fix is measured against a failure this run saw rather than against this ticket's prose.
- Write the guard test first and watch it fail on the two names.
- Decide the default for each of the two rights (they need not be the same: `create right` only defines a permission in the account's own library, while `create server` reaches the network), state the choice and its reason in the handoff, and create the rights in `Server.InternalRegisterCoreSystemObjects` beside the other fourteen.
- Replace the *Rights the server checks but never creates* passage in `docs/users-guide/security.md` and add the two rights to the system-rights list on that page.
- Add a migration-notes entry if the chosen default can make a statement that works today fail.
- Build, then run the guard test, `tests/libraries/TestFramework.Coverage.Scripts/Documents/SecurityLibrary.d4` and the `ServerLink` coverage script, which is the one script that actually creates server links. Name the filters in the handoff.

## Gardener note (2026-12-02)

Take the first option: create both rights and grant them to role `User`. The owner's standing preference on this board is not to change what an existing application sees without an explicit decision (see `backlog/NEXT/bug-type-change-handler-never-runs-for-a-client`), and granting to `User` changes nothing an application does today while making both rights visible in `Rights` and revocable per account or per role - which closes the hole for any site that wants it closed. Write a `docs/migration-notes/` entry (with its `Look for:` line) saying the rights now exist and how an administrator revokes them, and say in `docs/users-guide/security.md` that a site exposing its server to untrusted accounts should revoke them. Tightening the default to "granted to nobody" is a separate decision for the owner; record it as a follow-up in `backlog/NEXT/` rather than doing it here.
