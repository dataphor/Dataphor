description: When the person who wrote a view lost permission to use the table behind it, everyone's queries and changes through that view failed about every second time. They now keep working, and the person running the query always needs their own permission to use the storage device.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Plan.cs, tests/DAE.Server.Tests/OperatorOwnerLosesRightTest.cs, docs/users-guide/security.md, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: easy
----
# A reused query plan on a view now checks the same rights as a new one

The server keeps compiled plans in a cache that every user shares. Taking one out runs `PlanNode.BindToProcess` down the plan, which checks rights again for the user now running it. For a plan over a view, that check differed from a new plan's in two ways:

1. It checked the view owner's rights to the table under the view, which a new plan does not. If the owner had lost the right, every second run was refused.
2. It checked the view owner's right to the device, where a new plan checks the user running it. A user without the device's Read right was given data once somebody who had it had run the same text.

The rule on both paths is now: the caller's right to the view, nobody's right to the table under it, and the caller's right to the device.

## What changed

- `DerivedTableVarNode.BindToProcess` binds what is under the view inside `Plan.PushATCreationContext`, as `DetermineDataType` compiles it. `DetermineRights` for the view itself stays outside, so the caller's right to the view is checked on every call.
- `Plan.CheckSessionUserRight` is new and public. It checks a right for the user of the session, whatever context is pushed.
- `BaseTableVarNode.BindToProcess` checks the device through it, in a new private method `CheckSessionUserDeviceRights`. `CheckDeviceRights(Plan)` is unchanged, because it is a protected member an extension could call, and `SetDevice` still uses it. The comment on the new method says why the two differ. The two methods repeat the same conditions, so a change to one is owed to the other.
- `docs/users-guide/security.md`, "Determination of Rights": views behave as operators do, and a new paragraph says a query on a view needs the caller's own Read right on the device, and Write for a change.
- One migration note covers both halves, with its line in `pages.tsv`.

## Tests

Both are in `OperatorOwnerLosesRightTest`. Both failed before the engine change, the first with "read, run 2" and the second at its last assertion, and both pass now.

- `AViewKeepsTheRightItWasWrittenWith`: a read and a `delete` through the view work three times running after the owner loses both rights. Revoking the caller's own right to the view still refuses them, with the plan freshly cached by another user.
- `ACachedPlanOverAViewChecksTheCallersRightToTheDevice`: a user without the device's Read right is refused before and after somebody who has it runs the same text.

Run after a clean build, Debug, 31 passed and exit code 0:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OperatorOwnerLosesRightTest|FullyQualifiedName~HeldPlanStalenessTest|FullyQualifiedName~PreparedPlanRecompileTest|FullyQualifiedName~GrantInOperatorReloadTest|FullyQualifiedName~StoredObjectNamesTest|Name=Security|Name=SecurityLibrary|Name=Views"
```

The migration-notes, size, link and quoted-source checks pass.

## Not covered

- No test reaches the device's Write right on a reused plan; only Read is tested.
- `insert` and `update` through a view, a view over a view, and application transactions have no test here. The fix stage measured them failing before the change; this stage did not measure them again.
- No `Transaction.*` coverage script was run. The binding change also applies to views used inside an application transaction, so those are the scripts to add in review.

## Related, not to be changed here

- A user who may only read a table can change it through a view they create. That worked with any text the cache does not hold, and now works with repeated text too. The question is with the owner in `a-view-lets-its-author-change-a-table-they-may-only-read` in `blocked/`.
- `bug-a-view-reads-the-callers-session-table` in `backlog/` changes the same class, in the compile path.
