description: When the person who wrote a view loses permission to read the table behind it, everyone's queries on that view start failing about every second time. They should keep working.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Server/PlanCache.cs, docs/users-guide/security.md
repro: verified
----
# A cached query on a view checks its owner's rights, and a new one does not

## What happens

User `u1` is granted `General.SecretTSelect` and creates the view `SecretV` over `SecretT`. User `u2` is granted Select on `SecretV`. Then `u1` loses the right to `SecretT`. Measured 2026-12-24 with `dataphor d4 run --in-process`, `u2` evaluating the same text six times, `Evaluate("Count(SecretV)")`:

| Call | Result |
|---|---|
| 1, 3, 5 | the right answer |
| 2, 4, 6 | User "u1" does not have access to right "General.SecretTSelect". |

`Admin` and `u1` get the same refusal, and the same calls to an operator `u1` wrote over `SecretT` never fail. It happens whether `u1` lost the right by `RevokeRightFromUser` or by being removed from the role that had it. Text that is new each time never fails.

## Cause

Compiling a reference to a view (`DerivedTableVarNode.DetermineDataType`) compiles the view's expression as the view's owner inside `PushATCreationContext`, which turns rights checks off (`Plan.CheckRight`). Taking a plan out of the plan cache binds it to the calling process instead, and `DerivedTableVarNode.BindToProcess` switches to the owner without that context, so the table under the view checks the owner's right. The refused plan does not go back to the cache, so the next call compiles again and works. That accounts for the alternation. The cause was read in the code; the alternation was measured.

`TableNodes.cs` at `418a5d45`, the commit this port started from, has the same `BindToProcess`, so this is not a regression of the port.

## Expected behaviour

A query on a view answers the same whether its plan is new or reused, and goes on working after the owner loses a right. The owner of this project decided on 2026-12-24 that objects already created keep working when their creator loses a right. The question asked was about operators; the text proposed with the option they chose said "views and operators". The caller's own right to the view must still be checked on every call.

## What to know before designing it

- The table under the view also works out there whether its owner may insert, update and delete (`DetermineRights`, `HasRight`). Inside the context those all answer yes and outside it they do not, so an update through a view may differ between a new and a reused plan as well. That was not measured.
- A test has to repeat the same text through something that uses the plan cache: `IServerProcess.PrepareExpression`, or `Evaluate` in D4. A script run with `ExecuteAs` is compiled each time and does not show this. `OperatorOwnerLosesRightTest` in `tests/DAE.Server.Tests` holds the same rule for operators and is where the case for views belongs.
- `docs/users-guide/security.md`, under "Determination of Rights", says "The same is meant to hold for a view, but in this release a query over such a view can be refused when it is run again". The fix replaces that sentence with a statement that views behave as operators do.
- A view given with `SetObjectOwner` to a user who never had the right to the table should be refused the same way, since only the owner's current rights are checked. That was read in the code and not measured.
- Applications can notice the change, so it needs a migration note.
