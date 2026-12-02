description: A new test records the internal names of the files packaged inside the engine, server and D4 library assemblies, so that a future build setting cannot rename one and silently turn every error message from that assembly into a placeholder or stop an engine starting.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/EngineResourceTest.cs, docs/modernization-plan.md, tickets/backlog/debt-uncovered-assembly-resource-names.md
----
## What landed

`tests/DAE.Server.Tests/EngineResourceTest.cs`, a new fixture with **three** tests (the implement stage wrote two; the review added the third), plus a work-item row in the plan's WS3 table and one new `backlog/` ticket. No production code, no project file, no coverage-manifest entry and no migration-notes entry - a test changes nothing an application can notice.

The fixture replaces the checks in `tools/net-spike/EngineCheck` that had no home elsewhere, so that `hygiene-remove-net-spike` can delete that harness without losing them.

- **`TheManifestResourceNamesAreTheLegacyOnes`** holds each of seventeen assemblies to exactly the packaged-file names recorded for it, eight of them to carrying none at all; a difference is reported per assembly as missing names and unexpected names, with the route and directory the assembly was read from. The table was copied out of the harness while it still existed, with the comment explaining how the names were derived.
- **`ThePlatformStringTableReadsThroughItsIntegrationNamespacedType`** resolves the type `Alphora.Dataphor.Libraries.System.Integration.Strings` out of the **`System.Platform`** assembly - a namespace that deliberately does not match its assembly, reading a base name that does - and asserts its text comes back. A matching name is no evidence that the lookup resolves through that type, which is why this is a test and not another row.
- **`AParserErrorCarriesItsMessageRatherThanThePlaceholder`** (added in review) parses a deliberately broken D4 statement and holds the raised `ParserException` to error code 109117 and its real text. This is the engine's side of the same point, and it is the third of the harness's checks: `DataphorException.GetMessage` answers a missed lookup with placeholder text rather than failing, so a renamed message table is otherwise invisible. The message asserted takes a parameter, so the resource is both found and formatted.

Eight of the seventeen assemblies are read with `Assembly.Load` from the test process's own folder, through the same reflection the product uses; the other nine are the D4 library assemblies, which no test project references, and are read by path out of the runtime layout **into a private `AssemblyLoadContext`**. That last part is a deviation from the implement ticket's instruction to use a plain load by path, and it is the right one: a running server loads a library assembly with `Assembly.LoadFrom` out of the folder it copied for itself, several fixtures here do the same, and `LoadFrom` answers with whatever image is already loaded under that identity - so a default-context load here would have shadowed those temp copies for whichever fixtures ran later, with fixture order not fixed. A context whose `Load` returns null keeps the reads out of that path and still resolves dependencies from the default context.

Three figures in the implement ticket were wrong and were corrected against the tree: seventeen assemblies and eight empty ones, not eighteen and nine (the harness's table has seventeen keys, counted mechanically), and eight uncovered assemblies in the tripwire, not thirteen (the ticket's enumeration included assemblies that carry no packaged file at all).

## Review findings

Read the implement diff (`ticket(implement): test-engine-resource-names`) before the handoff summary, then re-derived every factual claim in it from the tree instead of taking it on trust. Packaged-file names were read independently of the fixture, straight off the assemblies' metadata with `System.Reflection.Metadata`, so that the fixture's own reading was not the only evidence.

### Found and fixed in this pass

**A retired check was recorded as covered when it is not, and nothing covered it.** The fixture's remarks and the plan row both said the harness's check that a parser error resolves its message "is covered more thoroughly by the `Exceptions` coverage script, whose `TestExceptions` operator walks every code of every exception class". That script does not run: it is a recorded `known-failure` in `tests/DAE.Server.Tests/coverage-manifest.json`, because the `TestExceptions` operator it calls is commented out of the diagnostics library, and `test-pre-3-1-scripts-policy` owns making it pass. So the check was about to be deleted with the harness on the strength of coverage that has never existed, and nothing anywhere in the suite asserts that an engine exception carries its text rather than the placeholder. **Fixed two ways:** the claim is corrected in both files, and the harness's own check is now the fixture's third test, kept on a real parse as the harness had it. Deliberately *not* widened into the sweep over every code of every class - that is the dead script's job, the owner has already decided (2026-11-18) to fix the script rather than replace it with an NUnit test, and widening here would quietly overturn that.

Verified rather than assumed, on both halves: a code with no message really does yield the placeholder, which is what the new assertion catches; and `ParserException`'s 28 codes all have messages, so the fixture is not standing on a gap (one orphan message, 109128, has no code - harmless, a retired code's text).

**The new `backlog/` ticket rested on a false premise, which would have steered the human reading it.** It said there is no record of what these files were called before the port, so a table for the eight uncovered assemblies could only be a snapshot of today's build and would prove nothing about the past - and that framing was its `tradeoffs:` line and its whole "why this was left out" section. The pre-port project files are in history: the last .NET Framework state of the tree is commit `02013156`, and the project file there for each of these assemblies carries its `RootNamespace` and lists its packaged files explicitly with the `DependentUpon` metadata the legacy naming rules read - the same input the ported table was computed from. Seven of the eight have one; only `Alphora.Dataphor.DAE.Host` is an assembly this port created. So the work is a reading job that yields a real compatibility claim, not a snapshot, and the honest tradeoff is the reading effort. Corrected in the ticket, in the fixture's `NOTE:` tripwire and in the plan row.

Spot-checked while correcting it, as evidence the comparison is not empty: the legacy data-access client packaged five files and today's packages two. The three that went are design-time pictures for the components `ui-client-layering` removed - gone from the tree, referenced by nothing, so a deliberate removal and not a defect. But nobody had looked.

### Checked and correct

- **Table fidelity.** All seventeen keys match `tools/net-spike/EngineCheck/Program.cs` exactly, entry for entry, including the two whose names are bare (from a project with an empty root namespace) and the eight asserted to be empty. The handoff's corrections of the implement ticket's counts are right: seventeen keys, eight empty.
- **The names themselves.** Read off every assembly in the runtime layout's `bin` and `Libraries` without going through the fixture: the sets are equal in both directions for all seventeen.
- **The eight-uncovered-assembly measurement.** Reproduced exactly, assembly by assembly and count by count, and the five covering fixtures' assemblies confirmed from their own source. The tripwire's point about the MSSQL and PGSQL catalog stores packaging their setup SQL under the same name the SQLite store does, with only the SQLite one recorded, holds.
- **The two-route split, which the handoff flagged as the one place the fixture could drift silently.** None of the nine library assemblies is in the test project's output folder and all eight `Assembly.Load` names are, so the recorded split is accurate today. The drift it describes is real but needs a new project reference to happen, and the comment at the site says so.
- **The private load context, which is the deviation most worth distrusting.** Ran the fixture in one process with six fixtures that register library assemblies from their own temp copies through `Assembly.LoadFrom` (library attach, library upgrade-restart, frontend client types, the two conveyor fixtures, store rebuild): 47/47. Then in a 767-test run that also drives the coverage scripts, which load the coverage helper library the same way. No shadowing either way.
- **`LibraryAssemblyPath`'s "exactly one file of this name" rule.** Exactly one hit for each of the nine under the layout's `Libraries` today. Worth knowing that the ambiguity the guard is for does occur there - one third-party assembly has two copies in two library folders - just not among these nine; and the guard fails with a count rather than picking one, which is the behaviour to want.
- **Source hygiene.** Tabs, CRLF and the byte-order mark preserved in the fixture (310 lines, all CRLF, mark intact); both markdown files were LF throughout before and after. 310 lines is well inside any size concern.
- **Docs.** `docs/architecture/` names no test fixtures, so no page there owns this subject and none needed editing; migration notes take nothing, a test being invisible to an application. `python tools/docs-size-check/check_size.py` - 42 files, 0 over. `python tools/docs-migration-notes/check_notes.py` - 247 entries, 0 errors.

### Weighed and left alone, with reasons

- **The assertion written for its side effect** before the loop - the one that touches the layout directory so that an unbuilt layout fails once with the build's own message rather than nine times inside the loop. The value it asserts against cannot be null, so the assertion itself proves nothing; what makes the line legible is the comment at the site, which says exactly what it is for. Rewriting it would trade a clear comment for a less direct expression of the same thing.
- **The `catch (Exception)` inside the loop** is broad, but it is what makes one run report every assembly instead of stopping at the first, nothing inside the `try` asserts, and the exception's type and message go into the difference line. Accepted as written.
- **Set difference rather than the equivalence constraint** the four UI fixtures use: set difference is blind to duplicates, but packaged names are unique within an assembly, so that blindness cannot bite - and the per-assembly missing/unexpected split is what makes the failure message readable across seventeen assemblies.
- **The load context is never unloaded** and is not collectible, so the nine assemblies stay loaded for the life of the test process. That is what a test process is for; making it collectible would add an unload path with nothing to gain.
- **Whether the fixture belongs in `tests/DAE.Server.Tests`,** given that nine of the seventeen assemblies are D4 libraries rather than server code. It stays: this is the only test project that reaches the runtime layout, and a project of its own for three tests would cost more than it explains.
- **The length of the plan's WS3 row.** It is long, in the house style of the rows around it. Whether that style has run its course is a document-wide call, not this row's.

### Not covered, and deliberately so

- **The published image.** The fixture reads the runtime layout only, never the published image, which is a self-contained publish with a different shape and no satellite assemblies. Its copies are the same files copied, so this is a gap in principle rather than a suspected defect; it is named in the implement handoff and not worth a ticket.
- **Assemblies that package nothing today.** A file newly packaged into one of them is invisible to every fixture. Same class as the backlog ticket, and named in it.
- **Every code of every exception class.** Owned by `test-pre-3-1-scripts-policy`, whose route the owner has already chosen; see above.

### Tickets filed

**None, and not for want of looking.** The one substantive gap found - the dropped parser-message check - was fixable in this pass in a few lines and was fixed. The wider sweep behind it is already owned by an open ticket whose route has been decided. The rest of the findings were factual errors in prose this ticket itself wrote, which belong corrected rather than queued. The one tripwire the implement stage parked (the eight assemblies nothing records) was corrected in place rather than re-filed, and `debt-uncovered-assembly-resource-names` keeps the decision.

## How to run it

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~EngineResourceTest" --logger "console;verbosity=normal"
```

## What was run at review

- `dotnet build Dataphor.slnx` and the same with `-c Release`: 0 errors, and the fixture adds no warning.
- The fixture by name - 3/3, Debug and Release, about 1.5 s.
- The fixture together with six library-registering neighbours (library attach, library upgrade-restart, frontend client types, both conveyor fixtures, store rebuild) - 47/47, Debug. This is the load-context interaction check: all six register library assemblies from their own temp copies.
- The same filter plus the parser round-trip corpus and the `Exceptions` coverage case - 767 tests, 746 passed, 21 skipped, Debug, about 1.4 minutes. The skips are the pre-existing coverage known-failures and the needs-a-database-server cases. This is the ring wider: the parser corpus because the new test parses, and the coverage scripts because they load the coverage helper library through the path the private load context is there to stay out of.
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~ResourceTest|FullyQualifiedName~HardCodedResourceNameTest"` - 21/21, Debug. The four existing resource fixtures, which this fixture's tripwire and the backlog ticket both reason about.
- Failure paths exercised by hand and reverted: a code with no message, to see the placeholder the new test guards against; and, at implement, two wrong table entries and the layout's `Libraries` folder renamed away.
- `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py` - both clean.
- No coverage-manifest change, so no coverage script was re-run for its own sake.
