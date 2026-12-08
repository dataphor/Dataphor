description: Permissions on a stored routine are written into the export script under a name that only means something in the database they were created in, so rebuilding a database from its own scripts silently drops them - including a permission an administrator took away. Write those statements so they name the routine instead of the name, and fail loudly when the routine is not there.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/StateScriptRoundTripTest.cs, docs/users-guide/security.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: hard
----
## What is wrong

Every catalog object the server protects gets a set of rights named after it: a table `Employee` gets `EmployeeSelect`, `EmployeeInsert` and so on. For an **operator** - a stored routine - the object's own catalog name is not the name the developer wrote. The server appends the identifier it gave the object, so an operator declared `Probe` is named `General.Probe0000002236` and its execute right `General.Probe0000002236Execute`. Those identifiers are handed out as objects are created, so the same declaration in a catalog with a different history gets a different number.

Right assignments - the rows of `RoleRightAssignments` and `UserRightAssignments` that say which account or role has which right - are stored by right *name*. So an assignment on an operator means something only in the catalog it was made in, and the rebuild workflow ([catalog-group.md](../../docs/architecture/command-line-tools/command-groups/catalog-group.md)) - export the catalog as scripts, replay the scripts into a new catalog - carries it across as a statement naming a right the new catalog has not got. Neither `GrantRightToRole` nor `RevokeRightFromRole` refuses such a statement: each writes a row nothing will ever consult, and the administrator's decision is not applied. The direction that matters is the revoke: a library's own registration script re-runs on the new catalog and re-grants what it granted originally under the new numbering, so the role comes back holding a right that was deliberately taken away from it, and nothing says so.

## The reproduction, run end to end (2026-12-07, in-process engine, Debug, through `dataphor d4 run --in-process`)

Two catalogs built from nothing, the second with one extra table created in an earlier run so that its object numbering is shifted:

| | catalog A (the exporting one) | catalog B (the rebuilt one) |
|---|---|---|
| the same `create operator Probe(const AValue : Integer)` | `General.Probe0000002236` | `General.Probe0000002241` |
| `grant usage on Probe(const Integer) to role Reporters` | granted | granted |
| then `revoke { Execute } on Probe(const Integer) from role Reporters` | revoked | - |
| a member of `Reporters` asked `UserHasRight(…, '<that catalog's own Probe execute right>')` | **False** | **True** |

A's `ScriptServerState()` is 1,188 statements. Replaying it into B reported `Statement executed successfully` 1,188 times and left B holding **two** rows for the role: `General.Probe0000002236Execute` revoked (a right B has not got) and `General.Probe0000002241Execute` still granted. The member's answer in B stayed `True`. That is the defect: the rebuilt catalog has different permissions from the catalog it was taken from, and the rebuild said nothing.

The scale, measured on the same catalogs: 1,186 role right assignments, of which 969 carry an object identifier in the right name - 734 on operators a script declared and 235 on operators the server generated for scalar types (representation selectors and accessors such as `System.Boolean.WriteValue`). The other 217 are system rights and table and view rights, whose names carry no number and which do replay correctly. `Rights` held 3,776 rows, 16 of them standalone rights (`Catalog_Object_ID` of -1) and the rest object rights.

## The one place that must change

`Server.SaveSecurity` in [src/engine/Server/Server/Server.cs](../../src/engine/Server/Server/Server.cs) decides the form the four right-assignment statements take, and it is the only place that does. Both the account block and the role block go through the one helper, `SaveRightAssignments`, so one change covers accounts and roles together. The two `NOTE:` comments at the role block record what was known before this ticket and are replaced by it.

## The fix: name the object, not the right

D4 already has the statement form that resolves the object in the catalog the statement is replayed into. `grant`/`revoke`/`revert` take an optional `on <catalog object specifier>`, and with a right list the compiler forms the right name as `<the object it resolved>.Name + <suffix>` ([`Compiler.CompileSecurityStatement`](../../src/engine/DAE/Compiling/Compiler.cs), the `RightSpecifierType.List` branch). So the exported statement becomes

```
revoke { Execute } on .General.Probe(const System.Integer) from role .General.Reporters;
grant { Select, Insert } on .General.Employee to role .General.Reporters;
grant { Execute } on .System.Add(var list, const generic) to user 'Clerk';
```

and a replay into any catalog produces that catalog's own right name. A standalone right - one whose `Rights` row has `Catalog_Object_ID` of -1, which is every `System.*` server right and every right an application made with `create right` - keeps today's operator-call form, because its name is author-given and already stable.

**Everything this form needs was measured in catalog B** (the renumbered one), by hand:

- The object-anchored revoke resolved `Probe` by signature, wrote `General.Probe0000002241Execute`, and the role member's answer became `False` - the defect's exact cure.
- Every right suffix in `Schema.RightNames` is emittable in the right list. `Select`, `Insert`, `Update`, `Delete`, `Alter`, `Drop`, `Read` and `Write` are reserved words in D4 only in their lower-case spelling (`ReservedWords.Contains` compares with ordinal equality over a table of lower-case strings), and `RightNames`' suffixes are all capitalised, so `revoke { Delete, Insert, Update } on .General.Shifter from role .General.Reporters` parses and applies. The List branch of the compiler has no table of allowed suffixes, so the mechanism is suffix-agnostic; `Execute`, `Select`, `Alter` and `Drop` were each run.
- Both grantee kinds work: `to role .General.Reporters` (a rooted qualified identifier) and `to user 'ProbeUser'` (a string literal). Role names in `RoleRightAssignments.Role_Name` are already fully qualified, so rooting them is all that is needed.
- Every object kind that owns rights resolves: an operator by name and signature, a table variable, a scalar type (`grant { Alter, Drop } on .General.ProbeType`). Only `Schema.Operator`, `Schema.TableVar`, `Schema.ScalarType`, `Schema.Device`, `Schema.Reference`, `Schema.CatalogConstraint` and `Schema.Role` override `GetRights()`, and of those only the operator's catalog name embeds an identifier.
- **Operand modifiers matter and must be emitted.** `SignatureElement.Equals` distinguishes `var` from everything else, so `.System.Boolean.WriteValue(var System.Boolean, const System.Boolean)` does *not* resolve where the operands are not `var`, while `const` and no modifier are interchangeable. Shipped libraries declare operators with `var` operands (`Frontend.Applications_DefaultDescription(var ARow : …)`), so the specifier must carry each operand's own modifier - which is exactly what `Schema.Operator.EmitDropStatement` already does.
- **The structural and generic operand types round-trip.** 140 of the 969 operator assignments are on operators whose operands are generic or structural. Each of the emitter's forms for them parses back and resolves: `generic` (`GenericTypeSpecifier`), `list` for a generic list, `list(System.String)` for a typed one, `generic row`, `generic table`, `generic cursor`. Overload resolution stays exact - `.System.Columns(const generic row)` resolved to object 2058 and `.System.Columns(const generic table)` to 2059 - because `Compiler.ResolveOperatorSpecifier` builds its binding context with `isExact: true`.
- **An object that is not there fails the statement loudly**, which is the second thing this ticket owes. `revoke { Execute } on .General.Missing(const System.Integer) from role …` reports *Unable to resolve operator reference ".General.Missing" with signature "(System.Integer)"*, and a wrong signature on a real name reports the same. That is a behaviour change for a replay - see *What a deployment will notice* - and it is the intended one: a rebuild that stops and names the statement is right where a rebuild that quietly produces different permissions is the defect.

### Reading the object out of the assignment

`Rights` carries `Catalog_Object_ID`, and a **left** join is what exposes both the object rights and the assignments whose right has no `Rights` row at all. Measured against catalog B, which holds one of those inert rows:

```
RoleRightAssignments left join (Rights rename { Name Right_Name }) { Role_Name, Right_Name, IsGranted, Catalog_Object_ID }
UserRightAssignments left join (Rights rename { Name Right_Name }) { User_ID,   Right_Name, IsGranted, Catalog_Object_ID }
```

returned the live rows with their object identifier and the inert row with `Catalog_Object_ID` nil. An inner join would have dropped the inert row silently, which is the one thing this ticket must not do. Note that `SaveRightAssignments` reads its columns by position (`row[0]`, `row[1]`, `row[2]`), so the projection above has to be explicit and the helper updated to the four columns.

The suffix is the remainder of the right name after the object's name. That derivation is total: over the probe catalog's 3,760 object rights, every single one started at position 0 with its object's `Name` and ended in one of exactly fourteen suffixes (`Alter`, `AlterStore`, `CreateStore`, `Delete`, `Drop`, `DropStore`, `Execute`, `Insert`, `MaintainUsers`, `Read`, `Reconcile`, `Select`, `Update`, `Write`) - which is `Schema.RightNames`' suffix set exactly, and is what `CatalogStore.InsertPersistentObject` guarantees by writing `GetRights()` verbatim.

### The three cases the helper has to split

| the assignment's right | what to emit |
|---|---|
| `Catalog_Object_ID` is -1 (a standalone right) | today's `GrantRightToUser`/`RevokeRightFromUser`/`GrantRightToRole`/`RevokeRightFromRole` call, unchanged |
| `Catalog_Object_ID` names an object that resolves | `grant`/`revoke` with `on <specifier>` and the one suffix in the right list |
| `Catalog_Object_ID` is nil, or names an object that does not resolve | a comment naming the right and the grantee, and nothing executable |

The third case is the inert rows this defect has already written into deployed catalogs. They authorize nothing where they are, so carrying them forward would only pass the junk to the next generation - which is the second effect the original report named, each export adding its predecessor's dead rows. Dropping them with a comment is a cleanup, not a loss, and it is what keeps a rebuilt catalog's security tables a true picture. Dropping an object already deletes its rights and their assignments (`CatalogStore.DeletePersistentObject`), so the only way to reach this case is a row that was already inert.

### Shapes

A private helper in `Server.cs` is enough and adds no public surface - `Schema.Operator.Operands` and `Operand.DataType.EmitSpecifier` are already public. Prefer that to a new virtual on `Schema.CatalogObject`, which an extension could notice and which would owe its own migration note.

```csharp
// in Server, beside SaveRightAssignments
private static D4.CatalogObjectSpecifier GetObjectSpecifier(Schema.CatalogObject objectValue)
// for a Schema.Operator: ObjectName = Schema.Object.EnsureRooted(OperatorName), IsOperator = true,
//   one FormalParameterSpecifier per operand carrying operand.Modifier and operand.DataType.EmitSpecifier(EmitMode.ForCopy)
// for anything else:      ObjectName = Schema.Object.EnsureRooted(Name)
```

The statement text comes from the emitter rather than from hand-built strings: `new D4TextEmitter().Emit(statement)`, as `SaveDeviceSettings` does. A lone statement emits without its terminator - `D4Emitter` adds `;` only inside a `Block` - so append `";\r\n"`, keeping `SaveSecurity`'s existing CRLF and its section comments.

## What a deployment will notice

Three things, and all three belong in the migration note.

- **The statements change form.** A stored state script is a file a deployment keeps; the next export writes `grant { … } on … to role …` where the last one wrote `GrantRightToRole('…', '…')`. Nothing has to be converted - an old script still replays, because the four operators are unchanged - but a deployment that greps its stored script for `GrantRightToRole` will stop finding the object rights.
- **A replay can now fail where it used to succeed.** The new form resolves its object at compile time, so a state script replayed into a catalog that has not yet created the object the assignment is about stops with that statement's own error instead of writing an inert row. In the rebuild workflow the libraries are registered and the per-library scripts replayed before the state script, so the ordinary order is fine; a hand-written rebuild that replays the state script first has to be reordered.
- **The script grows.** Measured over the probe catalog's 969 operator assignments by composing the text from the `Operators` table's own `OperatorName` and `Signature`: about 84,000 characters in the new form against about 76,800 in the old, so roughly a tenth larger - and the real emitted text is larger again by the four or six characters of each operand's `var ` or `const ` prefix, which the `Signature` column does not carry, so expect about a fifth. The longest signature in that catalog was 122 characters, so no row type blows up. The state script was already about 87 kB for the same reason the existing note gives.

`docs/users-guide/security.md` carries the warning this defect earned, the paragraph beginning *"An operator's rights are named for the catalog it was created in"* (around line 219). Its first two sentences stay true - the name still carries the identifier - but the advice to re-apply operator grants by hand after a rebuild must go, replaced by a sentence saying the state script names the object so the assignment survives, and that a replay into a catalog missing the object stops and names the statement.

`docs/migration-notes/catalog-and-libraries.md` already holds the entry for the role-rights half of this work, whose last paragraph states this hole as a remaining limitation. Add a new entry for this change on the same page and correct that stale paragraph to point at it by name rather than leaving the record contradicting itself. Editing a `Change` cell changes its hash, so `tools/docs-migration-notes/pages.tsv` needs the new key for the edited entry and a line for the new one; `python tools/docs-migration-notes/check_notes.py` reports both. The page was 2,858 words of its 4,000 when this was written, so there is room - re-measure with `python tools/docs-size-check/check_size.py` rather than trusting that figure. `Look for` terms for the new entry: the literal strings a stored script or a rebuild script would contain - `ScriptServerState`, `--server-state`, `GrantRightToRole`, `RevokeRightFromRole`.

## The test

`tests/DAE.Server.Tests/StateScriptRoundTripTest.cs` is the fixture to grow, and its own remarks already name this ticket as what it cannot see. Its existing case builds both servers from nothing, so they number their objects identically and its whole-table comparison holds; leave that case as it is and add a second one that shifts the target's numbering.

The shift has to be made the way the reproduction made it, and this is the trap: creating an extra table in the *same* run as the operator did **not** move the operator's identifier, because compiling the statements of a run moves the generator too and the two scripts happened to land on the same number. What worked was creating the extra object in an **earlier** run against the same instance directory, so that the identifier the catalog store persists is higher before the operator is declared. In process, the equivalent is to create the shifting object, stop the target server and start it again before declaring the operator - `StoreRebuildWorkflowTest` next door is the worked example of stopping and starting one `TestServerInstance`. The case must assert that the numbering really did diverge before it asserts anything else, so that a future change to identifier allocation turns this case into a failure rather than into a pass that proves nothing.

Then replay the **whole** state script, not a hand-made statement: the 969 operator statements a bare catalog's script carries are the corpus that exercises every operand type form the engine ships, so an emitter form that cannot be parsed or resolved fails here loudly. Assert that the replay raised nothing, and compare the two catalogs' security tables **keyed independently of the numbering** - a right whose `Rights` row has an object is described by that object's stable identity (an operator's `OperatorName` with its `Signature`, any other object's `Name`) plus the suffix, and a standalone right by its own name. Compute the key in C# from `RoleRightAssignments`, `UserRightAssignments`, `Rights` and `Operators` rather than in D4; the existing `ReadTable` helper is the shape to follow. Finish with the behavioural assertion the reproduction used, which is the one a reader believes without reading the key logic: a member of the role is denied the operator's execute right in the rebuilt catalog, as it is in the exporting one.

One test per behaviour, so this is one new case. Do not add a case for the loud-failure path unless it is cheap on this fixture: it is one `Assert.Throws` over a replay of a state script naming an object the target has not got, and it pins the second requirement of the ticket.

## Not in scope

Making an operator's catalog name stable is not, and neither is renaming rights: `Rights`, `RoleRightAssignments` and `UserRightAssignments` are catalog tables an application queries and the generated names are in documents and scripts in the field, so that is a compatibility break needing its own decision. Making `GrantRightToRole` and the other three refuse a right that does not exist is also not: an old state script has to keep replaying, and those operators are what replays it. Recording which right assignments an administrator made rather than registration - the provenance column the existing `NOTE:` at the role block proposes, which is what would let the script shrink - stays where it is.

## TODO

- Read `Server.SaveSecurity` and `SaveRightAssignments` in `src/engine/Server/Server/Server.cs`, and the `RightSpecifierType.List` branch of `Compiler.CompileSecurityStatement`, before changing anything.
- Change the two cursor expressions to the left-join projections above, and `SaveRightAssignments` to read the four columns by their new positions.
- Add the private `GetObjectSpecifier` helper, and emit the three cases in the table above through `D4TextEmitter`, keeping `SaveSecurity`'s CRLF line endings and its section comments.
- Replace the second of the two `NOTE:` comments at the role block, which describes the defect as open; keep the first (the one about emitting every row and about provenance) and keep its reasoning intact.
- Grow `StateScriptRoundTripTest` with the renumbered case described above, asserting the numbering diverged, that the replay raised nothing, that the security tables agree under a numbering-independent key, and that the role member is denied the operator's execute right in the rebuilt catalog.
- Update the paragraph in `docs/users-guide/security.md` that tells an administrator to re-apply operator grants by hand.
- Add the migration-notes entry on `docs/migration-notes/catalog-and-libraries.md`, correct the stale paragraph of the existing role-rights entry, update `tools/docs-migration-notes/pages.tsv`, and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Preserve each file's tabs, CRLF endings and byte-order-mark state.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set and name the filters in the handoff: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CliCatalogCommandTest|Name=Security|Name=SecurityLibrary"`.
