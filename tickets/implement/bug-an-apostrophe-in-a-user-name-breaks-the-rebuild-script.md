description: An apostrophe in an account's display name, its login name, or a device login's details makes the database's own export script unusable: replaying it to rebuild the database applies nothing at all, not even the statements before the broken one. A name like "J. O'Brien" is enough.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/migration-notes/catalog-and-libraries.md
repro: verified
----
## What is wrong

`Server.SaveSecurity` in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs) writes the security half of the server-state script — what `dataphor catalog export --server-state` produces and `dataphor catalog rebuild` replays. Five of its statements are built by formatting values straight into the statement text between apostrophes, with no quoting:

| the statement | the values formatted into it | source line |
|---|---|---|
| `SetEncryptedPassword` | the administrator's account name and encrypted password | `Server.cs:417` |
| `CreateUserWithEncryptedPassword` | an account's login name, its **display name** and its encrypted password | `Server.cs:422` |
| `CreateDeviceUserWithEncryptedPassword` | a login name, a device name, the device login name, the device password and the **connection parameters** | `Server.cs:448` |
| `AddUserToRole` | a login name and a role name | `Server.cs:470` |
| the grant or revoke of a right that belongs to no catalog object | the right's name and the account's login name | `RightAssignmentStatement`, `Server.cs:595-603` |

An apostrophe in any of those values closes the D4 string literal early and the rest of the line becomes nonsense. The right assignments that *do* belong to a catalog object are unaffected: since `bug-a-rebuild-still-loses-role-permissions-on-operators` those are built as a D4 syntax tree and written out by `D4TextEmitter`, whose `EmitValueExpression` doubles an apostrophe in a string literal as the language requires ([src/engine/DAE/Language/Emitter.cs:176](../../src/engine/DAE/Language/Emitter.cs)).

**The damage is the whole script, not one line.** A client parses the entire script before running any of it: `ScriptExecutionUtility.ExecuteScript` calls `PrepareScript` and then `ConvertParserErrors`, and a parser error means not one batch is executed ([src/client/DAE.Client/ScriptExecutionUtility.cs:47-62](../../src/client/DAE.Client/ScriptExecutionUtility.cs)). So one apostrophe in one display name means the replay of the state script applies **nothing** — not the server settings, not the device settings, not the statements before the broken one — while the export itself succeeds silently and reports its character count as usual.

## Reproduced at HEAD (2026-12-13, commit 5e2a84f5, Debug, `dataphor` from `artifacts/layout/debug/bin`)

Against a scratch instance over a copy of the layout's `Libraries` folder:

```
create role AposReaders;
CreateUser('obrien', 'J. O''Brien', 'secret');
AddUserToRole('obrien', 'AposReaders');
CreateDeviceUser('obrien', 'Temp', 'dev''id', 'devpw', 'Param=O''Brien');
GrantRightToUser('System.CreateTable', 'obrien');
CreateUser('o''brien', 'Plain Name', 'secret');
AddUserToRole('o''brien', 'AposReaders');
GrantRightToUser('System.CreateTable', 'o''brien');
```

`dataphor catalog export --server-state` then wrote 113,194 characters with no complaint, five lines of which are broken (all four reachable arms, in one export):

```
CreateUserWithEncryptedPassword('o'brien', 'Plain Name', 'EAS76njXP/CyihJBLAqYctE=');
CreateUserWithEncryptedPassword('obrien', 'J. O'Brien', 'EAS76njXP/CyihJBLAqYctE=');
CreateDeviceUserWithEncryptedPassword('obrien', 'System.Temp', 'dev'id', 'EMwZQ3ETeBG3DXoxq0tgtc4=', 'Param=O'Brien');
AddUserToRole('o'brien', 'General.AposReaders');
GrantRightToUser('System.CreateTable', 'o'brien');
```

Replaying that script into a second instance that already has the role answers

```
Syntax error near ", ".
  caused by: "," or ")" expected.
```

and the second instance is left with its own two accounts and no row of the script applied. That the *whole* script is lost was measured separately, with a three-statement script whose first and last statements are valid: both roles were absent afterwards (`Count(Roles where Name like '%ZZ%')` = 0).

**The fix is sufficient, measured the same way.** Doubling the apostrophes in that exported script by hand and replaying it into a fresh instance ran all 1,206 statements successfully, and the target then held both accounts, the device login, the role memberships and the account rights, with every value byte-exact: `Users` shows `System.UserID('o''brien')` and `'J. O''Brien'`, and `DeviceUsers` shows `'dev''id'` and `'Param=O''Brien'`. So apostrophe-doubling is the only quoting these literals need; a value holding a line break was tried too (a display name of `Line1<CR><LF>Line2`) and round-trips unchanged, because a D4 string literal may span lines.

## Which values can actually hold an apostrophe

Worth knowing, so the fix is not described as closing more than it does. `UserID` is `String` with a length constraint and no character rule ([src/engine/DAE/Schema/SystemCatalog.d4:556](../../src/engine/DAE/Schema/SystemCatalog.d4)), and a display name, a device login name and a connection-parameter string are plain `String`. Those four can hold anything. A role name, a right name and a device name are `Name`, whose selector rejects anything that is not a valid qualified identifier (`SystemNameSelectorNode.CheckValidName`, [src/engine/DAE/Runtime.Instructions/CatalogNodes.cs:58](../../src/engine/DAE/Runtime.Instructions/CatalogNodes.cs)), and an encrypted password is base64. So the reachable arms are the ones the reproduction shows; the rest are quoted for the same reason the method should not contain a hand-quoted literal at all, not because a value can get there today.

For the record, this is not a class with other instances: a grep for a D4 statement built with `'{0}'` found the CLI's own statement building (`src/hosts/Cli/CatalogCommands.cs`, `src/hosts/Cli/LibraryCommands.cs`), which already routes every value through a `Quoted` helper that doubles apostrophes, `D4Emitter`'s own grantee emission, which doubles them, and `SQLStoreConnection`, which doubles them for SQL. `SaveServerSettings` formats only numbers, and the device settings in `ScriptServerState` are already emitted from a syntax tree. These five statements are the whole of it.

## The change

Fix at the representation, not with five `Replace("'", "''")` calls: build each of the five as a D4 syntax tree and let the emitter write it, so that no hand-quoted literal is left in the method for the next statement added to it to copy. `SaveDeviceSettings` and `SaveSystemDeviceSettings`, next door in the same file, and the object-anchored arm of `RightAssignmentStatement` already work this way, so the shape is the file's own.

One helper serves all five, since each is an operator call over string arguments:

```csharp
/// <summary>One operator call as a statement of the script, written by the emitter rather than formatted into text.</summary>
/// <remarks>
/// The emitter doubles an apostrophe in a string literal as the language requires, which formatting the value into
/// the statement text does not: a catalog holding an account whose display name is O'Brien exported a script that
/// could not be replayed at all, and because a client parses a whole script before running any of it, nothing in
/// the script was applied. Every value these statements carry is a string, and none of them is ever null -
/// Schema.User and Schema.DeviceUser coerce a null to String.Empty - so there is no nil to emit here; a
/// ValueExpression over a null would emit nothing at all rather than an empty literal.
/// </remarks>
private static string OperatorCallStatement(string operatorName, params string[] arguments)
{
	CallExpression call = new CallExpression();
	call.Identifier = operatorName;
	foreach (string argument in arguments)
		call.Expressions.Add(new ValueExpression(argument));
	// A lone statement emits without its terminator; D4Emitter adds one only inside a Block.
	return new D4TextEmitter().Emit(new ExpressionStatement(call)) + ";\r\n";
}
```

`ValueExpression(object)` sets the token type to `String` for a string, which is the branch of `EmitValueExpression` that does the doubling. `Statement.Modifiers` is null on a tree built this way, so `D4TextEmitter.EmitExpression` adds no grouping parentheses. Every `using` the helper needs is already in the file.

## What the emitter route is measured to give

Byte-identical text for a value with no apostrophe in it — which matters, because a deployment keeps its exported script and may grep it. Measured 2026-12-13 with a throwaway console program over the built `Alphora.Dataphor.DAE.dll`, comparing `OperatorCallStatement(...)` with the current `AppendFormat` for each of the five statements with representative values: identical in all five cases. With apostrophes in the values the same call gives `CreateUserWithEncryptedPassword('o''brien', 'J. O''Brien', 'EAS76=');`.

So the change must not alter: the operator called or its argument order; the `, ` between arguments; the `;` and CRLF that end each statement; the section comments (`// Users`, `// Device Users`, `// User Roles`, …) and the blank lines between the blocks; the order of the blocks and of the cursors they read. And the administrator's password line stays conditional: written only where `_adminUser.Password` is not empty, and as `SetEncryptedPassword` rather than a create.

## The second arm: a dropped-assignment comment can break out of its comment

Met while reproducing the first arm, same method, same mistake, and verified: `DroppedAssignmentComment` ([src/engine/Server/Server/Server.cs:629-642](../../src/engine/Server/Server/Server.cs)) formats the grantee into a `//` line. A login name holding a line break therefore ends the comment early and leaves the rest of the sentence as a statement:

```
// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to user 'n
l' - the catalog has no right of that name.
```

which costs the whole script exactly as the first arm does. Reproduced at HEAD with `CreateUser('n<CR><LF>l', 'Broken Comment', 'p')` and a grant of a right the `Rights` table does not hold — the row shape an earlier release's own export wrote, which is why this path runs at all. An apostrophe in the grantee is harmless here, a comment having no literals; only a line break is. The grantee is the only value at risk: the right name is `Name`-typed, and a role grantee likewise.

The fix is to collapse any line break in the values the comment names to a space, with a sentence at the site saying why. The comment is prose for a human and not a value anything reads back, so flattening loses nothing.

## The test

`tests/DAE.Server.Tests/StateScriptRoundTripTest.cs` is the fixture and its first case is the model: two servers created from nothing, the state script exported from one and replayed into the other, and the security tables compared whole. Add **one** case, `StateScriptCarriesSecurityValuesContainingApostrophes`, covering all five statements at once rather than one case per statement — an account whose login name *and* display name hold an apostrophe, with a password, a role membership, a right of its own, and a device login on `System.Temp` whose device login name and connection parameters hold one too. Compare `Users`, `UserRoles`, `UserRightAssignments` and `DeviceUsers`; note that the fixture's `SecurityTables` list does not include `DeviceUsers` today, and that this case needs it, since a device login is one of the five statements. The target server needs the role created before the replay, as the existing cases do with `RoleCreationScript`.

Before the fix the case fails at the replay, `IServerProcess.ExecuteScript` raising the syntax error above; after it, the tables match.

For the second arm, extend the existing single-server case `StateScriptDropsARightAssignmentThatAuthorizesNothing` rather than adding a case: give it an account whose login name holds a line break and a grant of the same non-existent right to that account, and assert that the `// Not carried forward:` line it produces is one line. That is four lines in a case that already starts the server it needs.

No other test is owed: the quoting itself is the emitter's, already exercised, and the helper is one call shape.

## The migration note

A deployment can notice this, so it needs an entry in [docs/migration-notes/catalog-and-libraries.md](../../docs/migration-notes/catalog-and-libraries.md), the page that already carries the two sibling entries about `ScriptServerState()` — in the same commit as the change. `Look for`: `ScriptServerState`, `--server-state`, `CreateUserWithEncryptedPassword`, `CreateDeviceUserWithEncryptedPassword`. `What to do`: re-export the state script after upgrading, since a stored copy exported before this release is unusable where any account name, device login name or connection-parameter string holds an apostrophe — and a deployment that worked round the defect by renaming an account before exporting can stop.

**Mind the cap.** That page measures 3,703 words against the 4,000-word limit (`python tools/docs-size-check/check_size.py`, 2026-12-13), so there is room for about 250 words and no more. Keep the entry well inside that — the two sibling entries are roughly 300 words each and a third of that length would push the page over and force a split that this ticket has no reason to make. Then run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`.

## TODO

- Add `OperatorCallStatement` to `Server`, as sketched above, and route all five statements of `SaveSecurity` through it: `SetEncryptedPassword`, `CreateUserWithEncryptedPassword`, `CreateDeviceUserWithEncryptedPassword`, `AddUserToRole`, and the standalone-right arm of `RightAssignmentStatement`. No `AppendFormat` of a statement with a literal in it may remain in the method.
- Replace the `NOTE:` block above `result.Append("// Users\r\n")` in `SaveSecurity` — it describes the defect and names this ticket — with a line saying that the method's statements are emitted rather than formatted, and why.
- Flatten any line break in the values `DroppedAssignmentComment` names, with a sentence at the site saying why a comment needs it where a literal does not.
- Add the `StateScriptCarriesSecurityValuesContainingApostrophes` case to `tests/DAE.Server.Tests/StateScriptRoundTripTest.cs`, comparing `Users`, `UserRoles`, `UserRightAssignments` and `DeviceUsers`. Check it fails before the change and passes after.
- Extend `StateScriptDropsARightAssignmentThatAuthorizesNothing` with the line-break grantee and the one-line assertion.
- Add the migration-note entry, then run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then the targeted tests: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest"`. Name the filter in the handoff.
- Worth doing once by hand, since no test compares the script's text: export a state script from one instance before and after the change over the same catalog, and diff. The only differences must be the doubled apostrophes. `artifacts/layout/<config>/bin/dataphor.exe catalog export --server-state --output-file <path> --in-process --instance <name> --library-directory <copy of the layout's Libraries> --instance-directory <temp>`, with `DATAPHOR_INSTANCE_DIRECTORY` set to the same temp folder.
