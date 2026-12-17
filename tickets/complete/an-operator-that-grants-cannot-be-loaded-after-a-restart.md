description: A stored operator that grants or revokes rights worked when first created but failed every time it was called after a server restart, and once loaded could not be scripted. The fix came from an outside contributor and has been merged with the owner's approval of the D4 behaviour it changes.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/GrantInOperatorReloadTest.cs, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
----
# Complete: an operator that grants can be loaded and scripted after a restart

GitHub issue #106, fixed by pull request #107 from an outside contributor, merged into `modernization` on 2026-12-17. This work did not go through the ticket pipeline; this file is the board's record of it.

## The decision

The fix makes a grant's target a recorded dependency of the operator it is in, so the target now follows the same rules as every other object an operator body names. On 2026-12-17 the owner approved the pull request and with it option A of this ticket's blocked form:
- the target can no longer be dropped while such an operator exists;
- an operator that grants on an object from a library its own library does not require now fails registration with `NonRequiredLibraryDependency`.

The rejected option B would have recorded the dependency for load order only.

## What landed

Two commits, both in `Compiler.CompileSecurityStatement`:
- A private `ResolveSecurityTarget` resolves the target and calls `plan.AttachDependency`. A top-level `grant` is unaffected.
- Each right call is wrapped in an `ExpressionStatementNode`. A loaded operator re-emits its body from compiled nodes, and a bare call had emitted as `Unknown statement class "CallExpression"`.

There is one migration-notes row with its `pages.tsv` line.

## Tests

Four cases in `GrantInOperatorReloadTest`:
- a grant runs after a restart;
- a `grant usage` runs after a restart;
- the target cannot be dropped while the operator exists;
- the operator scripts after a restart, and the script runs back in.

## Review findings

- **Merge conflict, resolved at merge.** The row conflicted with rows added to `docs/migration-notes/d4-language.md` since the pull request's base. Taking it there put that page at 4,062 words, over its 4,000-word limit. The row's subject is catalog dependencies and library requirements, so it went onto `catalog-and-libraries.md` (3,321 words before), with its `pages.tsv` line. `check_notes.py`, `check_size.py` and the link check (with `--installed-set` and `--index-coverage`) all pass.
- **Tests on the merged tree** (both December pull requests): `GrantInOperatorReload`, `FailedRegistrationCleanup`, `CliLibraryCommandTest`, `HeldPlanStaleness`, `CatalogStore`, `LibraryUpgradeRestart`, `CliCatalogCommand`, and every `Security`/`Right`/`Grant` case and `Operators.d4` script. 167 passed, 0 failed, exit code 0.
- **Not measured:** whether an existing application trips the library-requirement check. The reporter's 14-library application, with 55 `grant` statements, did not.
- **Not reviewed line by line:** the compiler diff. It was accepted on the owner's approval and the passing tests above.
