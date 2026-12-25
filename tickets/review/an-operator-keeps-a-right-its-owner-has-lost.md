description: When a user loses permission to read a table, operators they wrote earlier can still read it for anyone who calls them. The user's guide now says so.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security.md, src/engine/DAE/Compiling/Compiler.cs
----
Decided by the project's owner, 2026-12-24: option A, "Keep today's behaviour, the same as 3.1, and correct the user's guide to say so." No note was given.

# An operator keeps a right its owner has lost

## What changed

- `docs/users-guide/security.md`, "Determination of Rights": the paragraph that said a change of rights forces a recompile of views and operators is replaced by two. The first says that operators already created go on working, for their owner too. The second says what an administrator can do about it.
- `Compiler.RecompileOperator`: an accepted-tradeoff `NOTE:` where rights checks are turned off, recording that checking the owner's rights there was declined. It covers `RecompileAggregateOperator` as well.

No behaviour changed, so there is no migration note and no new test.

## Where the guide differs from the text proposed in the ticket

The proposed text was: "A right that is taken away later does not affect the views and operators its holder has already created: they go on working for everyone who is allowed to use them. To stop that, drop the view or operator, or revoke the right to use it." Running it showed two parts of that to be untrue.

- **Views do not simply go on working.** Once the owner has lost the right, a query on the view is refused every second time the same text is run. The guide says a query on such a view can be refused when it is run again. The defect is filed as `bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right`, whose fix replaces that sentence. It was not fixed here because the fix removes a rights check, and the option chosen was to keep today's behaviour.
- **Revoking the right to use an object does not stop its owner.** The guide therefore says to give the object another owner in that case.

## What was measured

With `dataphor d4 run --in-process` on the Debug build. `u1` could read `SecretT`, created the operator `ReadSecret()` and the view `SecretV` over it, and gave `u2` the use of both. `u1` then lost the right in one of four ways: `RevokeRightFromUser`, `RevertRightForUser`, `RevokeRightFromRole`, `RemoveUserFromRole`.

| After the loss | `u1` | `u2` | `Admin` |
|---|---|---|---|
| `SecretT` directly | refused | refused, as before | works |
| `ReadSecret()`, new or repeated text | works | works | works |
| `SecretV`, text not run before | works | works | works |
| `SecretV`, repeated text through `Evaluate` | refused on alternate calls | refused on alternate calls | refused on alternate calls |

- Repeated text through `Evaluate` was run for `RevokeRightFromUser` and `RemoveUserFromRole` only. The plan cache is shared, so the alternation counts calls by all users together.
- After a restart, `u1` and `u2` could still use the operator and the view and were still refused the table. This was run for the same two.
- Revoking Execute and Select from both users stopped `u2` and not `u1`.
- `SetObjectOwner` to `Admin` stopped `u1` and left `u2` working. For an operator it needs the catalog name, the `Name` column of `Operators`: `ReadSecret` and `ReadSecret()` were both refused.

## Filed

- `fix/bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right`, described above.
- `blocked/an-owners-right-to-their-own-object-cannot-be-taken-away`: both guides say an explicit revoke binds an object's owner, and the server ignores it, as 3.1 did. The bullet that says so is still in "Determination of Rights", just above the new text, waiting for that answer.
- A line added to `fix/bug-an-operator-is-recompiled-with-its-callers-names`: the recompile that a rights change causes may have no purpose now, and removing it would remove that ticket's trigger.

## What was run

Run again on 2026-12-24 after the work was put back (see the last section):

- `dotnet build Dataphor.slnx`: succeeded.
- `tests/DAE.Server.Tests` with `Name=AggregateOperatorRecompile|Name=SecurityLibrary|FullyQualifiedName~GrantInOperatorReloadTest|FullyQualifiedName~SystemRightRegistrationTest`: 7 passed, exit code 0.
- The documentation size, link and quoted-source checks and the path-hygiene check: no errors.
- The measurements above, on two fresh in-process engines, one where `u1` lost the right by `RevokeRightFromUser` and one by `RemoveUserFromRole`: the same results. The restart and the other two ways of losing the right were measured in the first run only.

## For the reviewer

- Nothing in the suite pins the decided behaviour of operators; the `NOTE:` is the only guard. The fix ticket for views needs a test of the same shape, and an operator case could be added there at little cost.
- The guide's sentence about views describes a defect. If the fix lands first, that sentence should go.

## Why this stage appears twice in the history

The stage was finished and committed as `5920288b`. The runner's rebase onto the upstream branch then failed with "could not write index" and left the upstream files in the working tree, and the runner committed those as `3da633fe` ("partial — salvaged from interrupted run"), which undid the stage. This run put back this ticket's files from `5920288b` unchanged, apart from the additions to this handoff.
