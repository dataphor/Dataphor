description: Nothing checks that the code examples in the documentation name things the product actually has, so examples naming a plug-in class that does not exist have stayed published for years; this adds a build check that catches them and fixes the eight pages it finds.
prereq: debt-registered-class-inventory
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-d4-check/check_d4.py, tools/docs-d4-check/test_check_d4.py, tools/docs-d4-check/README.md, .github/workflows/docs.yml, tests/goldens/registered-classes.txt, docs/contributing/writing-docs.md, AGENTS.md, docs/reference/system-library/operators/System.CreateDeviceUser.md, docs/reference/system-library/operators/System.ChangeDeviceUserPassword.md, docs/reference/system-library/operators/System.CreateDeviceUserWithEncryptedPassword.md, docs/reference/system-library/operators/System.DeviceUserExists.md, docs/reference/system-library/operators/System.DropDeviceUser.md, docs/reference/system-library/operators/System.SetDeviceUserID.md, docs/reference/system-library/operators/System.SetDeviceUserPassword.md, docs/reference/system-library/operators/System.SetDeviceUserConnectionParameters.md
difficulty: medium
----
# A documentation example that names a class the product does not have fails the build

There are **1,227 D4 code examples across 405 files** under `docs/` (counted 2026-12-13 by matching ```` ```d4 ```` fences: 797 in `reference/`, 386 in `developers-guide/`, 44 in `users-guide/`). Nothing looks inside any of them. The gates that exist check other things - `tools/docs-link-check` that links resolve, `tools/docs-size-check` that the architecture and migration-notes pages stay short, `tools/docs-migration-notes` that each entry keeps its `Look for` cell.

`bug-guide-examples-contradict-the-engine` found, by hand in one reading, four examples naming classes the engine does not register, one unterminated string literal that made a whole type definition unparseable, two tag values that had drifted from the engine's own text, and a selector call with an argument count no overload has. All of it had been published since 2007, and all of it was found because somebody happened to be reading those pages for an unrelated reason.

This ticket adds the one check that retires a whole class of that: **every plug-in class a D4 example names must be a class the product registers.** It is the cheap half of what the plan's WS8 section promises, and it is the half with no false alarms.

## The check

A D4 example that writes `class "System.MemoryDevice"` is naming a *registered class* - the same string an application writes, resolved by the engine against `ClassLoader.Classes` and against nothing else. `debt-registered-class-inventory` writes that list to `tests/goldens/registered-classes.txt` and keeps it true. This check reads the two and compares them.

**Resolution is not string equality.** A class name in an example may legitimately be unqualified: `docs/reference/libraries/PGSQLDevice.md` writes `class "PostgreSQLDevice"` where the registered name is `PostgreSQLDevice.PostgreSQLDevice`, and `SQLDevice.md` and `System.Diagnostics.IsSupported.md` write `class "MSSQLDevice"` for `MSSQLDevice.MSSQLDevice`. Those work, so an exact-string check would report three real pages as defects. The rule the engine uses, read out of `src/engine/DAE/Schema/Schema.cs`:1448-1626 and 1879-1895:

- `ClassLoader.GetClass` looks the string up with `RegisteredClasses.Contains` → `IndexOf(name)` → `InternalIndexesOf(name)`.
- That list is always *rolled over* - its secondary name index is built once the list passes 20 entries, and the System library alone registers 1,091 - so the rolled-over path is the only one that ever runs for class names. It indexes each registered name under every suffix of itself that begins at a qualifier boundary, and looks the query up literally in those indexes.
- **So a query resolves when it equals a registered name, or is a suffix of one beginning at a `.` boundary.** `MSSQLDevice` matches `MSSQLDevice.MSSQLDevice`; `Alphora.Dataphor.DAE.Device.MSSQL.MSSQLDevice.AlphoraMSSQLDevice` matches nothing, being longer than any registered name.
- A name beginning with `.` is *rooted* and matches exactly, after the dot is dropped. No example under `docs/` writes one today (checked), but the rule is cheap to implement and a page may grow one.
- Comparison is **case-sensitive**: the index is an ordinary string dictionary. Verified against a running engine - `class "system.memorydevice"` fails with *Class alias "system.memorydevice" not found.*
- **More than one match is also a failure**, not a pass: `IndexOf` raises *Ambiguous object reference* when two registered names share a suffix the example writes. None do today; report it with the candidate names if one ever does.

### What it reports, measured

Run over the whole tree on 2026-12-13, against the registered set of the 13 library folders that register without a database plus the System library (1,493 classes): **783 distinct class strings in D4 examples, 772 resolve, 11 do not, 0 are ambiguous.** The eleven are:

| Class string in the example | Pages | What it is |
|---|---|---|
| `Alphora.Dataphor.DAE.Device.Linter.LinterDevice,AlphoraLinterDevice` | 5 | the pre-2.x assembly-qualified form, naming a device that has never shipped from this tree |
| `Alphora.Dataphor.DAE.Device.Memory.MemoryDevice,Alphora.Dataphor.DAE` | 2 | the same form, for the memory device, which does ship |
| `Alphora.Dataphor.DAE.Device.MSSQL.MSSQLDevice.AlphoraMSSQLDevice` | 1 | the same form again, dotted rather than comma-separated |
| `Shipping.*` - eight names | 2 | real classes, registered by the `Sample.Shipping` sample library |

The `Shipping.*` eight are a false alarm of the measurement and not of the check: `Sample.Shipping` is one of the two libraries whose registration script starts a SQL Server device, so the measurement's engine could not load it, and the inventory `debt-registered-class-inventory` produces is built from the assemblies for exactly that reason and holds them. **With that inventory in place, the check reports the eight pages in the first three rows and nothing else.** That is a false-positive rate of zero with no allow-list - which is the reason to do this check and not the parse check below.

Verified against a running engine, so the report is a real defect and not a modelling artifact: `create device Test class "Alphora.Dataphor.DAE.Device.Memory.MemoryDevice,Alphora.Dataphor.DAE";` fails with *Class alias "Alphora.Dataphor.DAE.Device.Memory.MemoryDevice,Alphora.Dataphor.DAE" not found.* A reader who copies any of those eight examples gets that error on the second line.

## The eight pages, and what each becomes

All eight are in the *Using …* example block of a `docs/reference/system-library/operators/` page, never in the **Declarations** block - so `ReferenceSignatureGoldenTest`, which compares the declarations blocks with the catalog, is unaffected by the wording but must still be run, because the diff touches files it reads.

**The two memory-device pages** - `System.SetDeviceUserID.md`, `System.SetDeviceUserPassword.md` - need one line each: the class string becomes `System.MemoryDevice`. Verified end to end; the whole example then runs:

```d4
create device Test class "System.MemoryDevice";
CreateDeviceUser("Admin", "Test", "Admin", "secret");
SetDeviceUserID("Admin", "Test", "Administrator");
```

**The five Linter pages** - `System.ChangeDeviceUserPassword.md`, `System.CreateDeviceUser.md`, `System.CreateDeviceUserWithEncryptedPassword.md`, `System.DeviceUserExists.md`, `System.DropDeviceUser.md` - cannot be fixed by correcting a string, because there is no class string for a device this product does not have. `bug-reference-prose-names-unshipped-devices` already took the unshipped devices out of the prose of eleven other pages; these five examples are the same defect in example form. Move each to Microsoft SQL Server, which is the one shipped device for which a device user and a device password mean anything, keeping the example's shape and its user `JS1`:

```d4
CreateUser("JS1", "John Smith", "Password");
create device Sales
    class "MSSQLDevice.MSSQLDevice"
    tags { Server = "(local)", Database = "Sales" };
CreateDeviceUser("JS1", "Sales", "SYSTEM", "DevicePassword");
```

Verified: every one of the five corrected examples runs against a real engine with `MSSQLDevice` registered, including `DeviceUserExists("JS1", "Sales")` answering `True`, `DropDeviceUser`, and `EncryptPassword("DevicePassword")` returning `ENOq2MyVfW04WwuFthdVmu4=` - the value `System.CreateDeviceUserWithEncryptedPassword.md` already publishes, which is therefore right and stays. Creating the device needs no database: `create device` does not start it.

Two of those five need more than the device changed, and both are met at the lines this ticket is already editing:

- `System.CreateDeviceUserWithEncryptedPassword.md` calls `CreateDeviceUserWithEncrypedPassword` - one letter short of the operator the page itself declares. A reader who copies it gets an unresolved call.
- `System.ChangeDeviceUserPassword.md` passes the device *user id* where the operator's second operand is the old *password* (`ChangeDeviceUserPassword(ADeviceName, AOldPassword, ANewPassword)`), and changes the password of the current user rather than of the `JS1` the two lines above created. Verified: the published call fails with *DeviceUser "Admin" not found.* Make the example create the device user for the session's own user and pass the password it just set:

  ```d4
  create device Sales
      class "MSSQLDevice.MSSQLDevice"
      tags { Server = "(local)", Database = "Sales" };
  CreateDeviceUser("Admin", "Sales", "SYSTEM", "DevicePassword");
  ChangeDeviceUserPassword("Sales", "DevicePassword", "NewDevicePassword");
  ```

  Verified to run. The page's *Remarks* already say the operator "changes the password used to access the device for the current user", so the prose needs nothing.

**`System.SetDeviceUserConnectionParameters.md`** publishes an example that does not parse at all, beyond its class string: a stray `;` after the class clause followed by a brace-delimited list of quoted names, with `"DatebaseName"` misspelled and attribute names (`ServerName`, `DatabaseName`, `ConnectionParameters`) that the MSSQL device does not have - its settings are `Server`, `Database` and the rest, as `docs/reference/libraries/MSSQLDevice.md` records. Replace the whole block with one that runs:

```d4
create device MSSQL reconciliation { mode = { command }, master = server }
    class "MSSQLDevice.MSSQLDevice"
    tags { Server = "(local)", Database = "SP", ConnectionParameters = "maxpoolsize=200" };
CreateDeviceUser("Admin", "MSSQL", "Admin", "secret");
SetDeviceUserConnectionParameters("Admin", "MSSQL", "maxpoolsize=1000");
```

Verified with the `reconciliation` clause and the tags as written.

Anything else wrong on those eight pages that is not on a line this ticket touches is out of scope; say what you noticed in the handoff rather than widening the diff.

## The tool

`tools/docs-d4-check/check_d4.py`, named and shaped like its three siblings: Python 3, standard library only, no network, one findings line per problem, a summary line, exit 0 clean / 1 with findings / 2 for bad arguments.

```
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python -m unittest discover -s tools/docs-d4-check
```

- `ROOT` arguments default to `docs`, as `check_links.py`'s do.
- `--classes FILE` names the inventory. Required; a missing, unreadable or empty file is exit 2, never a pass - an empty inventory would make the check pass by checking nothing, which is the failure mode `check_links.py`'s `--installed-set` already guards against and says so in its README.
- Findings read `path:line: error: message`, paths repository-relative and forward-slashed, with the line of the `class "…"` inside the block, not the line of the opening fence. (The prototype behind the original measurement reported the fence, which cost a reader minutes on a long page; do better.)
- **Every finding in one run.** The value is the sweep, so do not stop at the first.

Write the fence extractor fresh in this tool rather than importing `check_links.py`. That module's fence handling is private and *skips* fenced blocks, where this tool wants their contents; the two want opposite things, and the one piece worth sharing - the slug rule - is already exported for the case that needed it. Match its fence definition, though: three or more backticks or tildes, closed by the same character at least as many times, an unclosed fence running to end of file. Read files as UTF-8 with or without a byte-order mark and handle CRLF, as the siblings do.

## Wiring

- A *D4 examples* step in `.github/workflows/docs.yml`, beside the three it already runs, with a comment saying what it checks and where the class list comes from.
- That workflow's `paths:` filter gains `tools/docs-d4-check/**` and `tests/goldens/registered-classes.txt`. The second is what makes this a two-sided gate: a documentation edit is caught by this workflow, and an engine change that removes a class is caught because `debt-registered-class-inventory`'s fixture regenerates the inventory, which re-runs this workflow against the pages. Neither workflow alone covers both directions - `build.yml` ignores `docs/**` on purpose and the docs workflow has no .NET.
- `docs/contributing/writing-docs.md` is where a human author learns the documentation gates; add this one, with the command, beside the two it already lists.
- `AGENTS.md`'s *Rules that are easy to break* carries one bullet per documentation gate (links, page size, migration notes). Add the fourth, in the same voice and the same length.
- No new workflow step for the tool's unit tests: `hygiene.yml` discovers every `tools/*/test_*.py`. Put the tests **beside** `check_d4.py`, not in a nested folder, standard-library-only - AGENTS.md states the rule and why.

## The parse check, and why this ticket does not take it

The other check that was prototyped runs each block through `Language.D4.Parser().ParseScript`. Measured 2026-12-09: of 1,227 blocks, 1,170 parse and 57 do not - and all but one of the 57 are **deliberate fragments, not defects**. The documentation legitimately shows pieces of D4: two alternative expressions in one block separated by an `// is equivalent to` comment (23), accessor fragments beginning with a leading `.` (12), operator *signature* listings with no body on purpose (6), truncated excerpts of a longer script (3), and thirteen others including a few fences holding SQL or a result table rather than D4. The one real defect among them, an unterminated string literal on `docs/developers-guide/d4-programming-topics.md`, was fixed by `bug-guide-examples-contradict-the-engine`, so a parse gate turned on today would find nothing and demand 56 annotations to say so.

**The decision is to not take it**, and the tool's README is where that decision is recorded, in a paragraph with the numbers above, so the next person does not re-derive them. The condition that would change the answer: a convention for marking a block as a fragment arriving for some other reason, at which point the annotation is no longer a cost this check has to pay for on its own.

## Edge cases & interactions

- **An unresolvable name that is unresolvable only because the inventory is short.** The worst failure of this design: a truncated inventory turns every example into a defect. Guarded at the consuming end by exit 2 on an empty or unreadable `--classes` file, and at the producing end by `debt-registered-class-inventory`'s own non-empty assertion. Verified by a unit test with an empty inventory file.
- **A class string outside a D4 fence.** `docs/reference/libraries/MSSQLDevice.md` has `AlphoraMSSQLDevice` in a prose table and `docs/coverage-report.md` has it in a generated row; neither is an example and neither must be reported. Only ```` ```d4 ```` fences are read - verified by the measurement, which saw 783 class strings in fences against 781 distinct strings when the whole file was scanned.
- **A fence labelled `d4` holding something else.** Two blocks on `docs/reference/libraries/SQLDevice.md` hold SQL. They contribute no `class "…"` string, so they pass this check silently. That is correct for this check and is somebody else's problem; it is an arm of `debt-doc-blocks-copied-from-engine-source-drift` in the backlog.
- **Test-only libraries resolve.** `LibraryLoadingProbe` and the two `TestFramework.*` libraries are in the inventory because they are in the runtime layout, but not in an installed product, so a page naming one of their classes would pass here and fail for a customer. No page does. `debt-registered-class-inventory` parks the `NOTE:` for this; do not duplicate it here.
- **Windows and Ubuntu.** The gate runs on Ubuntu where the repository is checked out case-sensitively, and an author edits on Windows where it is not. Nothing here depends on file-name case, but the class comparison is deliberately case-sensitive on both - cover it with a unit test rather than leaving it to be read off the code.
- **A page under `docs/` that the installer ships.** Irrelevant to this check and must stay so: this one is about the content of a block, not about whether a target exists in an install image. Do not grow a `--installed-set` here.
- **`ReferenceSignatureGoldenTest` reads seven of the eight pages this ticket edits.** Its comparison is scoped to the **Declarations** and **Type Declaration** blocks, so an edit to a *Using …* block cannot change its verdicts - confirm that by running it rather than by asserting it.

## Tests

Unit tests beside `check_d4.py`, one per behaviour and no more: a resolving unqualified name, a rooted name, a name that matches nothing, a name that matches two registered names, a wrong-case name, a `class "…"` outside a fence, a block inside an unclosed fence, and an empty inventory giving exit 2. These are the branching logic of the resolution rule, which is a piece of engine behaviour modelled in Python - the one thing here worth pinning. No test for the argument parsing, the summary line or the file walk.

No new engine or D4 test is owed: nothing in the product changes, and the eight page corrections are documentation. The reproduction of the defect is the checker itself.

## TODO

- Read `tools/docs-link-check/README.md` and `check_links.py` first for the house style of a checker here: argument shape, finding line, exit codes, summary line, what the README is expected to carry.
- Write `tools/docs-d4-check/check_d4.py`: fence extraction, `class "…"` extraction with its line number, resolution against `--classes` by the suffix rule above, every finding reported.
- Write `tools/docs-d4-check/test_check_d4.py` beside it, covering the cases listed under *Tests*.
- Write `tools/docs-d4-check/README.md`, including the paragraph recording why the parse check was not taken and the numbers behind it.
- Fix the eight pages with the verified replacements above, including the misspelled operator on `System.CreateDeviceUserWithEncryptedPassword.md` and the wrong operand on `System.ChangeDeviceUserPassword.md`.
- Add the *D4 examples* step to `.github/workflows/docs.yml` and the two new entries to its `paths:` filters (both the push and the pull_request copy).
- Add the gate to `docs/contributing/writing-docs.md` and a bullet to AGENTS.md's *Rules that are easy to break*.
- Run, in the foreground: the new tool over `docs`, the three existing documentation checkers, `python -m unittest discover -s tools/docs-d4-check`, `dotnet build Dataphor.slnx`, and `ReferenceSignatureGoldenTest` by `--filter`. Name the filter in the handoff.
- No migration note: a page under `docs/` is not something an application, a deployment script or a C# extension can read, and no compatibility surface moves. State that in the handoff.
