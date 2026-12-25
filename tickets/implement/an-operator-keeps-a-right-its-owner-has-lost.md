description: When a user loses permission to read a table, operators they wrote earlier can still read it for anyone who calls them. Decide whether that should stop or be documented.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, docs/users-guide/security.md
needs: decision
question: When a user loses a right to a table, should the operators they already wrote stop being able to use that table?
options:
  - A: Keep today's behaviour, the same as 3.1, and correct the user's guide to say so. → implement
  - B: Check the owner's rights when an operator is compiled again, so the operator fails until the right is returned. → plan
recommend: A — existing applications may depend on it, and an owner can already drop the operator or refuse its use.
if-nothing: Nothing changes; the user's guide goes on suggesting a protection the server does not give.
reversible: yes — option A changes documentation only.
confidence: low — it is a security policy choice, and whether existing sites rely on either behaviour could not be checked.
checked: 2026-12-24
decision: A
decided: 2026-12-24
----
Blocked: the specification is contradictory. Choosing A or B unblocks it.

# An operator keeps a right its owner has lost

## What happens

Changing a user's or a role's rights marks every operator those users own, and the next call compiled to one compiles it again. The only thing that change of rights could alter is the result of a rights check, but the compile makes none: `Compiler.RecompileOperator` and `RecompileAggregateOperator` push a context meant for application-transaction copies (`PushATCreationContext`), and `Plan.CheckRight` does nothing inside it.

Measured 2026-12-24 with `dataphor d4 run --in-process`. User `u1` was granted `General.SecretTSelect` and created `ReadSecret()`, which returns `Count(SecretT)`. After `RevokeRightFromUser('General.SecretTSelect', 'u1')`:

- `Count(SecretT)` run as `u1` was refused: "User "u1" does not have access to right "General.SecretTSelect"."
- `ReadSecret()`, called by `Admin` with text not evaluated before, answered 1.

The same calls are in the code at `418a5d45`, the commit this port started from, so this is not a regression.

## Why the specification does not settle it

"Determination of Rights" in `docs/users-guide/security.md` says both of these:

- Rights are determined "when an object is created, not when it is accessed".
- "changes to the rights of objects referenced by views and operators forces a recompile of these objects. This update is handled automatically by the Dataphor Server."

The second reads as a promise that a lost right takes effect. For operators it does not. For views, `MarkUserOperatorsForRecompile` is the only marking the rights operators do, and it selects operators only; that was read in the code, not run.

## Option A: keep the behaviour, correct the guide

Proposed text to replace the paragraph that begins "Because rights determination is done at compile-time":

> A right that is taken away later does not affect the views and operators its holder has already created: they go on working for everyone who is allowed to use them. To stop that, drop the view or operator, or revoke the right to use it.

The recompile itself would stay. Whether it still has a purpose is a separate question.

## Option B: check rights on a recompile

An operator whose owner lost a right would fail for every caller, with an error naming the owner and the right, until the right is returned. What a design has to settle:

- An operator loaded from the catalog after a restart is compiled while the server treats every right as granted (`UserHasRight` returns true while loading), so the check would have to survive a restart to mean anything.
- Views would need the same treatment to match the guide.
- Sites that took rights away from a former developer's account would find that developer's operators failing. That needs a migration note.
