description: Defining a link to another database server, and defining a new permission, are open to every account by default; consider closing them so that only administrators and the accounts explicitly given the permission can do either.
architecture: docs/modernization-plan.md#ws11-security
prereq: system-rights-the-catalog-never-creates
files: src/engine/Server/Server/Server.cs, docs/users-guide/security.md, docs/migration-notes/d4-transactions.md
severity: edge-case
likelihood: unusual
tradeoffs: Closing either one is a behaviour change with no warning: an application that defines a server link or a permission of its own under an ordinary account stops working the day the change ships, and the project's rule is that what an existing application sees does not change without the owner saying so — which is why this is a decision and not a fix.
----
## What this is about

Two of the operations a Dataphor server protects with a named permission — defining a *server link* (a catalog object naming another Dataphor server this server will connect to over the network) and defining a new permission — are available to every account that exists. That is not an accident of this ticket: `system-rights-the-catalog-never-creates` deliberately keeps it that way, because until it landed the two permissions did not exist at all and *everything* was allowed, and creating them while taking them away from ordinary accounts would have broken applications with no warning.

So after that ticket, both permissions exist, are visible in the `Rights` table, and are granted to the role every account belongs to. A site that wants either one closed revokes it:

```d4
RevokeRightFromRole('System.CreateServer', 'System.User');
RevokeRightFromRole('System.CreateRight', 'System.User');
```

The question here is whether the **shipped default** should be the other way round — created and granted to nobody, which is how every other administrative permission in the engine is shipped (`System.CreateUser`, `System.AlterUser`, `System.DropUser`, `System.MaintainUserSessions`, `System.HostImplementation`: each is created and granted to no role, so only `Admin`, `System` and the permission's owner hold it).

## Why it is worth asking

`System.CreateServer` is the one that reaches outside the machine. An account that can define a server link can make the server open an outbound TCP connection to a host and port of the account's choosing, and then drive it with `EvaluateOn` or `ExecuteOn` — both of which are themselves granted to every account. In a deployment where the server is allowed to reach more of the network than its clients are, that is a request-forgery surface that the shipped default leaves open.

`System.CreateRight` is milder: defining a permission adds a row to the catalog in the account's own library and reaches nothing outside the server. The two need not be decided the same way — closing `System.CreateServer` and leaving `System.CreateRight` open is a coherent answer.

## What makes it a decision rather than a fix

Defining permissions at run time is something the user's guide invites an application to do, so an application that runs either statement under an ordinary account exists in principle, and the project's compatibility rule is that an existing application's behaviour does not change without an explicit decision. A maintainer may reasonably say: the revoke statements are documented, a site that cares runs them, and the shipped default stays permissive.

If the default is tightened, what is owed is small — the two `GrantRightToRole` lines come out of `Server.InternalRegisterCoreSystemObjects`, the user's guide sections change, and a migration-notes entry whose `Look for` cell names `create server` and `create right` tells an application author what to grant and to whom. Note that, as with the parent ticket, the change reaches only catalogs created by that build: `RegisterCoreSystemObjects` runs on a first-time start, so an existing catalog keeps whatever grants it already has either way.
