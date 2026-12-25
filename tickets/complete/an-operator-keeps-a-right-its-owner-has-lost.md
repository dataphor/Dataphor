description: When a user loses permission to read a table, operators they wrote earlier can still read it for anyone who calls them. The user's guide now says so, and a test holds the server to it.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security.md, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/OperatorOwnerLosesRightTest.cs
----
Decided by the project's owner, 2026-12-24: option A, "Keep today's behaviour, the same as 3.1, and correct the user's guide to say so." No note was given.

# An operator keeps a right its owner has lost

## What changed

- `docs/users-guide/security.md`, "Determination of Rights": the paragraph that said a change of rights forces a recompile of views and operators is replaced. The guide now says that operators already created go on working, for their owner too; that text an operator runs with `Evaluate` or `Execute` is the exception; that a query on a view can be refused in this release; and what an administrator can do to stop an object being used.
- `Compiler.RecompileOperator`: an accepted-tradeoff `NOTE:` where rights checks are turned off, recording that checking the owner's rights there was declined. It covers `RecompileAggregateOperator` as well.
- `tests/DAE.Server.Tests/OperatorOwnerLosesRightTest.cs`: one test, added in review, that holds the decided behaviour.

No behaviour changed, so there is no migration note.

## Filed by the implement stage

- `bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right` (fix): once its owner has lost the right, a query on a view is refused every second time the same text is run. The fix replaces the guide's sentence about views.
- `an-owners-right-to-their-own-object-cannot-be-taken-away` (blocked): both guides say an explicit revoke binds an object's owner, and the server ignores it, as 3.1 did.
- A line in `bug-an-operator-is-recompiled-with-its-callers-names` (fix): the recompile that a rights change causes may have no purpose now.

## Review findings

The review read the diff of `ticket(implement): an-operator-keeps-a-right-its-owner-has-lost`, both recompile methods, `Plan.CheckRight`, `Plan.HasRight`, `DerivedTableVarNode`, the operator call node, and the other documents that describe rights and ownership.

**Found and fixed here**

- **The guide's new statement was too broad.** It said every operator goes on working. An operator that runs D4 text with `Evaluate` or `Execute` does not: that text is checked against the rights of the user who called the operator, each time it runs. After the revoke the owner was refused through both. A caller who had never had the right was refused through `Evaluate` even before the revoke. The guide now states the exception.
- **Only a comment guarded the owner's decision.** `OperatorOwnerLosesRightTest` now covers another user's call, the owner's call and the `Evaluate` exception. It was also run against a copy of the engine with the rights check turned on in `RecompileOperator`, where it failed at the first call after the revoke.

**Checked and found right**

- The behaviour was measured for more kinds of operator than the implement stage had covered: one that reads the table, one that reads it through a view, one that inserts into it, and one that calls an aggregate operator reading it. All four worked for the owner and for another user before the revoke, after it, and after a restart inside an application transaction, while the owner was refused the table itself where that was checked.
- `SetObjectOwner` accepts the value of the `Name` column of `Operators`, as the guide says.
- The `NOTE:` is accurate: both recompile methods turn the checks off the same way. Line endings are unchanged in both edited files.
- No other page under `docs/` promises that losing a right stops an object. The two that put the ownership rule in the wrong order are in the blocked ticket.

**Tickets**

- None filed. Two lines were added to `bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right`: where its test belongs, and that giving a view to an owner without the right should be refused in the same way (read in the code, not measured).

**Tripwires**

- None new. The `NOTE:` in `RecompileOperator` already carries the condition for looking at this decision again.

**Not applicable**

- Performance, resource cleanup, error handling and type safety: the only engine change is a comment.

## What was run

`dotnet build Dataphor.slnx` (Debug): 0 errors. Then `tests/DAE.Server.Tests`, one ring wider than the implement stage, as three filtered runs, all with exit code 0:

- `OperatorOwnerLosesRightTest`, `GrantInOperatorReloadTest`, `SystemRightRegistrationTest`, `LibraryUpgradeOwnerTest`, `PreparedPlanRecompileTest`: 10 passed.
- `StateScriptRoundTripTest`, `CatalogRollbackSnapshotTest`: 105 passed. These script and roll back rights and owners.
- Coverage scripts, with one case of another fixture that is also named `Security`: `Security`, `SecurityLibrary`, `AggregateOperatorRecompile`, `AggregateOperators`, `OperatorSourceText`, `OperatorText`, `Operators`, `Views`, `ViewDependencies`, `SystemCatalogOperators`: 10 passed and 1 skipped (`ViewDependencies`, a known failure recorded in the coverage manifest under `test-pre-3-1-scripts-policy`).

The documentation size, link, D4 class name and quoted-source checks and the path-hygiene check reported no errors.
