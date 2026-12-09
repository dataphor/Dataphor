description: Nothing checks that the code examples in the documentation actually work against the product that ships beside them, so an example can name a property or class the engine does not have and stay published for years.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/, tools/docs-link-check/check_links.py, src/engine/DAE/Schema/DataTypes.d4, src/engine/DAE/Language.D4/Parser.cs, .github/workflows/docs.yml, tests/DAE.Server.Tests/
severity: wrong-result
likelihood: normal-use
tradeoffs: Most of the 1,227 code examples are deliberate fragments rather than runnable scripts, so the cheap half of this check is genuinely cheap but the thorough half needs a per-example opt-out that someone then has to maintain - and a maintainer may reasonably decide that a reference nobody has reported a problem with since 2007 does not earn a new gate in the build.
----
# Nothing checks a documentation example against the engine

The documentation under `docs/` contains **1,227 D4 code examples** across **405 files** (counted 2026-12-09 by matching ```` ```d4 ```` fences: 797 in `reference/`, 386 in `developers-guide/`, 44 in `users-guide/`). Nothing in the repository compiles, parses, or otherwise looks inside any of them. The documentation gates that exist check other things: `tools/docs-link-check` checks that links resolve, and `tools/docs-size-check` caps the length of the architecture pages.

The plan already commits to closing this. WS8's design notes say, in as many words, "Longer term, self-contained D4 samples in the docs are extracted and run as tests." This ticket is that work item, with the measurements that say how much of it is worth doing.

## The evidence that it matters

`bug-guide-examples-contradict-the-engine` (filed 2026-12-09) found, by hand in one pass, that the published developers' guide:

- names every property of the built-in `DateTime` and `TimeSpan` types with a `Part` suffix the engine does not use, so `LTimeSpan.DaysPart` fails with *Invalid qualifier*,
- shows a seven-argument `DateTime` selector call when the arities that exist are three, five and six,
- names three classes the engine does not register,
- and carries an unterminated string literal that makes a whole type definition unparseable.

Every one of those has been in the published text since 2007 and every one of them costs a reader who copies the example. They were found because someone happened to be reading those pages for an unrelated reason. There is no reason to think the other 1,200 examples were luckier.

## What a gate would cost, measured

Two different checks are possible and they have very different cost-to-value ratios. Both were prototyped and run over the whole tree on 2026-12-09, against a build at `artifacts/layout/debug/`.

### The cheap, high-signal one: every class name in an example must be a registered class

A D4 example that writes `class "System.Something"` is naming a registered class — the exact strings an application writes too. Extract every such string from every ```` ```d4 ```` block and check it against what the engine's `DAERegister.GetClasses()` actually registers (readable as `System.RegisteredClasses` from a running engine, 1,091 rows with only the System library loaded).

**Result: 988 `System.*` class strings across `docs/`, of which 984 resolve and 4 do not.** The four are exactly the defects `bug-guide-examples-contradict-the-engine` fixes — `System.ScalarReadAccessor` and `System.ScalarWriteAccessor` in `developers-guide/d4-programming-topics.md`, and `System.ObjectConveyor` on both `reference/system-library/types/System.Error.md` and `System.Graphic.md`. All four landed on 2026-12-09, as did the unterminated string literal named in the parse table below, so the numbers to expect from a rerun today are 988 of 988 class names resolving and 56 parse failures rather than 57 - the measurements above are the state that motivated the ticket, not a current count.

That is a **false-positive rate of zero** and it needs no allow-list. It is the whole value of the expensive check for a fraction of the cost. The one real design question is which libraries the check loads: with only `System` loaded, a name in another library's namespace (`System.Integration.CopyNode` on `reference/libraries/System.Integration.md`, for instance) looks unresolved when it is simply registered elsewhere. Either register every shipped library before reading the class list, or scope the check to the `System.` prefix and say so.

### The expensive one: every example must parse

Run each block through `Language.D4.Parser().ParseScript`.

**Result: 1,227 blocks, 1,170 parse, 57 fail.** But almost all 57 failures are **deliberate fragments, not defects** — the documentation legitimately shows pieces of D4 that are not whole statements. By the parser's own message:

| Message | Count | What they actually are |
|---|---|---|
| `";" or EOF expected.` | 23 | Two alternative expressions in one block, usually separated by a `// is equivalent to` comment, or a column-definition fragment such as `ID : Integer tags { … }` |
| `"." is not a valid identifier.` | 12 | Accessor fragments beginning with a leading `.` |
| `Operator must have either a class definition or a body defined.` | 6 | Operator *signature* listings, with no body on purpose |
| `Unexpected end-of-file.` | 3 | Truncated excerpts of a longer script |
| Eight other messages | 13 | A mixture: mislabeled fences holding SQL or a result table rather than D4 (two on `reference/libraries/SQLDevice.md`, lines 406 and 413, plus several operator reference pages), BNF-ish placeholders, and **one genuine defect** — the unterminated string literal at `developers-guide/d4-programming-topics.md` line 29 (the parse prototype reports the block's opening fence, line 9, not the offending line) |

So a parse gate finds roughly one real defect per fifty-six false alarms unless each intentional fragment is annotated. That annotation is the cost: a per-block marker in 56 places (and in every future fragment), or a tracked exception list someone has to keep accurate. It is not obviously worth it, and whoever picks this up should treat "do the class-name check only" as a legitimate, complete answer.

### The one that would have caught the most, and why it is not proposed

The defects that cost a reader most — wrong property names, wrong operator arity — are *semantic*, and neither check above sees them. Catching those means compiling each example against a catalog, which means each example needs the tables, types and library context it assumes. Most do not state it. That is a per-example authoring job across 1,227 examples, not a gate, and it should not be attempted as one. If a subset is worth it, the natural subset is the examples that are already whole scripts, which the parse prototype can identify.

## What correct looks like

**An example in the documentation that names something the engine does not have fails the build, with the file, the line and the name it got wrong.** The check runs where the other documentation checks run (`.github/workflows/docs.yml`), or as a fixture under `tests/` if it needs a running engine to read the class list — which the class-name check does. Either way it reports every failure in one run rather than stopping at the first, because the value is in the sweep.

A good outcome for this ticket is the class-name check, landed and green, plus the one real parse defect fixed and a one-paragraph record of why the full parse gate was or was not taken. Scope creep into "run every example" would be the failure mode.

## Notes for whoever picks this up

- The two prototypes are not in the tree; they were scratchpad console apps referencing `Alphora.Dataphor.dll` and `Alphora.Dataphor.DAE.dll` out of `artifacts/layout/debug/bin/`. Blocks were found with a multiline, dotall regex matching an opening fence line of three backticks plus `d4`, then everything up to the next line of three backticks; class strings with `class\s+"(System\.[A-Za-z0-9_.]+)"`. Re-running either is a few minutes' work; the counts above are what they returned on 2026-12-09 and will drift as pages are edited, so re-measure before planning against them.
- The class list came from `System.RegisteredClasses over { Name }` evaluated through `dataphor d4 eval --in-process` over a copy of the layout's `Libraries` folder. A fixture would read it the same way rather than reflecting over assemblies, since `GetClasses()` is what the engine itself consults.
- `bug-guide-examples-contradict-the-engine` fixes the four unresolved class names and the one unterminated literal. If it has landed, both checks should already be clean on their own terms — which makes this a gate to *keep* the tree correct rather than a sweep to make it correct, and is the easier thing to land.
- **A third check, cheaper than either prototype and found while reviewing `bug-guide-examples-contradict-the-engine` on 2026-12-09:** four of the page blocks under `docs/` are verbatim copies of engine source, so they can be compared with it directly rather than parsed. `docs/developers-guide/d4-programming-topics.md` quotes the `create type` statements of `TimeSpan`, `DateTime`, `Date` and `Time` from `src/engine/DAE/Schema/DataTypes.d4`, and its `System.String` block likewise. Normalizing both sides (tabs expanded, runs of whitespace collapsed, blank and comment lines dropped) and diffing them found defects the class-name and parse checks both miss, because every name in them is spelled correctly and the block parses: the `Date` block published `Frontend.Width = "10"` and `Frontend.DateTimeBox.MaxWidth = "10"` where the engine has had `11` for both since the 2008 import, and the `Date` and `Time` blocks dropped the `dynamic` qualifier from two and three tags respectively. All are fixed. A check of this shape is about twenty lines - a list of (page, fence index, source file, line range) pairs and one normalized compare - and it is the only one of the three that catches a *value* drifting rather than a name.
- `tickets/backlog/debt-no-check-that-a-shipped-forms-scripts-still-compile` is the same shape for a different artifact (C# snippets inside shipped form documents). The two do not overlap in files, but whoever does one will have thought about the other's design question — where the compiled-against context comes from.
- **A class name in an example may legitimately be unqualified, so the class-name check must not compare literally** (found while reviewing `bug-reference-prose-names-unshipped-devices` on 2026-12-09). The registered name of the PostgreSQL device is `PostgreSQLDevice.PostgreSQLDevice`, but `docs/reference/libraries/PGSQLDevice.md` writes `class "PostgreSQLDevice"` in both of its examples, and `docs/reference/libraries/SQLDevice.md` and `docs/reference/system-library/operators/System.Diagnostics.IsSupported.md` write `class "MSSQLDevice"` the same way. All of them work: `ClassLoader.Classes` is a `Schema.Objects`, so a class name resolves by Dataphor's own name resolution and an unqualified name matches a registered qualified one by its last component. Verified by running the PGSQLDevice page's first example through `dataphor d4 run --in-process` over a copy of the built `Libraries` folder: the unqualified form created a real PostgreSQL device and failed only at the database login, while a genuinely absent name fails much earlier with *Class alias "..." not found*. An exact-string check over registered names would therefore report these real pages as defects. The prototype described above saw none of this because it was scoped to the `System.` prefix, which these are not.
