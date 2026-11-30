description: Add a command that writes a whole set of reference pages out of a server's own database definitions in one step, instead of the current position where the product can describe one object at a time and only this repository's test suite assembles the pages.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, docs/reference/system-library/, src/engine/DAE/Schema/SystemCatalog.d4
difficulty: medium
tradeoffs: The pages this would generate are generated already — by a test fixture in this repository, on every build — so the command would serve somebody generating reference pages for *their own* libraries, which no customer has asked for; and the one documented reason to build it was that it would give the fixture a home outside the test project, which is a tidiness argument rather than a capability.
----
## Where this comes from

The plan's command table for the new command-line tool lists five groups, and `dataphor docs generate` is the fifth. Unlike the other four it has **no work item** in WS10's table, and the WS8 documentation decision explains why: the page-generation machinery it would carry already exists and already runs, as a test fixture.

What the engine ships is `System.Script`, a D4 operator that emits one catalog object's declaration. The reference pages under `docs/reference/system-library/` are built from it: a test fixture asks a bare server for every System operator's and scalar type's declaration, compares each with a checked-in file, and generates the 56 system-table pages whole. That fixture is the generator, and it runs on every build, which is what keeps the pages honest.

The old DocBook generator library that used to do this is parked under `legacy/` and stays parked, for reasons the plan records: most of it is template machinery with no job left, it hard-codes an absolute path from a developer's machine, and it silently emits nothing for an operator with no prose file at that path — so it could not produce a complete listing even when it ran.

The plan's one sentence about this command is conditional and worth quoting plainly: *if `dataphor docs generate` is ever built, the page-assembly code moves into that command's project and the fixture references it from there.*

## What a command would add that the fixture does not

One thing, and it is a real thing: it would work on **somebody else's catalog**. The fixture generates pages for the System library of a bare engine, because that is what this repository documents. An administrator or an application developer cannot ask the product to write a reference for *their* library's operators, types and tables — they get `System.Script`, one object at a time.

So the question this ticket exists to answer is whether anyone wants that. If a customer maintains a large D4 library and would use generated reference pages for it, the command is worth building and is not large: the generation rule is already written and proven, and the command would be connection options plus a library name plus an output folder.

## What it would look like

```
dataphor docs generate [connection options] [--library <Name>…] --output-directory <path>
```

One page per operator, scalar type, table and view of the named libraries, in the Markdown shape the existing reference pages use, plus a section index. No prose: the pages carry the declaration the engine emits and nothing else, which is also true of the generated system-table pages today, and for the same reason — no table or column in the system catalog carries a description tag, because none was ever written.

## What has to be decided first

- **Whether anybody wants it.** This is the question. Without a user the command is a second copy of a mechanism that already runs.
- **Where the generation code lives if it is built.** The plan's answer is the command's own project, with the fixture referencing it from there. That makes the shipped tool and the repository's own documentation gate the same code, which is the strongest version of this idea — and it also means the fixture's behaviour becomes a product surface, so a change made for a customer's library could move this repository's pages. Worth weighing before starting.
- **Whether a page set that is only declarations is useful to the person asking.** The product's own reference pages carry hand-written prose around the generated declarations; a generated-only set looks sparse. Somebody expecting documentation may be expecting the prose.
