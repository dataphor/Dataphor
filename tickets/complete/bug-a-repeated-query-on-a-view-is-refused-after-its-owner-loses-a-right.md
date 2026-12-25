description: When the person who wrote a view lost permission to use the table behind it, everyone's queries and changes through that view failed about every second time. They now keep working, and the person running the query always needs their own permission to use the storage device.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Plan.cs, tests/DAE.Server.Tests/OperatorOwnerLosesRightTest.cs, docs/users-guide/security.md, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: easy
----
# A reused query plan on a view now checks the same rights as a new one

The server keeps compiled plans in a cache that every user shares, and checks rights again (`PlanNode.BindToProcess`) when it takes one out. For a plan over a view that second check used to ask about the view's owner, both for the table under the view and for the storage device. The rule for new and reused plans is now the same: the caller's right to the view, nobody's right to the table under it, and the caller's right to the device.

- `DerivedTableVarNode.BindToProcess` binds what is under the view inside `Plan.PushATCreationContext`, which turns rights checks off, as compiling the view already did.
- `BaseTableVarNode.BindToProcess` checks the device's rights through the new `Plan.CheckSessionUserRight`, which asks about the user of the session whatever security context is pushed.
- The user's guide (`docs/users-guide/security.md`, "Determination of Rights") states the rule, and one migration note covers both changes an application could notice.

## Review findings

**Checked**

- The implement diff, and every override of `BindToProcess`, every place that pushes a security context or an A/T creation context, and the plan cache's order of binding. The session's process is set before the rights are checked, so `CheckSessionUserRight` asks about the new user. Both contexts are popped when a check fails.
- That nothing else reads the A/T creation context while a plan is bound: its readers are `CheckRight`, `HasRight` and `AdornNode`, the last only while compiling.
- The cases the handoff listed as not covered, with a temporary test since removed. After the view's owner lost all four rights to the table, a read, `insert`, `update` and `delete` were each run three times, through the view and through a view over it, inside and outside an application transaction. None was refused for a right. The only errors were the duplicate keys expected from repeating an `insert`.
- That the guide's statement about the device also holds in an application transaction: a user without the device's Read right was refused there on the first and second run, for the table and for the view.
- The guide and migration-note text against the measured behaviour. Both are accurate.

**Found and fixed here (minor)**

- The two device-rights methods in `BaseTableVarNode` repeated the same conditions, so a change to one had to be copied to the other. Both now go through one private method that takes the check to apply. The protected `CheckDeviceRights(Plan)` keeps its signature and behaviour.
- The device's Write right on a reused plan had no test. `ACachedPlanOverAViewChecksTheCallersRightToTheDevice` now also checks that a user with Read only is refused a `delete` through the view, before and after a user with Write has run the same text.

**Major findings, new tickets:** none. The one policy question, a user changing a table they may only read through a view of their own, is already with the owner in `a-view-lets-its-author-change-a-table-they-may-only-read`.

**Tripwires:** none. No conditional concern came up; the one duplication that could have drifted was removed instead.

**Tests run**, once each, Debug, after building `Dataphor.slnx` with no errors. All three parts exited 0: 114 passed, 5 skipped.

- Rights, plan reuse and names (41 passed): `OperatorOwnerLosesRightTest`, `HeldPlanStalenessTest`, `PreparedPlanRecompileTest`, `GrantInOperatorReloadTest`, `StoredObjectNamesTest`, `SystemRightRegistrationTest`, `SchemaCacheInvalidationTest`, `ViewTagPrecedenceTest`.
- Transactions (52 passed): `ApplicationTransactionTest`, `ImplicitTransactionSwitchTest`, `LibraryDropTransactionTest`, `TransactionBeginTest`, `LostTransactionTest`, `ServerLinkUserRollbackTest`.
- Coverage scripts (21 passed, 5 skipped): `Security`, `SecurityLibrary`, `Views`, `ViewDependencies`, `ViewUpdatability`, `SerializationViews`, `ApplicationTransactions`, `DistributedTransactions` and every `Transaction.*` script. The run named eight scripts as skipped although its total says 5. All eight are recorded that way in the manifest: three fragments, three that need a SQL Server (none was configured), and two known failures that still fail as recorded (`Transaction.Isolation.Run`, `ViewDependencies`).

The migration-notes and page-size checks pass.
