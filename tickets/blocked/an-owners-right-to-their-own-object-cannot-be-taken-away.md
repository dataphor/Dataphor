description: The user's guide says an administrator can take away someone's right to use an object they own. The server accepts the instruction and ignores it.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Device.Catalog/CatalogStore.cs, docs/users-guide/security.md, docs/developers-guide/enforcing-security.md
needs: decision
question: When an administrator revokes a user's right to an object that user owns, should the server refuse the user?
options:
  - A: Keep today's behaviour, the same as 3.1, and correct both guides to say an owner always has every right. → implement
  - B: Honour the revoke, so an owner can be refused the use of their own object, as the guides say. → plan
recommend: A — it changes nothing for existing applications, and giving the object another owner already does what the revoke was meant to do.
if-nothing: Nothing changes; the guides go on promising a protection the server does not give.
reversible: yes — option A changes documentation only.
confidence: low — it is a security policy choice, and whether any site has such a revoke in place could not be checked.
checked: 2026-12-24
----
Blocked: the specification contradicts the server. Choosing A or B unblocks it.

# An explicit revoke does not bind an object's owner

## What happens

Measured 2026-12-24 with `dataphor d4 run --in-process`. User `u1` created the operator `ReadSecret()` and the view `SecretV`. After `revoke { Execute } on ReadSecret() from user "u1"` and `revoke { Select } on SecretV from user "u1"`, both run by `Admin`:

- `u1` could still use both.
- `UserHasRight('u1', 'General.SecretVSelect')` answered true, although the revokes were recorded in `UserRightAssignments`.
- After `SetObjectOwner('SecretV', 'Admin')`, with nothing else changed, `u1` was refused the view.

`CatalogStore.UserHasRight` answers yes as soon as it finds that the user owns the right, before it looks at any assignment. The same method is in the code at `418a5d45`, the commit this port started from, so this is not a regression.

## Why the specification does not settle it

"Determination of Rights" in `docs/users-guide/security.md` puts a user's explicit assignment first and ownership last, and says: "It is possible to revoke the rights for an object that a given user owns by using an explicit right assignment." `docs/developers-guide/enforcing-security.md` gives the steps in the same order. The server does the opposite.

## Option A: keep the behaviour, correct the guides

In both guides the ownership rule moves to the top of the list:

> If the user is the owner of the right, or of the catalog object the right is associated with, the right is granted, whatever has been assigned.

The two rules about assignments follow it unchanged. In the user's guide, the bullet quoted above becomes:

> A right cannot be taken away from the owner of the object. To do that, make another user the owner with `SetObjectOwner`.

## Option B: honour the revoke

The ownership test in `CatalogStore.UserHasRight` moves after the user's own assignments. What a design has to settle:

- Whether a revoke given to a role also binds an owner who is a member of it. The guides' order says it does.
- A catalog may hold revokes against owners that have never had an effect. They would start to take effect, which needs a migration note and a way to list them.
- Whether an owner can grant the right back to themselves, which would make the revoke advisory.
