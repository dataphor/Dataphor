description: The engine silently ignores any setting whose name it does not recognise, and a new test catches typos in the engine's own family of settings only. The user-interface family is four times as large and has no such check, so a typo there still does nothing for ever.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/MetadataTagNameTest.cs, libraries/Frontend/Source/Derivation/Derivation.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, libraries/SQLDevice/Source/SQLDevice.cs, docs/reference/tags.md
difficulty: hard
tradeoffs: The user-interface family of settings is composed rather than listed - a name is built at run time out of a page kind, a relationship kind and a setting name - so unlike the engine's family there is no finite set of valid names to compare against, and a check would have to encode that naming scheme and then be kept in step with it; a maintainer may reasonably decide that the derived-form golden tests already catch a setting that does nothing, because a form derived with a misspelled setting differs from its golden.
----
## What this is

A D4 object can carry *tags* — named settings written into the statement that creates it, such as `tags { Frontend.Title = "Customer" }`. Several parts of the product read tags, each under its own name prefix, and **a tag whose name nothing recognises is not an error**: it is kept and never read. That is deliberate, because an application may hang its own settings on its own objects. The cost is that a misspelled setting in a shipped script does nothing at all, silently, for ever.

`debt-check-dae-metadata-tag-names` added a test that catches this for the prefix `DAE.`, the engine's own family: it parses every D4 script in the repository, collects the tag names, and reports any `DAE.` name the engine does not read. It found three misspellings, the oldest of them about twenty years old. **It deliberately covers that one prefix and no other.** This ticket is the same check for the rest.

## The other families, and how much of the repository they cover

Measured 2026-12-12 over the 323 D4 scripts under `src/engine`, `libraries`, `samples` and `tests/libraries`, and over the tag reads in the C# under `src` and `libraries`:

| Prefix | What reads it | Distinct names declared in the scripts | Read at |
|---|---|---|---|
| `DAE.` | the engine | 26 | covered already |
| `Frontend.` | the derivation engine and the user-interface clients, which build forms from the schema | 157 | `libraries/Frontend/Source/Derivation/Derivation.cs` and the client node classes |
| `Storage.` | the devices — how a value is stored in a back end | 9 | `libraries/SQLDevice/Source/SQLDevice.cs`, `src/engine/DAE/Device.Memory/MemoryDevice.cs` |
| `Catalog.` | the catalog device — how an object is cached | 4 | `src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs` |

`Storage.` and `Catalog.` look like the `DAE.` case: a small vocabulary, mostly read from string literals, where listing the names and comparing is the whole job.

## Why `Frontend.` is the hard one, and the real question

The `DAE.` check works because that family is almost a flat list — 48 names appear as string literals in the engine's C#, and two small families are composed at run time from sets the check can read off the engine's own types. The user-interface family is not like that. `Derivation.cs` builds a name out of up to four parts at run time: a setting name, the kind of page being built, the kind of relationship between two tables, and the direction of that relationship, falling back from the most specific name to the least. So the set of valid names is a **naming scheme**, not a list, and a check has to decide how much of that scheme to encode.

That is the decision a plan for this ticket has to make, and there are at least three honest answers: encode the scheme and accept that it has to be kept in step with `Derivation.cs`; check only the last part of a name against the set of setting names, which catches a misspelled setting but not a misspelled page kind; or leave `Frontend.` out and do `Storage.` and `Catalog.` only, which is cheap and covers two more families.

## Use cases and expectations

- An engineer adds `Frontend.Titel = "Customer"` to a table variable in a shipped script, runs the suite, and is told the name is not one anything reads, naming the file and the line.
- An application's own `MyApp.Whatever` on its own object is still not reported: the check is about the prefixes the product itself owns.
- Whatever is decided about `Frontend.`, the decision is readable — either the check covers it, or there is a note saying why it does not and what catches a typo there instead.

## Notes for whoever picks this up

- There is a second, smaller gap beside this one, and it may belong in the same pass or in a documentation ticket of its own: `docs/reference/tags.md` documents 9 of the engine's 67 tag names. The `DAE.` check's recognised-name list is now the complete inventory, so comparing the two is cheap — but writing the 58 missing sections is not, and nobody has estimated it. The check's failure message already tells whoever adds a new tag reader to document it, so the gap stops growing either way.
- `tickets/backlog/debt-device-settings-tables-are-unchecked` and `tickets/backlog/debt-doc-d4-examples-are-unchecked` are the same shape for different artifacts — a hand-written name in a shipped file that nothing compares with the code. Whoever does one will have thought about the others' design question.
- `tickets/backlog/feat-revive-dropped-reference-documents` covers a 2004 document that described, among other things, how the derivation engine chooses between tags when several could apply and what it does with a tag it does not recognise. If that document is revived, it is the written authority for the naming scheme this check would have to encode.
