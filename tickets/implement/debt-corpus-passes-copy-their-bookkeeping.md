description: Two test passes that each try to install every application in a folder keep the same bookkeeping in two copies, so a fix to one leaves the other wrong. Move the shared part into one place, so that a fix reaches both and the third such pass already planned inherits it instead of writing a third copy.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/CorpusExceptionLists.cs (new), tests/DAE.Server.Tests/CorpusExceptionListsTest.cs (new), tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs, tests/DAE.Server.Tests/CorpusLibrary.cs, AGENTS.md
difficulty: medium
----
## What this is about

Two fixtures in `tests/DAE.Server.Tests` walk a folder of Dataphor libraries, give each one a server of its own carrying only what that library says it needs, and try to register it there: `SamplesCorpusTest` over `samples/`, and `LibraryRegistrationCorpusTest` over `libraries/` and `tests/libraries/`. Each keeps hand-written lists of the libraries that are *expected* not to work, with the reason - and each keeps its own copy of the checks that stop those lists going stale.

`CorpusLibrary.cs` already holds what the two share of the walk itself: the rule for recognising a library folder, and the walk that resolves a library's requisite closure. It deliberately knows nothing about samples, this repository or NUnit. Neither pass needed a change to it, which is that design working.

What it does not hold is the bookkeeping each pass wraps around it. That is this ticket.

## What is duplicated today

Both fixtures carry, separately:

- a dictionary of libraries the build does not assemble into the runtime layout, keyed by name with the reason as the value (`NotInTheRuntimeLayout` in both, identical shape and semantics, empty in both today);
- a dictionary of libraries whose registration cannot succeed and is not a defect, each entry carrying a reason *and* an ordinal substring of the error the attempt must still fail with (`SamplesCorpusTest.NeedsADatabaseServer`, `LibraryRegistrationCorpusTest.CannotRegisterOnABareServer`);
- a `Lists()` method enumerating those dictionaries as `(name, keys)` pairs, and one `[Test]` that holds all of them against the tree in both directions;
- the tail that holds a recorded failure to its record - fail if the attempt now succeeds, fail if it fails with other text, otherwise report a warning (`AttemptTheSampleThatNamesItsOwnServer`'s last three statements, `HoldTheFailureToItsRecord`);
- `LayoutHasTheLibrary`, which is byte-identical in the two files.

Measured 2026-12-13 by normalising "sample" to "library" and comparing non-comment lines longer than twenty characters: 22 of `LibraryRegistrationCorpusTest`'s 69 such lines are line-for-line the same as a line of `SamplesCorpusTest`, and none of the 22 is about what either pass is for. The real share is higher, because a multi-line `Assert.That(...)` with its message counts only on the lines that happen to match.

`feat-ws13-application-compat`'s `compat-corpus-harness` work item points the same discovery rule and closure walk at an application corpus outside this repository. That pass wants the same exception lists for the same reasons, so as things stand it writes this bookkeeping a third time.

## The shape to build

A new file `tests/DAE.Server.Tests/CorpusExceptionLists.cs` holding two types. Unlike `CorpusLibrary`, these know about NUnit and about this repository's runtime layout, which is why they are a separate file rather than more of `CorpusLibrary.cs`.

```csharp
/// <summary>One hand-written exception list a corpus pass keeps: the name its failure messages use, and the names in it.</summary>
public sealed class CorpusExceptionList
{
	public CorpusExceptionList(string name, ICollection<string> entries);

	/// <summary>The name the pass's failure messages call this list, which is the field name the reader has to find.</summary>
	public string Name { get; }

	/// <summary>The library names in the list - normally a live view of a dictionary's Keys, so an edit to the dictionary is seen here.</summary>
	public ICollection<string> Entries { get; }
}

/// <summary>
/// The bookkeeping a corpus pass wraps around <see cref="CorpusLibrary"/>: the checks that hold the pass's
/// hand-written exception lists against the tree it walked, and the judgement that holds a recorded failure to its
/// record. A pass declares its lists and the noun its messages use, and inherits the checks.
/// </summary>
public sealed class CorpusExceptionLists
{
	/// <param name="subject">The singular noun this pass's messages use for one entry: "sample", "library".</param>
	/// <param name="subjects">The plural of it: "samples", "libraries".</param>
	/// <param name="rootsDescription">Where the pass looked, as its messages should print it - a quoted absolute path for one root, the root names joined with " or " for several.</param>
	/// <param name="discovered">What the walk found, which every list is held against.</param>
	/// <param name="lists">The pass's lists, in the order its cases read them.</param>
	public CorpusExceptionLists(string subject, string subjects, string rootsDescription, IReadOnlyList<CorpusLibrary> discovered, params CorpusExceptionList[] lists);

	/// <summary>Every entry of every list names a library the walk found, so that no list holds dead text.</summary>
	public void CheckEveryEntryNamesOneOfThem();

	/// <summary>No discovered library is in two lists: each has one reason, and a case reads the lists in order.</summary>
	public void CheckNoneIsInTwoLists();

	/// <summary>
	/// Both directions of the list naming what the runtime layout has no folder for: nothing in the list has a folder,
	/// and nothing without a folder is missing from the list.
	/// </summary>
	/// <param name="listName">The <see cref="CorpusExceptionList.Name"/> of one of this object's lists.</param>
	public void CheckTheLayoutListAgreesWithTheLayout(string listName);

	/// <summary>Whether the runtime layout holds a library folder a test server could carry for this library.</summary>
	public static bool LayoutHasTheLibrary(string libraryName);

	/// <summary>
	/// What is wrong with an attempt the pass records as unable to succeed, or null when it failed the way its entry
	/// records. Returned rather than asserted so that it can be tested, the way DerivationProblem already is.
	/// </summary>
	/// <param name="nowSucceeds">What the entry claims cannot happen, as a clause: "registers on a server carrying only what it requires".</param>
	public static string WhatIsWrongWithTheRecordedFailure(string name, string listName, string nowSucceeds, (string Reason, string FailsWith) recorded, string error);

	/// <summary>Holds the attempt to its record: fails with what WhatIsWrongWithTheRecordedFailure found, or reports the recorded failure as a warning the way a known-failure coverage script is.</summary>
	public static void HoldTheFailureToItsRecord(string name, string listName, string nowSucceeds, (string Reason, string FailsWith) recorded, string error);
}
```

`CheckTheLayoutListAgreesWithTheLayout` takes the list's *name* rather than the list, so that a pass constructs its lists once; a name that is not one of this object's lists is a typo in the fixture and must throw `ArgumentException` naming the lists it does have, not quietly check nothing.

`LayoutHasTheLibrary` reads `TestEnvironment.LibrariesDirectory`, and the layout check's remedy message names `tools/layout/Layout.csproj`. Both are facts about this repository, so a pass over a corpus outside it simply does not call that arm - the other two work anywhere. Say so in the doc comment, so the WS13 pass's author is not left guessing.

### Why a helper object and not a base fixture

An abstract base `[TestFixture]` would let the two passes inherit the accounted-for case outright, but it would also fix the case's name and make the two passes' own extra arms (below) awkward: `SamplesCorpusTest` has an arm the other does not, and `LibraryRegistrationCorpusTest` has one `SamplesCorpusTest` does not. With a helper object the shared arms are statements inside each fixture's existing `Assert.Multiple`, so a pass's own arms sit beside them in the order the reader meets them, and each fixture keeps its own case name. Take the helper.

### The messages

The arms keep their current text, with the subject noun and the roots description coming from the constructor. Exactly:

- entry names nothing: `"These {Name} entries name no library folder under {rootsDescription}. Delete the entry, or find out what became of the {subject}."`
- in two lists: `"These {subjects} are in more than one list; each {subject} has one reason, and the case reads the lists in order."` - this replaces two texts that differed only in how they counted the lists ("in more than one of the three lists", "in both lists"). The count told the reader nothing and went stale when a list was added, so it goes. Both other wordings are reproduced exactly.
- layout has a folder after all: `"The runtime layout now has a library folder for these {subjects}, so they are ordinary cases: delete their {Name} entries."`
- layout has no folder and nothing says why: `"The runtime layout has no library folder for these {subjects} and nothing says why. Add the library to tools/layout/Layout.csproj, or an entry to {Name} saying why the build leaves it out."`
- recorded failure now succeeds: `"{name} now {nowSucceeds}, so its {listName} entry has to go and it becomes an ordinary case."`
- recorded failure has other text: `"{name}: expected its registration to fail with an error containing \"{FailsWith}\", but it failed with: {error}"`
- the warning: `"{name} {Reason} It was attempted and failed as recorded: {error}"`

`nowSucceeds` is `String.Format("registers against the server {0} names", TestEnvironment.MSSQLVariable)` for the samples pass and `"registers on a server carrying only what it requires"` for the library pass - the two clauses the existing messages carry.

### What each pass keeps of its own

Both arms below stay in their own fixture, as statements in the same `Assert.Multiple` as the shared ones:

- `SamplesCorpusTest`: that a sample recorded as needing a database server really requires a SQL device library (it calls `CorpusExceptionLists.LayoutHasTheLibrary` for this, which is why that method is public).
- `LibraryRegistrationCorpusTest`: `NoLibraryNameAppearsInTwoRoots`, a `[Test]` of its own and untouched.

Also untouched, and deliberately not shared:

- The two "the corpus is not empty" cases (`TheSamplesDirectoryHoldsLibraries`, `EveryCorpusRootHoldsLibraries`). Each is about six lines, and their messages point the reader at different things - one pass, one root - so a shared version would need the roots in two forms and read worse than either.
- The two-line `NotInTheRuntimeLayout.TryGetValue(...)` / `Assert.Inconclusive(...)` at the head of each case. It aborts the case, and control flow that aborts reads better where it happens than behind a helper that throws.
- The accepted tradeoffs recorded as `NOTE:` comments at both sites. They are decisions, not duplication; carry each comment with the code it is attached to and do not reopen either.

## What to verify, and how

Every entry below says how it is covered, because naming a case is not the same as testing it.

**Tested** (the new `CorpusExceptionListsTest`, three cases over `WhatIsWrongWithTheRecordedFailure`): the attempt failed with the recorded text, so nothing is wrong (null); the attempt succeeded, so the message says the entry has to go and names the list; the attempt failed with other text, so the message quotes both the expected substring and what it got. These three outcomes are the guard's whole point and nothing exercises two of them today - the four recorded entries in the tree all take the warning path, so the two failing paths have never run. One pure function, three cases, no mocking and no catching of NUnit's own assertions.

**Covered by the two real passes, which run against the real tree:** every arm's passing direction. Both fixtures' accounted-for cases must still pass unchanged.

**By inspection:**

- An empty list. Both `NotInTheRuntimeLayout` dictionaries are empty today, so every arm must be a no-op over zero entries rather than a false failure - each arm is a `Where` over `Entries`, so it is.
- Case-insensitive matching. The dictionaries are `StringComparer.OrdinalIgnoreCase` and the discovered-name set the constructor builds must be too, or a folder cased differently from its list entry stops matching and the arms start lying. Build the set with `OrdinalIgnoreCase`, as both copies do today.
- A pass with two lists and a pass with three. The shared text no longer counts them, so nothing varies.
- Repeated names in `discovered`. The library pass walks two roots and a name can appear in both; the "in two lists" arm iterates the discovered *list*, so such a name would be reported twice. That is the behaviour today, `NoLibraryNameAppearsInTwoRoots` is the case that owns the condition, and this ticket keeps both as they are.
- `Assert.Warn` does not throw, and both callers return straight after it. Keep that: a recorded failure is a warning, which VSTest shows as Skipped, not a passing case.
- The shared arms are called from inside each fixture's `Assert.Multiple`, so a failing arm accumulates rather than aborting and the reader sees every stale entry in one run. Keep every shared arm assertion-only, with no `return` or `throw` of its own.

**By the compiler:** that `LayoutHasTheLibrary` has one definition and both passes reach the same one.

## Source hygiene

All three existing files are UTF-8 with a byte-order mark, CRLF line endings and tab indentation; the two new files must match. Do not reformat or re-encode anything the change does not otherwise touch.

## Documentation

No migration note: nothing here is a public surface an application, a deployment script or a custom C# extension could notice - the types are new and live in a test assembly.

No new architecture page. Two sentences in `AGENTS.md` describe where this code lives and go stale otherwise:

- the one at the end of the sample-corpus paragraph, "The discovery rule and the requisite-closure walk are in `CorpusLibrary.cs` and know nothing about samples, this repository or NUnit: `compat-corpus-harness` (WS13) points the same two at an application corpus outside the repository" - extend it to name `CorpusExceptionLists.cs` as the companion holding the bookkeeping the two passes share, and to say which of its checks are repository-specific;
- the library-registration paragraph's "Two recorded lists are asserted against the tree in both directions" - say that the checks doing the asserting are the shared ones.

`CorpusLibrary.cs`'s own class remark names what the WS13 item points at; extend it the same way. Leave the `docs/modernization-plan.md` rows alone - they record what each work item did at the time.

## Tests to run

Build first: `dotnet build Dataphor.slnx`. Then the two fixtures this changes and the new one, and nothing else:

```
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~CorpusExceptionListsTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~LibraryRegistrationCorpusTest" --logger "console;verbosity=normal"
```

About two minutes with no SQL Server configured, nearly all of it the two passes' server starts (`SamplesCorpusTest` about 37 s, `LibraryRegistrationCorpusTest` about 1 m 27 s in Debug). Expect warnings, reported as Skipped, for the four recorded entries and Inconclusive for the three samples that need a database server - that is the pass behaving, not a regression. Name the filter in the handoff.

For review, one ring wider is the other `*Corpus*` fixtures in the same project plus `LibraryLoadingTest`, which is the fixture that owns the claim these passes deliberately do not make.

## TODO

- Write `tests/DAE.Server.Tests/CorpusExceptionLists.cs` with `CorpusExceptionList` and `CorpusExceptionLists` as specified above, carrying the doc comments the two existing copies have earned onto the shared code rather than dropping them.
- Move `LibraryRegistrationCorpusTest` onto it: replace its `Lists()` with one returning a `CorpusExceptionLists`, call the three shared arms from `EveryLibraryIsAccountedFor`, delete its `LayoutHasTheLibrary`, and make `HoldTheFailureToItsRecord` call the shared one with its own `nowSucceeds` clause.
- Move `SamplesCorpusTest` onto it the same way, keeping its SQL-device-library arm and `DefinesNoTableVariable`'s registered-server direction (`CheckTheSurfacesAgreeWithTheList`) where they are.
- Write `tests/DAE.Server.Tests/CorpusExceptionListsTest.cs` with the three `WhatIsWrongWithTheRecordedFailure` cases.
- Extend the two `AGENTS.md` sentences and `CorpusLibrary.cs`'s class remark.
- Build, run the filtered tests above, and record in the handoff what was run, the warning and Inconclusive counts, and anything left undone.
