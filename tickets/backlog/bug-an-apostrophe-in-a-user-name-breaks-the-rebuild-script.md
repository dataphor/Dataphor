description: An apostrophe in an account's display name, its login name, or a device login's details makes the database's own export script unusable: replaying it to rebuild the database stops with a syntax error. A name like "J. O'Brien" is enough.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: Nobody has reported it in nineteen years of the product, an apostrophe in a login name is rare, and the fix rewrites five statements a rebuild depends on - so a maintainer may reasonably weigh that risk against a defect a deployment can work round by renaming the account before it exports.
----
## What is wrong

`Server.SaveSecurity` in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs) writes the security half of a server-state script - the script `dataphor catalog export --server-state` produces and `dataphor catalog rebuild` replays. Five of its statements are built by formatting values straight into the statement text between apostrophes, with no quoting:

| the statement | the values formatted into it |
|---|---|
| `SetEncryptedPassword` | the administrator's account name and encrypted password |
| `CreateUserWithEncryptedPassword` | an account's login name, its **display name** and its encrypted password |
| `CreateDeviceUserWithEncryptedPassword` | a login name, a device name, the device login name, the device password and the **connection parameters** |
| `AddUserToRole` | a login name and a role name |
| the grant or revoke of a right that belongs to no catalog object | the right's name and the account's login name |

An apostrophe in any of those values closes the literal early and the rest of the line becomes nonsense. A display name is free text up to 255 characters with no character rule on it (the `UserID` and `String` types constrain only length), and `O'Brien` is an ordinary name, so this is reachable without anybody doing anything odd.

The right assignments that belong to a catalog object are not affected: since `bug-a-rebuild-still-loses-role-permissions-on-operators` those go through the D4 emitter, which doubles an apostrophe in a string literal as the language requires.

## Reproduced, end to end (2026-12-08, Debug, `dataphor d4` with `--in-process`)

```
CreateUser('obrien', 'J. O''Brien', 'secret');
```

`ScriptServerState()` on that catalog answers, among its lines:

```
CreateUserWithEncryptedPassword('obrien', 'J. O'Brien', 'EAS76njXP/CyihJBLAqYctE=');
```

and replaying that line into a fresh catalog reports *Syntax error near ", ". caused by: "," or ")" expected.* So the export of a catalog holding one such account cannot be replayed at all, and the rebuild stops on that line - the whole security block after it is not applied.

There is a second reading worth stating plainly, because it decides how seriously to take this. A display name is text an *application* may well set from something a person typed. A value crafted to close the literal and open a statement of its own would be replayed by whoever runs the rebuild, which is an administrator. Nothing has been built to demonstrate that, and it needs an application that turns user input into Dataphor accounts, but it is the same hole seen from the other side.

## The one place that must change, and at what level

All five statements are in `SaveSecurity`, and they are all the same mistake: statement text assembled by hand. The point fix - put a `Replace("'", "''")` on each value - closes these five and leaves the next person who adds a sixth statement to the method to make the same mistake again.

The level worth fixing at is the representation. `SaveSecurity` already has a statement in it that cannot get this wrong: the object-anchored grant and revoke are built as a D4 syntax tree and written out by `D4TextEmitter`, whose `EmitValueExpression` doubles the apostrophes in a string literal ([src/engine/DAE/Language/Emitter.cs](../../src/engine/DAE/Language/Emitter.cs)). Every operator call this method writes can be built the same way - an expression statement over a call expression whose arguments are string value expressions - and then there is no hand-quoted literal in the method for anyone to get wrong, now or later. `SaveDeviceSettings` and `SaveSystemDeviceSettings`, next door in the same file, are already written that way, so the shape is the file's own.

Two things a change here must keep:

- **The script's text is a compatibility surface in one direction only.** A deployment keeps its exported script and may grep it; the statements it carries must stay the same operator calls with the same arguments. Emitting them through the tree must not turn them into some other statement, add line breaks inside them, or reorder the blocks. `SaveSecurity`'s section comments and its CRLF line endings are part of that.
- **The administrator's password line stays conditional.** It is written only where the administrator has a password, and only `SetEncryptedPassword` rather than a create.

## The test

`tests/DAE.Server.Tests/StateScriptRoundTripTest.cs` is the fixture, and the reproduction is its case: an account whose display name holds an apostrophe, exported and replayed into a second server, with the existing whole-table comparison of the four security tables answering whether the account arrived intact. One case covers all five statements if the account it creates also has a device login and a role, which is the cheaper shape than one case per statement.
