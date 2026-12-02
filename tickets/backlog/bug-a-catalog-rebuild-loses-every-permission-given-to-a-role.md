description: Permissions given to a group of accounts are lost when a database is rebuilt from its own scripts - the rebuilt database silently goes back to whatever permissions a new one is created with, so a restriction an administrator put in place disappears, and a permission an application depends on can disappear with it.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs, docs/users-guide/security.md, docs/users-guide/security-posture.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Nobody has reported it in the product's lifetime, the rebuild path is used rarely and by an administrator who could re-run the statements by hand, and a fix has to settle where the new statements belong in the replay order - so a maintainer may reasonably say the documented workaround (re-run the revokes after a rebuild) is enough for now.
----
## What goes wrong

A Dataphor server gives a *permission* either to one account or to a *role* - a named group of accounts. Roles are the mechanism the product documents for managing permissions: the user's guide's security chapter is written around them, and the role every account automatically belongs to is where the engine itself puts most of the permissions an ordinary account has.

The product's upgrade path is a rebuild rather than a migration: a deployment writes its server's state out as a script and runs that script against a new, empty server. The command is `dataphor catalog export --server-state`, and what it writes is whatever the engine's `ScriptServerState()` operator returns.

**That script carries no permission that was given to a role.** It carries each account, each account's device credentials, each account's role memberships, and each permission given directly to an *account* - and nothing at all about permissions given to roles, in either direction. So the rebuilt server has exactly the role permissions a brand new server is created with, and every grant and every revoke the deployment made against a role is gone, silently, with no error and nothing in the script to notice the absence of.

It breaks both ways:

- **A restriction disappears.** An administrator who took a permission away from a role to close something off gets it back, open, after a rebuild.
- **A permission an application needs disappears.** A deployment that gave its own role the permissions its application needs finds the application refused after a rebuild.

## How it was measured

2026-12-02, against a server started from these sources (`dataphor d4` and `dataphor catalog`, in-process, on a catalog the same build created).

Given a catalog where an administrator has taken the "define a link to another server" permission away from the role every account belongs to - the server's own permission table confirms it, with `IsGranted` false - the state script contains the account and the account's direct permission, and no statement about the role's at all:

```
// Users
CreateUserWithEncryptedPassword('U1', 'U One', '<stored form>');

// Device Users

// User Roles

// User Right Assignments
GrantRightToUser('System.CreateView', 'U1');
```

The same run with a role of the deployment's own, created in a library and given a permission: the library script carries `create role` for the role and the state script carries the account's membership of it, and neither carries the permission the role was given.

This is not the same thing as a server *restart*, which is fine: the permissions live in the catalog store and come back with it. `StoreRebuildWorkflowTest` already proves that, and it is part of why this has stayed invisible - that fixture stops and starts one server rather than exporting a script and replaying it into a new one.

## Why it matters more than it used to

[docs/users-guide/security.md](../../docs/users-guide/security.md) now tells an administrator to take two permissions away from the role every account belongs to - `System.CreateServer`, which lets an account make the server open a network connection to an address of the account's choosing, and `System.CreateRight` - because `system-rights-the-catalog-never-creates` created those two permissions and left them granted to everybody for compatibility. That revoke is now the only way to close either one, and it is exactly the kind of statement this defect drops. Both that page and [security-posture.md](../../docs/users-guide/security-posture.md) carry the warning and the workaround (re-run the revokes after a rebuild) until this lands; both lines come out when it does.

## What the one site is

`Server.SaveSecurity` in `src/engine/Server/Server/Server.cs`. It opens four cursors - accounts, device credentials, role memberships, and account permissions - and writes a statement per row of each. There is a fifth catalog table it does not read, `RoleRightAssignments`, with the same shape as the account one it does read (role, permission, granted or not), and the same pair of operators to replay it with (`GrantRightToRole` and `RevokeRightFromRole`). The asymmetry looks like an omission rather than a decision: nothing in the method, in the operator's reference page or in the user's guide says a role's permissions are deliberately left out.

Three things a fix has to settle, none of them obvious from the table alone:

- **Where the statements go in the replay order.** A role has to exist before a permission can be given to it, and a role of a deployment's own is created by the library script rather than by the state script - so the state script's role statements only work once a library's objects have been replayed. That is the order a rebuild already uses, but it is worth confirming rather than assuming.
- **Reverted assignments.** A permission assignment can also be *reverted* - put back to whatever the account or role inherits - and the account half of the method emits only granted and revoked. Whether a reverted assignment even appears as a row, and what statement reproduces it, has to be checked for both halves rather than copied from one to the other.
- **How a role is named in the statement.** A role of a deployment's own comes back from the catalog qualified with its library (`General.MyRole`); the engine's own roles are not. The account half already faces this for memberships and solves it one way; the new half should solve it the same way.

## What would close the class rather than the instance

A round-trip check, which the suite has nowhere today: take a server, make a representative set of security changes, write the state script out, replay it into a brand new server, and require the second server's security tables to match the first's. That is the check that would have caught this, and it catches the next thing the script forgets - a new kind of security state, or one whose statement stops reproducing it - without anyone having to think of it. `StoreRebuildWorkflowTest` is the fixture it belongs beside, and it is deliberately a different shape from that fixture's stop-and-start.

## One overlap worth knowing about

`65-security-password-storage-design` also reads `Server.SaveSecurity`, for a different reason: that ticket is about the *form* the passwords in the script are written in. The two do not interact - one changes what a value looks like, the other adds statements for a table the method never reads - but whichever lands second will be editing a method the other one moved, so it is worth a look at the other's diff first.
