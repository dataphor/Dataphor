description: When the person who wrote a view loses permission to use the table behind it, everyone's queries and changes through that view fail about every second time. They should keep working, and the person running the query should always need their own permission to use the storage device.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Compiling/Plan.cs, tests/DAE.Server.Tests/OperatorOwnerLosesRightTest.cs, docs/users-guide/security.md, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md
repro: verified
difficulty: easy
----
# A reused query plan on a view checks different rights from a new one

The server keeps compiled plans in a cache that every user shares, keyed by the text. Taking a plan out of it runs `PlanNode.BindToProcess` down the plan, which checks rights again for the user now running it. For a plan that reads or changes a view, that second check asks different questions from the ones a new plan was asked. Two defects follow. Both were measured on 2026-12-24 with a temporary test, and both go away with the fix below, which was tried and then reverted.

## Defect 1: the view owner's rights are checked on reuse only

`Author` may use table `T` and creates view `V` over it. `Caller` may use `V`. Then `Author` loses the rights to `T`. `Caller` runs the same text four times, each time on a new session:

| Text | 1st | 2nd | 3rd | 4th |
|---|---|---|---|---|
| `Count(V)`, also with a view over `V`, and in an application transaction | right | refused | right | refused |
| `insert`, `update`, `delete` on `V`, and `delete` in an application transaction | works | refused | works | refused |

The refusal names `Author` and the right they lost. The same alternation happens where the owner never had the right: a `delete` or `update` through a view whose owner had only Select, and a read of a view given with `SetObjectOwner` to a user with no right to the table.

Cause: `DerivedTableVarNode.DetermineDataType` compiles the view's expression as its owner inside `Plan.PushATCreationContext`, which turns `Plan.CheckRight` off and makes `Plan.HasRight` answer yes. `DerivedTableVarNode.BindToProcess` switches to the owner without that context. A plan that is refused is not returned to the cache, so the next call compiles again.

## Defect 2: the caller's right to the device is not checked on reuse

A table on a device needs the device's Read right, and its Write right to change it. For a table under a view:

- A new plan checks the user running it. `BaseTableVarNode.SetDevice` runs after the view's expression has been compiled, when neither the owner nor the context above is in force.
- A reused plan checks the view's owner, because `BaseTableVarNode.BindToProcess` runs inside the switch to the owner.

So a user with Select on the view and no Read on the device is refused, until somebody who has Read runs the same text. After that the first user is given the data.

**Fixing defect 1 alone makes this worse.** With only the context pushed, a reused plan checked nobody's right to the device. Measured: a caller without Read was then served even when the view's owner had no Read either.

## The fix

The rights a new plan checks are the rule, on both paths: the caller's right to the view, nobody's right to the table under it, and the caller's right to the device.

- `DerivedTableVarNode.BindToProcess`: push the A/T creation context around `base.BindToProcess(plan)`, inside the switch to the owner, as `DetermineDataType` does. Push it whether or not the view has an owner. `DetermineRights(plan)` for the view itself stays outside, so the caller's right to the view is still checked on every call. Apart from `CheckRight` and `HasRight`, the only reader of that context is `AdornNode` while it compiles, so nothing else about binding changes.
- `Plan`: a new method that checks a right for the user of the session running the plan, whatever security context is pushed:

```csharp
public void CheckSessionUserRight(string right)
{
	_serverProcess.CatalogDeviceSession.CheckUserHasRight(_serverProcess.ServerSession.User.ID, right);
}
```

- `BaseTableVarNode.BindToProcess`: check the device's rights with that method, under the same conditions as `CheckDeviceRights` (there is a device, the table is not an application transaction's copy, and Write only for an updateable cursor). Leave `SetDevice` on `Plan.CheckRight`: it also runs while the engine compiles its own row lookups inside the A/T creation context, where nothing is meant to be checked. Say in a comment why the two differ, and keep `CheckDeviceRights(Plan)` as it is, because it is a protected member an extension could call.

Files here are CRLF with tabs.

## The reproduction

These go in `OperatorOwnerLosesRightTest`, before its `ExecuteAs` helper. At the present code both fail: the first with "read, run 2", the second at its last assertion. With the whole fix both pass; with the first bullet alone the second still fails. They are not in the tree, because the build would be red until the fix lands. The class summary needs widening to views.

```csharp
		/// <summary>A view goes on working too, for a plan taken from the plan cache as for a new one; the caller's right to the view is checked on every call.</summary>
		/// <remarks>Each text is run three times: the second run is the first that takes its plan from the cache.</remarks>
		[Test]
		public void AViewKeepsTheRightItWasWrittenWith()
		{
			ExecuteScript
			(
				"CreateUser('ViewAuthor', 'ViewAuthor', '');\r\n" +
				"CreateUser('ViewCaller', 'ViewCaller', '');\r\n" +
				"create table ViewedT { ID : Integer, key { ID } };\r\n" +
				"grant { Select, Delete } on ViewedT to user \"ViewAuthor\";\r\n"
			);
			ExecuteAs("ViewAuthor", "create view ViewedV ViewedT;");
			ExecuteScript("grant { Select, Delete } on ViewedV to user \"ViewCaller\";");

			ExecuteScript("RevokeRightFromUser('General.ViewedTSelect', 'ViewAuthor'); RevokeRightFromUser('General.ViewedTDelete', 'ViewAuthor');");

			for (int run = 1; run <= 3; run++)
			{
				Assert.DoesNotThrow(() => RunCached("ViewCaller", "Count(ViewedV);"), "read, run {0}", run);
				Assert.DoesNotThrow(() => RunCached("ViewCaller", "delete ViewedV;"), "delete, run {0}", run);
			}

			ExecuteScript("revoke { Select } on ViewedV from user \"ViewCaller\";");
			RunCached("Admin", "Count(ViewedV);");
			AssertUnauthorized(() => RunCached("ViewCaller", "Count(ViewedV);"));
		}

		/// <summary>A query on a view needs the caller's right to read the device, whoever compiled the plan it is answered from.</summary>
		[Test]
		public void ACachedPlanOverAViewChecksTheCallersRightToTheDevice()
		{
			ExecuteScript
			(
				"CreateUser('DeviceReader', 'DeviceReader', '');\r\n" +
				"CreateUser('DeviceStranger', 'DeviceStranger', '');\r\n" +
				"create device RightsDevice class \"System.MemoryDevice\";\r\n" +
				"create table DeviceT in RightsDevice { ID : Integer, key { ID } };\r\n" +
				"create view DeviceV DeviceT;\r\n" +
				"grant { Read } on RightsDevice to user \"DeviceReader\";\r\n" +
				"grant { Select } on DeviceV to user \"DeviceReader\";\r\n" +
				"grant { Select } on DeviceV to user \"DeviceStranger\";\r\n"
			);

			AssertUnauthorized(() => RunCached("DeviceStranger", "Count(DeviceV);"));
			RunCached("DeviceReader", "Count(DeviceV);");
			AssertUnauthorized(() => RunCached("DeviceStranger", "Count(DeviceV);"));
		}

		/// <summary>Runs the text on a session of the user's own, through the plan cache, which ExecuteAs does not use.</summary>
		private void RunCached(string userID, string statement)
		{
			SessionInfo info = new SessionInfo(userID, "");
			info.DefaultLibraryName = "General";
			IServerSession session = Server.Connect(info);
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(info));
				try
				{
					process.Execute(statement, null);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				Server.Disconnect(session);
			}
		}
```

`AssertRefused` then becomes a call to a new helper it shares with them:

```csharp
		private void AssertRefused(string userID, string script)
		{
			AssertUnauthorized(() => ExecuteAs(userID, script));
		}

		private void AssertUnauthorized(TestDelegate action)
		{
			Exception caught = Assert.Catch(action);
			Assert.That(FindError(caught, (int)ServerException.Codes.UnauthorizedRight), Is.Not.Null, caught.ToString());
		}
```

With the fix in, `OperatorOwnerLosesRightTest`, `HeldPlanStalenessTest`, `PreparedPlanRecompileTest`, `GrantInOperatorReloadTest`, `StoredObjectNamesTest` and the coverage scripts `Security`, `SecurityLibrary` and `Views` passed (31 cases, about a minute and a half).

## What else to know

- The project's owner decided on 2026-12-24 that objects already created keep working when their creator loses a right.
- `TableNodes.cs` at `418a5d45`, the commit this port started from, has the same difference between the two paths, so neither defect is a regression of the port.
- **A related question is with the owner and does not hold this up.** A user who may only read a table can change it through a view they create. That works today with any text the cache does not hold; after this fix it works with repeated text too. See `a-view-lets-its-author-change-a-table-they-may-only-read` in `blocked/`. Do not change it here.
- `bug-a-view-reads-the-callers-session-table` in `backlog/` changes the same class, in the compile path.

## TODO

- Add the two tests and see them fail.
- Make the three code changes.
- `docs/users-guide/security.md`, "Determination of Rights": replace the sentence that begins "The same is meant to hold for a view, but in this release" with a statement that views behave as operators do. Add that a query on a view needs the caller's own right to read the device that holds the table, and to write to it for a change.
- Add a migration note to `docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md` (1,864 words, limit 4,000) covering both halves. The second can turn a query that used to work into a refusal: a user without the device's Read right who was being served from somebody else's plan. What to do about it is to grant Read on the device (and Write, for changes). Then run `python tools/docs-migration-notes/check_notes.py`, the size check and the link check.
- `docs/architecture/sessions-processes-plans.md` is at 1,498 of its 1,500 words. Keep the explanation in the code comment rather than adding to that page.
- Build, then run the fixtures and scripts named above by filter.
