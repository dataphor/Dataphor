description: Two test passes that each walk a folder of applications and try to install them keep the same bookkeeping in two copies, so a fix to one leaves the other wrong. A third such pass is already planned, and it would make a third copy.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs, tests/DAE.Server.Tests/CorpusLibrary.cs
difficulty: medium
tradeoffs: Two copies of forty-odd lines is cheap to live with, the two passes' failure messages are deliberately worded for their own subject, and a shared helper general enough for both is harder to read than either copy - a maintainer may reasonably say the duplication is the clearer code.
----
## What is duplicated

`CorpusLibrary` (`tests/DAE.Server.Tests/CorpusLibrary.cs`) holds the two pieces the corpus passes share today: the rule for finding a library folder under a root, and the walk that resolves a library's requisite closure. Neither pass needed a change to it, which is the design working.

What it does *not* hold is the bookkeeping each pass wraps around those two - the part that keeps a pass's hand-written exception lists honest:

- a dictionary of libraries the runtime layout has no folder for, with the reason (identical shape, identical semantics, both empty today, in both files);
- a dictionary of libraries whose registration cannot succeed and is not a defect, each entry carrying a reason and a substring of the error the attempt must still fail with;
- a `Lists()` enumeration of those dictionaries, and the case that holds each of them against the tree in both directions: every entry names a folder that is really there, no library is in two lists, the layout-folder list agrees with the layout both ways;
- the "attempt it anyway and hold the failure to its record" tail - fail if it now succeeds, fail if it fails with other text, otherwise report a warning;
- `LayoutHasTheLibrary`, which is byte-identical in the two files.

Measured 2026-12-13 by normalising "sample" to "library" and comparing non-comment lines longer than twenty characters: 22 of `LibraryRegistrationCorpusTest`'s 69 such lines are line-for-line the same as a line of `SamplesCorpusTest`. The real share is higher, because a multi-line `Assert.That(...)` with its message counts only on the lines that happen to match. None of the 22 is about what either pass is *for*.

## Why it is worth a change rather than a comment

`feat-ws13-application-compat`'s `compat-corpus-harness` work item points the same discovery rule and closure walk at an application corpus outside this repository. That pass will want the same exception lists for the same reason - an application a corpus holds that cannot register on a bare instance, and one the layout has no folder for - so as things stand it writes the bookkeeping a third time.

The nearer cost is drift: the two copies' checks are the same claim about two folders, so a gap found in one copy's bookkeeping is a gap the other keeps.

## What the change should establish

One place that, given a corpus root (or several), a set of discovered libraries and a set of named exception lists, answers whether the lists and the tree agree - so that a corpus pass declares its lists and its subject noun and inherits the checks, rather than copying them. The two existing passes move onto it; the third gets it for free.

Two things to keep, which are why this is not a mechanical de-duplication:

- **Each pass's failure messages name its own subject.** `SamplesCorpusTest` says "sample" and names `samples/`; the library pass says "library" and names two roots. A shared helper has to carry the noun and the roots, not flatten the wording to something generic - the messages are the instruction a failing run gives, and "these corpus entries name no folder" helps nobody.
- **Each pass keeps arms of its own.** `SamplesCorpusTest` has a third list (samples that expose no table variable) and an assertion that a sample recorded as needing a database server really requires a SQL device library; the library pass has one that no library name appears in two roots. The shared part has to be the common arms plus a place for a pass's own, not a fixed set.

## Not in scope

The accepted tradeoffs already recorded at `LibraryRegistrationCorpusTest` - that the pass does not catch an over-declared requisite, and that it gives every library a case rather than the minimal covering set - are decisions, not duplication, and this ticket does not reopen either.
