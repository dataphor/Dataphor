description: Permissions on a stored routine are recorded under a name that only means something in the database they were created in, so rebuilding a database from its own scripts silently drops them - including a permission an administrator took away.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Schema/SystemCatalog.d4, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/users-guide/security.md
repro: verified
severity: wrong-result
likelihood: normal-use
difficulty: hard
tradeoffs: The sound fix changes the form of the statements an exported state script contains, which is a file an existing deployment keeps and replays, and the cheap alternatives either break the right names applications can read out of the catalog or make a rebuild fail where it used to succeed - so a maintainer may well prefer to leave the hole and keep the warning that is now in the user's guide.
----
## What is wrong

Every catalog object the server protects gets a set of rights named after it: a table `Employee` gets `EmployeeSelect`, `EmployeeInsert` and so on. For an **operator** - a stored routine - the object's own catalog name is not the name the developer wrote. The server appends the identifier it gave the object, so an operator declared `Probe` is named `General.Probe0000002222` and its execute right is `General.Probe0000002222Execute`. Those identifiers are handed out in creation order, so the same declaration in a catalog with a different history gets a different number.

Right assignments - the rows that say which account or role has which right - are stored by right *name*. So an assignment on an operator means something only in the catalog it was made in.

That breaks the rebuild workflow, which is how this release expects a deployment to move a catalog ([docs/architecture/command-line-tools/command-groups/catalog-group.md](../../docs/architecture/command-line-tools/command-groups/catalog-group.md)): export the catalog as scripts, replay the scripts into a new catalog. `ScriptServerState()` writes a `GrantRightToRole`, `RevokeRightFromRole`, `GrantRightToUser` or `RevokeRightFromUser` statement naming the right as the exporting catalog spelled it. Replayed into the new catalog, that statement names a right that is not there - and neither operator refuses one. Each writes a row that nothing will ever consult, and the decision the administrator made is **not applied**.

The direction that matters is the revoke. A library's own registration script re-runs on the new catalog and re-grants what it granted originally, under the new numbering. The administrator's `revoke` is the statement that does not arrive. So the role comes back holding a right that was deliberately taken away from it, and nothing anywhere says so.

A second effect compounds it: the inert rows are in `RoleRightAssignments` and `UserRightAssignments` like any others, so the *next* export of the rebuilt catalog emits statements for them too. Each export-and-rebuild generation adds its predecessor's dead rows to the script.

## What was measured (2026-12-02, in-process engine, Debug)

- Two catalogs built from nothing, one of them with a single extra table created first: the same operator declaration is `General.Probe0000002222` in the first and `General.Probe0000002234` in the second. The right names follow.
- `GrantRightToRole('General.Probe0000002222Execute', 'General.Reporters')` and `RevokeRightFromRole('General.Nonexistent0000009999Execute', 'General.Reporters')` both report success against the second catalog, and both rows are then in `RoleRightAssignments` - one granted, one revoked, neither naming a right that exists.
- A bare catalog holds 1,186 role right assignments. 969 of them - 82% - are rights on operators, so most of what the state script now carries is in the affected class. The remaining 217 are system rights (`System.CreateServer`) and table and view rights (`System.UsersSelect`), whose names carry no number and which do replay correctly.
- `StateScriptRoundTripTest` passes because both of its servers are built from nothing in one process and therefore number their objects identically. It cannot see this.

## The one place that must change

`Server.SaveSecurity` in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs) decides the form the four right-assignment statements take, and it is the only place that does. Both right-assignment blocks go through the one helper, `SaveRightAssignments`, so one change covers accounts and roles together. The two `NOTE:` comments at the role block record what is known.

## What the fix has to be true of

- **A rebuild carries a right assignment on an operator.** An administrator's grant reaches the role or the account in the rebuilt catalog, and an administrator's revoke takes the right away there.
- **Nothing silently does nothing.** Where a statement in a state script cannot be applied, the replay says which one and why. A rebuild that quietly produces a catalog with different permissions from the one it was taken from is the defect; a rebuild that stops and names the statement is not.
- **The right names an application can read stay as they are.** `Rights`, `RoleRightAssignments` and `UserRightAssignments` are catalog tables an application queries, and the generated names are in documents and scripts in the field. Renaming rights is a compatibility break and needs its own decision.
- **An old state script still replays.** A deployment keeps exported scripts; a 4.0 engine should not refuse a file a 4.0 engine wrote.

## What is known about the ground

- `Rights` carries `Catalog_Object_ID`, so the server can say which object a right belongs to and which right of that object it is. That is the thread a fix would pull: an assignment on an object's right can be written as a statement that names the *object* - `grant usage on Probe() to role Reporters`, which the compiler resolves by signature - rather than the generated right name. Whether every one of the seven right kinds (alter, drop, select, insert, update, delete, execute, and the device set) has such a statement form, and what to do about an assignment on a right whose object has gone, is the open part.
- `Operator.OperatorName`'s setter is where the number is appended ([src/engine/DAE/Schema/Operator.cs](../../src/engine/DAE/Schema/Operator.cs)). It is there because operators overload: two operators can share a name and differ by signature, and a catalog name has to be unique. Any thought of making the number stable has to answer overloading first.
- A fix wants its reproduction at the level this ticket measured it: two catalogs with different object-creation histories, a right assignment on an operator in the first, and the assertion that the second has the same answer for that assignment after the state script is replayed. `StateScriptRoundTripTest` is the fixture to grow, and the extra table that shifts the numbering is all it takes to make it bite.
