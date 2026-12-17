description: A stored operator that grants or revokes rights works when it is first created but fails every time it is called after the server restarts. The fix is ready, but it changes two documented behaviours of D4, so it needs the owner's approval before it lands.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Language.D4/D4Emitter.cs, tests/DAE.Server.Tests/GrantInOperatorReloadTest.cs, docs/migration-notes/d4-language.md
repro: verified
----
**Blocked on:** an owner decision about a change to D4 semantics, which the project rules say needs a ticket that approves it explicitly. **Unblocked by** accepting option A below (recommended), or choosing B. After that the fix is pull request #107 (GitHub issue #106), which an outside contributor has written but still marks as a draft. Once it is accepted, it needs a review against the current `modernization` branch and then a merge. Nothing here is for the runner to implement.

## What goes wrong

An operator whose body holds `grant`, `revoke` or `revert` on a catalog object can be called in the same server run that created it. After a restart, its first call fails:

```
Errors occurred while attempting to deserialize catalog object id (n).
  caused by: Object id (m) cannot be loaded because there is already an object being loaded on this process.
```

`n` is the operator and `m` is the object it grants on. An application that registers its libraries in one run and grants rights in a later one, such as a deployment script run after a service restart, cannot grant at all. The code is the same in 3.1, so this was inherited rather than introduced by the port.

## Cause

When the server loads an operator from the catalog store, it first loads the objects the operator recorded as dependencies. While loading, it refuses to load anything else (error 113243, `ServerCatalogDeviceSession.ResolveCatalogObject`). `Compiler.CompileSecurityStatement` resolves the grant's target but never records it as a dependency, so the target is not loaded first, and resolving it during the load hits that refusal.

There is a second problem at the same site, and it only shows once the first is fixed. A loaded operator has no source text, so the server rebuilds its body from the compiled nodes. `CompileSecurityStatement` returns its calls to the right-granting operators without wrapping them as statements, so `Script`, `dataphor catalog verify` and catalog export fail on that operator with `Unknown statement class "CallExpression"`.

## The fix in pull request #107 (two commits)

- The target is resolved as before and then recorded with `plan.AttachDependency`. That call does nothing outside the creation of an object, so a `grant` at the top level of a script is unchanged.
- Each right call is wrapped in an `ExpressionStatementNode`, the way `CompileExpressionStatement` wraps a call. A loaded operator therefore emits valid D4: calls to `System.GrantRightTo…`, `RevokeRightFrom…` and `RevertRightFor…` rather than the original `grant` text.
- Four tests in a new `GrantInOperatorReloadTest`, and one row in `docs/migration-notes/d4-language.md`.

## The decision

Recording the target as a dependency also applies the rules that every other dependency of an operator body already follows. For an operator that grants, that changes two behaviours an application could notice:

1. **The target can no longer be dropped while such an operator exists.** Until now the drop succeeded and left an operator that no longer compiled. A test in the pull request measures this.
2. **The library-requirement check applies.** If an operator grants on an object from a library that its own library does not require, registration now fails with `NonRequiredLibraryDependency`, the same error a query naming that object in the body already gives. This is read from the code, not measured. The reporter's own application, with 55 `grant` statements across 14 libraries, registered without hitting it.

**Option A (recommended): accept both changes, as pull request #107 does.** They make a grant's target behave like every other object an operator body names. The migration-notes row tells an application what to look for. This is reversible by a later change to one helper method.

**Option B: record the dependency only for load order**, by adding it to the object being created without `AttachDependency`'s checks. The load failure is fixed, and drops and library requirements behave as before. Rejected by the reporter, and not recommended here: an operator could then depend on a library its own library does not require, and dropping the target would still leave an operator that cannot compile.

**Doing nothing:** an operator that grants keeps working only within the server run that created it.
