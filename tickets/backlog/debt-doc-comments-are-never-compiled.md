description: The explanatory comments above the code in this repository are never checked by anything, so a comment that points at a type or method which has since been renamed or deleted keeps pointing at nothing and no build, test or review notices. Turn on the compiler's own check for them and clear what it reports.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: Directory.Build.props, src/engine/DAE/CLI.cs, src/engine/DAE/Schema/Assembly.cs, src/engine/DAE/Schema/ScalarType.cs, src/engine/Server/Server/InstanceManager.cs, src/engine/Base/DisposableList.cs, tests/UI.Tests/ControlConstruction.cs
difficulty: medium
tradeoffs: The warnings are invisible today and nothing is broken at run time by any of them, so a maintainer could reasonably say that 114 comment repairs buy nothing a reader of the comment would not work out, and that turning the check on means every later ticket pays for a stricter build.
----
## What is wrong

The C# compiler validates the documentation comments above each type and member - that the markup is well formed, and that every cross-reference in it names something that exists - but only when a project is asked to produce a documentation file. **No project in this repository asks.** `grep -rln "GenerateDocumentationFile\|<DocumentationFile" --include=*.csproj --include=*.props --include=*.targets .` (excluding `legacy/`) finds nothing, so the compiler silently discards every documentation comment and never reports a thing about it.

That matters here more than it would in most repositories, because this one deliberately carries its reasoning in those comments: a reader is sent from one member to another by cross-reference constantly, and a stale pointer is the one kind of comment rot that is both certain to mislead and mechanically detectable.

## What it costs today, measured

Building the whole solution with the check on - `dotnet build Dataphor.slnx -p:GenerateDocumentationFile=true` with the "missing comment" warnings suppressed (`CS1591`, `CS1573`, `CS1572`, `CS1712`; otherwise the output is thousands of lines about members with no comment at all, which is not the subject) - reports **114 warnings in 19 files**, measured 2026-12-14:

- **42 `CS1574`**, a cross-reference naming something that cannot be resolved. These are the ones that mislead a reader: for example five in `src/engine/DAE/CLI.cs` naming `IRemoteServerScript`, `Batches`, `IRemoteServerBatch` and `IRemoteServerCursor`, and one in `tests/UI.Tests/ControlConstruction.cs` naming `Dispose()`.
- **70 `CS1570`**, markup that is not well formed - an unclosed tag, a mismatched end tag, a bare `&` or `<`. `src/engine/Server/Server/InstanceManager.cs` alone accounts for a run of them.
- **2 `CS1587`**, a documentation comment attached to something that cannot carry one, so it is not documentation at all.

Nothing is broken at run time by any of this; the cost is entirely to a reader, and it is a cost that grows, because nothing stops the next stale pointer from being added.

## What should be true

A cross-reference that names nothing should fail the build, the way an unresolvable identifier in code does. The shape that gets there:

- `Directory.Build.props` sets `GenerateDocumentationFile` for the whole tree, with the "missing comment" warnings (`CS1591` and its relatives) suppressed there as well - requiring a comment on every public member is a different and much larger decision, and is explicitly **not** what this ticket asks for.
- The 114 existing warnings are repaired, not suppressed. A cross-reference whose target was renamed is repointed; one whose target was deleted becomes plain text naming what the thing used to be, or goes.
- `CS1574`, `CS1570` and `CS1587` become errors once the tree is clean, so the class cannot come back. That is the whole point of the ticket - the repair without the gate buys a few months.

Two things to be careful of. Projects that set `NoWarn` of their own lose the inherited suppression list, the way `D4Runner.csproj` already does with `649` (the note at `Directory.Build.props:150` records this hazard); any project that needs its own `NoWarn` has to write `$(NoWarn)` into it. And a documentation file per project is a new build output - check it lands in `artifacts/` with the rest and is ignored, and that nothing in `tools/layout` starts copying it.

## Why it is filed rather than fixed

Found while reviewing `debt-every-server-backed-fixture-writes-its-own-alias`, whose implementer reported "0 errors, no CS1574 (grepped)" for a change that added several cross-references. The grep was sound and the references did all resolve - checked by building those three projects with the check on - but the reported evidence was worth nothing, because that warning cannot be emitted in this tree at all. The next reviewer will make the same check and get the same empty answer.
