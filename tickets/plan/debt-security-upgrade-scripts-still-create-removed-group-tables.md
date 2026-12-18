description: The scripts that upgrade an old copy of the security library still build a user-group feature the product no longer has, so an upgrade from a very old version would fail partway through; decide whether those scripts are still an upgrade path worth keeping.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Upgrades/Upgrade.2.0.5.d4, libraries/Security/Upgrades/Upgrade.2.0.7.d4, libraries/Security/Upgrades/Upgrade.2.0.10.d4, libraries/Security/Upgrades/Upgrade.2.0.11.d4, libraries/Security/Documents/Security.d4, libraries/Security/Security.d4l
tradeoffs: Nobody can be on a 2.0.x library any more - the scripts are an upgrade path from a version two releases back whose engine is long gone - so a maintainer may reasonably say that a path nobody walks costs nothing to leave in place, and that deleting eleven scripts from a shipped library is a bigger visible change than the problem it solves.
----
## What is there

A Dataphor library carries scripts that upgrade it from one version of itself to the next, and the server runs them when a library is upgraded. `libraries/Security` has eleven, `Upgrade.2.0.1.d4` through `Upgrade.2.0.11.d4`, and its descriptor `Security.d4l` declares the library at version `3.0.0.0`. So those eleven are the path from a 2.0.x copy of the library up to the current one.

Four of them build a **user-group** feature: groups, groups inside groups, a group's roles, a group's device users, and a group's rights. `Upgrade.2.0.11.d4` alone creates fourteen operators over `Group`, `AddGroup`, `GroupDeviceUser`, `SetGroupDeviceUserPasswordBase`, `GroupRole` and `GroupRights`; `Upgrade.2.0.10.d4` drops and recreates the `GroupRole` view; `Upgrade.2.0.5.d4` and `Upgrade.2.0.7.d4` name the feature too.

**That feature is not in the product.** The engine has no `Groups` or `GroupParentGroups` table and no `GroupName()` operator, and the library's own `Security.d4` creates no `Group`, `GroupRole` or `GroupDeviceUser`; its one remaining trace is a commented-out `reference AddUser_Group { Group_Name } references Group { Name }` at line 87. So an upgrade that reached `Upgrade.2.0.5.d4` would fail on the first statement naming an object that is not there, and would have failed the same way on 3.1.

## Why this is filed separately

`debt-security-stale-form-documents` deleted the four **form documents** that were this feature's user interface, under a decision that groups are gone for good. These scripts are the same removal's remnants at a different site, and the question behind them is a different one: not "is this feature coming back" (it is not) but "is an upgrade path from 2.0.x still something this library offers". That question reaches past the Group feature - it is the same question for all eleven scripts and for every other library's `Upgrades` folder - which is why it is not an arm of that ticket.

## What a decision would have to settle

- Whether the library still claims to upgrade a 2.0.x copy of itself at all. If it does not, the eleven scripts go and the claim is recorded; if it does, the four that name groups have to be made to run, which means either rewriting them around the removed feature or restoring it.
- Whether the same answer applies to the other shipped libraries' `Upgrades` folders, which have not been surveyed. Nothing here has measured how many there are or what they name.
- Whether the commented-out reference in `Security.d4` and the `// TODO: Right, GroupRightAssignment, RoleRightAssignment, UserRightAssignment` comment near line 373 are worth keeping once the feature's last live trace is gone.

## What happens if nothing is decided

Nothing breaks today. No test runs an upgrade script, nothing in the build reads these files beyond the pass that parses every `.d4` in the tree (they parse: the defects are unresolvable names, not syntax), and no shipped path reaches them. The cost is that someone who greps the Security library for "Group" after the form documents are gone finds four scripts that build the whole feature and has to work out again what this ticket already records.

## How it was found

While planning `debt-security-stale-form-documents` on 2026-12-12: grepping `libraries/Security` for the Group feature's names turned these up alongside the form documents. Read from the files, not run - no server was asked to perform an upgrade, so "would fail partway through" is inferred from the names being absent from `src/` and `libraries/`, not observed.

**Promoted 2026-12-18 against the owner's statement (2026-12-17) that upgrading an existing server, and especially an existing catalog, is not a requirement.** A library upgrade script exists only to carry an existing catalog's copy of the library forward, so these scripts serve no required path. Retiring them, with a migration note, is in scope for the plan; keeping them unchanged is no longer the default.
