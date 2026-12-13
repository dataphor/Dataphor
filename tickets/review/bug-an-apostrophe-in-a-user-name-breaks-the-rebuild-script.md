description: An apostrophe in an account's name, or in the details of a database login, used to make the database's own export script impossible to replay — a rebuild applied nothing at all, not even the statements before the broken one. The export now quotes those values properly, and a test proves a rebuild carries them.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# Review: an apostrophe in a user name breaks the rebuild script

## What changed

**`src/engine/Server/Server/Server.cs`** — the five statements of `SaveSecurity` that formatted values into the script text between apostrophes are now built as a syntax tree and written by `D4TextEmitter`, which doubles an apostrophe in a string literal as the language requires. One new helper serves all five:

```csharp
private static string OperatorCallStatement(string operatorName, params string[] arguments)
```

It wraps a `CallExpression` of `ValueExpression` arguments in an `ExpressionStatement`, emits it and appends `";\r\n"` — the same shape the object-anchored arm of `RightAssignmentStatement` next door already had. The five call sites: `SetEncryptedPassword` (Server.cs:417), `CreateUserWithEncryptedPassword` (:422), `CreateDeviceUserWithEncryptedPassword` (:448), `AddUserToRole` (:470) and the standalone-right arm of `RightAssignmentStatement` (:616). No `AppendFormat` of a statement containing a literal is left in the method — the four `AppendFormat` calls still in the file are in `SaveServerSettings`, which formats only numbers.

The `NOTE:` block above `result.Append("// Users\r\n")`, which described the defect and named this ticket, is replaced by four lines saying that every statement here is emitted rather than formatted, and why.

**Second arm, same method** — `DroppedAssignmentComment` (:654) names its grantee and right inside a `//` line, where quoting is not the issue and a line break is: a `//` comment ends at the first one, so an account name holding a line break left the rest of the sentence standing as a statement and cost the whole script exactly as an apostrophe did. A new `SingleLine` helper (:669) replaces each line break in those two values with a space, with a remark at the site saying why a comment needs this where a literal does not.

**`tests/DAE.Server.Tests/StateScriptRoundTripTest.cs`** — one new case, four lines added to an existing one, and `DeviceUsers` added to the fixture's `SecurityTables` list (details below).

**`docs/migration-notes/catalog-and-libraries.md` and `tools/docs-migration-notes/pages.tsv`** — one entry and its ledger line.

## Tests

| Test | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptCarriesSecurityValuesContainingApostrophes` | The reproduction, as a round trip: a source server gets an account whose login name (`O'Hara`) **and** display name (`J. O'Brien`) hold an apostrophe, with a password, a membership of a role, a right of its own, and a device login on `System.Temp` whose device login name (`dev'id`) and connection parameters (`Param=O'Brien`) hold one too; the state script is exported and replayed into a second server, and all five security tables are compared whole. One case covers four of the five statements at once, which is how the defect actually presents — any one bad apostrophe costs the entire replay. |
| `StateScriptRoundTripTest.StateScriptDropsARightAssignmentThatAuthorizesNothing` (extended) | The second arm. The case now also creates an account whose login name holds a CR LF and grants it the same non-existent right, and asserts the exported comment is the one line `// Not carried forward: the grant of right General.NoSuchRight0000009999Execute to user 'n l' - the catalog has no right of that name.` — i.e. the name is flattened and the sentence does not break out of its comment. Its existing guard was widened to assert the dead row was written to `UserRightAssignments` as well as to `RoleRightAssignments`, so a failure cannot be the row simply not existing. |

No other test was added. The quoting itself is `D4TextEmitter.EmitValueExpression`'s and is already exercised by every emitted statement in the suite; `OperatorCallStatement` is one call shape.

**`DeviceUsers` was added to the fixture's `SecurityTables` array**, because the new case needs it and the script has always been responsible for carrying it. That widens the existing `StateScriptReplayedIntoAnotherServerReproducesSecurity` case too, where both servers hold no device logins and the comparison is of two empty tables — harmless, and the right place for the table to be listed. The class remark's "the four security tables" is now "five". `NumberingFreeSecurityTables`, which the renumbered case uses, is untouched.

**Both new assertions were confirmed to fail before the change.** The five statements and the comment flattening were temporarily put back to their formatted form, the solution rebuilt, and the two cases run: `StateScriptCarriesSecurityValuesContainingApostrophes` failed at the replay with `Alphora.Dataphor.DAE.Language.SyntaxException : Syntax error near ", ". ... "," or ")" expected.`, and `StateScriptDropsARightAssignmentThatAuthorizesNothing` failed on the one-line assertion. The fix was then restored from a byte-exact copy taken beforehand, rebuilt and re-run green.

### Commands run

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CliCatalogCommandTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Security|Name=SecurityLibrary"
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
```

19 + 2 passed, nothing failed, nothing skipped. The three fixtures are every test in the tree that mentions `ScriptServerState` or `--server-state`; the two coverage scripts are the security area's. No pre-existing failure was met.

## What the export actually changed, measured

The by-hand check the fix ticket asked for, since no test compares the script's *text*. A scratch instance was built over an empty library directory with the fix ticket's own reproduction script (two accounts with an apostrophe between them, a role membership each, a right each, and a device login with an apostrophe in two of its values), a state script was exported from it, the five statements were reverted, the solution rebuilt, and a second script exported from **the same catalog**:

```
dataphor.exe d4 run setup.d4 --in-process --instance AposScratch --library-directory <empty> --instance-directory <temp>
dataphor.exe catalog export --server-state --output-file <path> --in-process --instance AposScratch ...   (DATAPHOR_INSTANCE_DIRECTORY = the same temp folder)
```

113,194 characters before, 113,200 after. Of 1,206 statements over 1,221 lines, **5 lines differ and the difference is 6 apostrophes**:

```
< CreateUserWithEncryptedPassword('o'brien', 'Plain Name', 'EAS76njXP/CyihJBLAqYctE=');
> CreateUserWithEncryptedPassword('o''brien', 'Plain Name', 'EAS76njXP/CyihJBLAqYctE=');
< CreateDeviceUserWithEncryptedPassword('obrien', 'System.Temp', 'dev'id', 'EMwZQ3ETeBG3DXoxq0tgtc4=', 'Param=O'Brien');
> CreateDeviceUserWithEncryptedPassword('obrien', 'System.Temp', 'dev''id', 'EMwZQ3ETeBG3DXoxq0tgtc4=', 'Param=O''Brien');
< AddUserToRole('o'brien', 'General.AposReaders');
> AddUserToRole('o''brien', 'General.AposReaders');
< GrantRightToUser('System.CreateTable', 'o'brien');
> GrantRightToUser('System.CreateTable', 'o''brien');
```

(the fifth differing line is the second `CreateUserWithEncryptedPassword`, whose display name is `J. O'Brien`). Nothing else moved — not the operator called, the argument order, the `, ` between arguments, the `;` and CRLF, the section comments, the blank lines, nor the order of the blocks. That is the whole basis for saying a script over values with no apostrophe in them is byte for byte what it was.

## What to look at

- **`OperatorCallStatement`'s remark claims no value reaching it is ever null.** The reasoning is in the remark: `Schema.User` and `Schema.DeviceUser` coerce a null to `String.Empty` in their property setters (`src/engine/DAE/Schema/Security.cs:314` and `src/engine/DAE/Schema/Device.cs:2083`), and the two values read straight off a cursor (`AddUserToRole`'s account and role) are key columns. A `ValueExpression` over a null would emit nothing at all rather than `''`, so if that reasoning is wrong the failure is a silent `AddUserToRole(, 'X')`. Worth a second read.
- **`SingleLine` flattens the right name as well as the grantee**, though a right name is `Name`-typed today and so cannot hold a line break. That is deliberate — the same reason the method should not contain a hand-quoted literal at all — but it is one call that nothing can exercise.
- **The migration-note entry's `Look for` cell names two operators the entry's own prose does not** (`CreateUserWithEncryptedPassword`, `CreateDeviceUserWithEncryptedPassword`). That is the intended shape per `tools/docs-migration-notes/README.md`: they are the literal strings a *stored script* contains, which is what a deployment greps. Both are confirmed to exist — they are in the export above.
- **The page is at 3,923 of its 4,000 words** after the entry (`python tools/docs-size-check/check_size.py`, 2026-12-13; 3,703 before). The next entry that belongs on `catalog-and-libraries.md` has 77 words of room and will have to cut a child first. That is a measurement for whoever arrives next, not a change this ticket should make.

## Known gaps

- **The `SetEncryptedPassword` arm is not covered by any test.** It fires only for the administrator and only where the administrator has a password, and `TestServerInstance.Connect` always logs in as `Admin` with an empty one — so setting that password would make the replay change the target's administrator password and lock every later assertion out of the target server. The arm was exercised by hand only to the extent that it compiles and emits through the same helper as the other four; neither of its values (the administrator's own account name and a base64 password) can hold an apostrophe, so nothing about the defect reaches it. If you want it covered, the shape is a single-server case that sets the password, exports, asserts the line and does not replay.
- **No test compares the script's text**, by design — the round-trip comparison is of the catalogs. The byte-identity claim above rests on the by-hand export diff, and a future change to these statements will not be told by any test that it changed the script's shape.
- **The by-hand export used an empty library directory**, not a copy of the layout's `Libraries`. The security half of the script is a function of the catalog's accounts, roles and rights, none of which a library adds, and the 1,206 statements include the whole of registration's own role right assignments — but a run over the five-library sample set was not repeated here (the fix ticket measured that set at 1,351 object right assignments).
- **`tools/docs-migration-notes/README.md` quotes "324 entries over 30 pages"** where the checker now reports 338 on 32. It was already stale before this ticket (it is dated 2026-12-12) and this entry makes it one further out. Left alone: the README's own text tells a reader to re-measure rather than quote, and refreshing a dated snapshot is outside this diff.

## Review findings

- No tripwires were parked. Nothing conditional came up: the two concerns a future reader needs are unconditional and are written at their sites — why these statements are emitted rather than formatted (the comment above `// Users`, and `OperatorCallStatement`'s remark) and why the dropped-assignment comment flattens its values where a literal is quoted instead (`DroppedAssignmentComment`'s remark).
