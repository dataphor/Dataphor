description: An apostrophe in an account's name, or in the details of a database login, used to make the database's own export script impossible to replay — a rebuild applied nothing at all, not even the statements before the broken one. The export now quotes those values properly, and a test proves a rebuild carries them.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md
repro: verified
----
# Complete: an apostrophe in a user name breaks the rebuild script

## What shipped

`Server.SaveSecurity` wrote five of its statements by formatting values into the script text between apostrophes, so an account whose login name or display name held an apostrophe - or a device login whose name or connection parameters did - exported a server-state script that could not be replayed at all. The replay cost was total rather than per statement, because a client parses a whole script before running any of it: the server settings, the device settings and every statement before the broken one were applied as well, which is to say not at all. The export itself succeeded and reported its character count as usual, so nothing said anything was wrong until a rebuild.

`ticket(implement): bug-an-apostrophe-in-a-user-name-breaks-the-rebuild-script` builds those five statements as a syntax tree and lets `D4TextEmitter` write them, which doubles an apostrophe in a string literal as the language requires. One helper serves all five:

```csharp
private static string OperatorCallStatement(string operatorName, params string[] arguments)
```

The call sites are `SetEncryptedPassword`, `CreateUserWithEncryptedPassword`, `CreateDeviceUserWithEncryptedPassword`, `AddUserToRole` and the standalone-right arm of `RightAssignmentStatement`. No hand-quoted literal is left in the method; the four `AppendFormat` calls still in `Server.cs` are in `SaveServerSettings` and carry only numbers.

The same method had a second way to lose a script, through the `//` comment it writes in place of a right assignment that authorizes nothing. A line comment ends at the first line break, so an account name holding one left the rest of the sentence standing as a statement and cost the script exactly as an apostrophe did. `DroppedAssignmentComment` now passes its grantee and right through a new `SingleLine` helper.

The migration-note entry is on `docs/migration-notes/catalog-and-libraries.md`, with its `pages.tsv` line.

## Tests

| Test | What it verifies |
|---|---|
| `StateScriptRoundTripTest.StateScriptCarriesSecurityValuesContainingApostrophes` | The reproduction as a round trip: a source server gets an account whose login name (`O'Hara`) and display name (`J. O'Brien`) hold an apostrophe, with a password, a role membership, a right of its own and a device login on `System.Temp` whose device login name (`dev'id`) and connection parameters (`Param=O'Brien`) hold one too; the state script is exported, replayed into a second server, and all five security tables are compared whole. One case covers four of the five statements, which is how the defect presents - any one bad apostrophe costs the entire replay. |
| `StateScriptRoundTripTest.StateScriptDropsARightAssignmentThatAuthorizesNothing` (extended) | The comment arm. The case also creates an account whose login name holds a CR LF, grants it the same non-existent right, and asserts the exported comment is one line. Its existing guard was widened to assert the dead row reached `UserRightAssignments` as well as `RoleRightAssignments`. |

`DeviceUsers` was added to the fixture's `SecurityTables` array, which the new case needs and which the script has always been responsible for carrying; that widens the two-servers-from-nothing case as well, where the comparison is of two empty tables.

Both new assertions were confirmed by the implement stage to fail before the change - the statements were put back to their formatted form, rebuilt and run, and the apostrophe case failed at the replay with `SyntaxException : Syntax error near ", "`.

## Review findings

### Checked and sound

- **The emitted text is byte for byte what the format strings wrote.** `Emitter.EmitCallExpression` writes the identifier, `(`, the arguments separated by `", "`, and `)`; `D4Emitter.EmitExpressionStatement` adds no terminator; so `OperatorCallStatement`'s own `";\r\n"` reproduces the old statement exactly, with no indent at emitter depth zero. That is the static half of the implement stage's by-hand export diff over a real catalog (113,194 characters before, 113,200 after, 5 lines differing by 6 apostrophes), which this pass read rather than repeated. It is what the migration note's compatibility claim rests on, so it was worth confirming from the emitter as well as from the measurement.
- **The remark's claim that no value reaching `OperatorCallStatement` is ever null holds, and the failure it guards against is real.** `Schema.User.ID`, `.Name` and `.Password` and `Schema.DeviceUser.DeviceUserID`, `.DevicePassword` and `.ConnectionParameters` each coerce a null to `String.Empty` in their setters; `AddUserToRole`'s two values are key columns. And the consequence is as stated: `TokenType`'s zero value is `Unknown` (`src/engine/DAE/Language/Lexer.cs:13`), whose `EmitValueExpression` arm formats the value with no quotes at all, so a null really would emit `AddUserToRole(, 'X')` rather than `''`. The reasoning was verified rather than taken on trust because that failure mode is silent at the export. It is left as it stands: a `?? String.Empty` would turn a corrupt catalog into a statement that creates an account with no name, where today it fails loudly, and the remark is the right record of the choice.
- **`SingleLine` has no gap.** `Lexer.SkipLineComments` ends a `//` comment at `'\n'` and nothing else (`src/engine/DAE/Language/Lexer.cs:405`), so replacing `\r\n`, `\r` and `\n` covers every case; the bare `\r` is belt and braces. No other character - no form feed, no Unicode line separator - ends a line comment, so no value can escape the comment it sits in.
- **The diff leaves no unquoted literal anywhere in the state script.** `SaveServerSettings` formats four numbers; `SaveDeviceSettings` and `SaveSystemDeviceSettings` emit a `Block`; the object-anchored arm of `RightAssignmentStatement` goes through `D4Emitter.EmitRightStatementBase`, which doubles the apostrophe for a user and for a group grantee (`src/engine/DAE/Language.D4/D4Emitter.cs:4652`, `:4662`) and emits a role grantee as an identifier; `Schema.Library`'s tag emitter already doubles both halves of a tag.
- **The new test asserts the values and not only that the script parses.** `ServerCatalogDevice` exposes `Users` as `ID, Name` and `DeviceUsers` as `User_ID, Device_Name, UserID, ConnectionParameters` (`src/engine/Server/Device.Catalog/ServerCatalogDevice.cs:222`, `:368`), so all four of `O'Hara`, `J. O'Brien`, `dev'id` and `Param=O'Brien` are inside the whole-table comparison rather than merely implied by the replay succeeding.
- **No test was cut.** Each of the three changes pays for itself: the apostrophe case is the reproduction, the CR LF arm is the reproduction of the second half, and `DeviceUsers` is a table the script carries and nothing compared.

### Fixed in this pass

- **`docs/modernization-plan.md` still said the fixture "compares all four security tables row for row"**, which this diff made five. Corrected. The same paragraph is where each closure in this chain of state-script defects is recorded - the role-assignments fix and the operator-rights fix each added one - and this ticket had not been recorded there, so it is now, and the paragraph's closing sentence names `bug-a-rebuild-still-loses-role-permissions-on-operators` where it said "that ticket", which the inserted sentence would otherwise have made ambiguous.
- **The in-body comment above `// Users` restated `OperatorCallStatement`'s remark almost sentence for sentence** - the O'Brien example and the parse-the-whole-script consequence appeared in both, a hundred lines apart. Trimmed to the rule it is there to state, that every statement this method writes is emitted rather than formatted, with the why left at the one site that owns it.

### Looked for and not found

- **No class-level invariant to file.** Formatting a value into a D4 literal by hand does happen elsewhere - `src/windows/Dataphoria`, `src/client/Frontend.Client/Pipe.cs`, `src/hosts/Cli/LibraryCommands.cs` - but every value at those sites is a library, document or catalog object name, and `Frontend.Documents` declares both of its name columns `Name`-typed, so they are identifiers that cannot hold an apostrophe. `LibraryCommands` quotes through its own `Quoted` helper and `Debugger.cs` doubles by hand. There is no second reachable instance, so there is no rung 1-3 invariant worth a `debt-` ticket and nothing was filed.
- **No major finding, so no ticket was filed** - not for want of looking: the diff was read against the happy path, the four values that can hold an apostrophe, the two that cannot, the null path, the line-comment path and the text-identity claim, and each held.
- **No tripwire was parked.** The two facts a future reader of this method needs are unconditional and are already written at their sites by the implement stage (why these statements are emitted rather than formatted; why the dropped-assignment comment flattens its values where a literal is quoted). The one conditional thing this pass measured - `docs/migration-notes/catalog-and-libraries.md` stands at 3,923 of its 4,000 words, so the next entry belonging on it has 77 words of room and will have to cut a child page first - needs no comment: `python tools/docs-size-check/check_size.py` refuses the commit that exceeds the cap, and `tools/docs-migration-notes/README.md` already tells readers to re-measure rather than plan against a quoted figure.
- **Nothing in the code carried an accepted-tradeoff `NOTE:`** that this pass's findings would have had to respect.

### Gaps carried forward

- **The `SetEncryptedPassword` arm is covered by no test.** It fires only for the administrator and only where the administrator has a password, and `TestServerInstance.Connect` always logs in as `Admin` with an empty one, so setting it would change the target's administrator password on replay and lock every later assertion out. Neither of its two values - the administrator's account name and a base64 password - can hold an apostrophe, so nothing about this defect reaches it. The shape that would cover it is a single-server case that sets the password, exports, asserts the line and does not replay.
- **No test compares the script's text**, by design: the round trip compares catalogs. The byte-identity claim rests on the implement stage's by-hand export diff and on the emitter reading above, so a future change to the shape of these statements will not be caught by the suite.
- **An account's password is not value-asserted.** The `Users` catalog table exposes `ID` and `Name` only, so a mangled password would show up as a failed parse on replay rather than as a differing row.
- **The by-hand export measurement used an empty library directory**, not the five-library sample set, whose 1,351 object right assignments the fix ticket measured but which was not re-exported here.
- **`tools/docs-migration-notes/README.md` quotes "324 entries over 30 pages"** where the checker now reports 338 on 32. It was stale before this ticket; the figure is explicitly dated in the file and the surrounding text tells readers to re-measure, so it is left alone rather than refreshed by every ticket that adds an entry.

## Commands run

Build first, then one set of tests one ring wider than the implement stage's, run once:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~SystemRightRegistrationTest|FullyQualifiedName~AdministratorPasswordWarningTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~ServerLinkUserRollbackTest|FullyQualifiedName~DeviceRequiresAuthenticationTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Security|Name=SecurityLibrary|Name=ServerLink"
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
python tools/docs-link-check/check_links.py
```

58 passed in 3 m 49 s and 3 passed in 21 s; nothing failed, nothing skipped. The fixtures are the implement stage's three plus the neighbouring security and catalog-store ones a regression in `SaveSecurity` or its callers would show up in; the coverage scripts are the security area's, plus `ServerLink`, which creates an account and runs a block as it. 60 documentation pages are under their caps, 338 migration-note entries have no errors, and 4,288 documentation links resolve. Only a comment was edited after the test run; the solution was rebuilt afterwards with 0 errors. No pre-existing failure was met.
