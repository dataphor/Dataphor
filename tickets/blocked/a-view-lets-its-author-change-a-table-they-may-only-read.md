description: Someone who may only read a table can change it anyway, by creating a view over it and making the change through the view. The owner needs to say whether that should be stopped.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Plan.cs, docs/users-guide/security.md
repro: verified
needs: decision
question: Should a view let people change a table that the view's own owner is only allowed to read?
options:
  - A: Keep today's behaviour, the same as 3.1, and warn administrators about it in the user's guide. → implement
  - B: Refuse a change made through a view when the view's owner may not make that change to the table. → plan
recommend: B — read-only permission on a table means little if any signed-in user can get around it.
if-nothing: Any user who can read a table can go on changing it through a view of their own.
reversible: costly — sites would have granted the missing rights by then, and going back would reopen the gap.
confidence: low — it is a security policy choice, and whether any application relies on it could not be checked.
checked: 2026-12-24
----
Blocked: the specification is silent. Choosing A or B unblocks it.

# A read-only user can write to a table through a view of their own

## What happens

Measured 2026-12-24 against an in-process server. `Admin` creates table `TS` with two rows and grants the user `Reader` Select on it and nothing else. `Reader` is an ordinary new user.

| `Reader` runs | Result |
|---|---|
| `delete TS` | refused: no right `General.TSDelete` |
| `create view VS TS` | works |
| `delete VS where ID = 1` | works, and the row is gone from `TS` |
| `insert table { row { 7 ID, 1 N } } into VS` | works, and the row is in `TS` |

A view's owner has every right to the view. When a statement uses the view, the server compiles the view's expression with rights checks turned off, so nothing asks whether the owner may change the table. Creating the view checks only that its author may read the table. The right to create a view, `System.CreateView`, is granted to every user by default.

It is not a regression: `TableNodes.cs` at `418a5d45`, the commit this port started from, turns the checks off in the same way.

Two things limit it:

- The user also needs the Write right on the device that holds the table. A user without it was refused. The server's built-in temporary device, which held `TS` here, grants Write to every user.
- Today the same text is refused every second time, because a plan taken from the plan cache does check the owner. That is a separate defect, `bug-a-repeated-query-on-a-view-is-refused-after-its-owner-loses-a-right`, and fixing it removes this accidental limit. Text that differs each time was never limited.

An operator does not have this gap: its body is compiled as its author, with rights checks on, when it is created.

## Why the specification does not settle it

"Determination of Rights" in `docs/users-guide/security.md` says that rights are determined when a view is created, and gives a view that reads a table as its example. It does not mention a view that changes one. The owner's decision of 2026-12-24, that objects already created keep working when their creator loses a right, was about rights the creator had once held.

## Option A: keep the behaviour, and say so

Add to that section of the guide:

> Creating a view needs only the right to read the tables it uses. The owner of a view can insert, update and delete through it, and can grant others the right to, even where the owner has no right to change those tables. To prevent that, do not grant the Write right on the device that holds the table, or do not let the user create views.

## Option B: check the view owner's right to make the change

Proposed text for the guide:

> An insert, update or delete through a view also needs the owner of the view to have that right on the table the view changes. Reading through a view does not depend on the rights its owner has now.

This makes an exception to the decision of 2026-12-24: an owner who loses the right to change a table also stops changes through their view, although reads go on. An application notices only where a view's owner lacks the right on the table. What a design has to settle:

- How the check applies to a view over another view with a different owner, to an operator that changes data through a view, and inside an application transaction.
- That a new plan and a reused one give the same answer.

## Rejected

Recording with each view which rights its author had when they created it would keep the decision of 2026-12-24 whole. It needs a new fact in the catalog store, and every view that already exists would have no record.
