description: The reference pages that list the configuration options for each storage device were written by hand twenty years ago and nothing checks them against the code, so an option that exists is missing from the page and a misspelled option name sat published for years. Compare the pages with the code and keep them compared.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/reference/libraries/SQLDevice.md, docs/reference/libraries/MSSQLDevice.md, docs/reference/libraries/PGSQLDevice.md, docs/reference/libraries/SimpleDevice.md, libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, src/engine/DAE/Device.Catalog/ClassLoader.cs, tools/docs-link-check/check_links.py
difficulty: medium
tradeoffs: Six missing table rows is a small amount of writing that a maintainer could simply do once without building anything, and a new gate in the documentation build has to be kept green by everyone who ever adds a property to a device class - which is a tax on device work in exchange for keeping a reference page honest that few readers open.
----
# Nothing checks a device's documented settings against the settings it has

A device is configured by writing attributes into its `create device` statement: `class "MSSQLDevice" attributes { "ServerName" = "...", "ShouldEnsureDatabase" = "false" }`. Those attribute names are not a fixed vocabulary — the engine sets them by reflection. `ClassLoader.SetProperty` (`src/engine/DAE/Device.Catalog/ClassLoader.cs:41`) looks the name up as a public property of the device class and **throws if there is no such property**, so every public settable property of a device class is an attribute a user may write, and every name that is not one is an error at device start.

The reference pages under `docs/reference/libraries/` carry a settings table per device. Those tables are hand-written 2007 text (the PostgreSQL one is new, written by hand in 2026). Nothing compares them with the device classes. The documentation gates that exist check other things: `tools/docs-link-check` resolves links and heading anchors, `tools/docs-size-check` caps the length of the architecture pages, `tools/docs-migration-notes` checks the migration-note format.

## What the drift is, measured

Measured 2026-12-09 by listing each device class's public properties that have both a getter and a setter, and comparing with the attribute names in that device's settings table.

| Page | Attributes in the table | Attributes the class has | Missing from the page |
|---|---|---|---|
| `SQLDevice.md` (settings common to every SQL device) | 27 — 26 on `SQLDevice` plus `ConnectionParameters`, which is on the `Schema.Device` base | 29 on `SQLDevice` | `CommandTimeout`, `MaxIdentifierLength`, `SupportsOrderByNullsFirstLast` |
| `MSSQLDevice.md` (settings specific to the SQL Server device) | 8 | 11 | `IsAccess`, `MajorVersion`, `ShouldReconcileRowGUIDCol` |
| `PGSQLDevice.md` (settings specific to the PostgreSQL device) | 8 | 8 | none — this page is correct and is the model for what the other two should look like |
| `SimpleDevice.md` | 2 | 2 | none |

`IsCaseSensitive` is a fourth property of `SQLDevice` with a setter but it sits inside `#if USEISTRING`, which is off, so it is not an attribute in a shipped build and is correctly absent from the page.

`CommandTimeout` is the one a reader is most likely to want and cannot find: it is how long a device waits for a command before giving up, it has a real default (-1, meaning the connectivity implementation's own default), and the class comment explains it. A reader of the published reference has no way to learn it exists.

## The wrong name this was found through

`MSSQLDevice.md` published the attribute as `ShoudEnsureOperators` — one letter short of `ShouldEnsureOperators`. A reader copying it out of the reference got, verified against a running engine on 2026-12-09:

```
Class "MSSQLDevice" does not contain a property named "ShoudEnsureOperators".
```

That one was fixed in the review of `bug-reference-prose-names-unshipped-devices` and is the only misspelling in the four tables today (`grep -rn "Shoud" docs/` is now clean). It is quoted here because it is the shape of defect this ticket is about: in the published reference since 2007, costing every reader who trusted it, and invisible to every check the repository runs.

## What correct looks like

**A settings table that names an attribute the device class does not have, or omits one it does, fails the build — naming the page, the attribute and which way round it is wrong.** The six missing rows above are written in the same pass, so the check lands green.

The check reads the device classes the way the engine does. Two ways to get the property list, and whoever picks this up should choose and say why:

- **Reflect over the built assemblies**, as `ClassLoader` does: load each device assembly out of `artifacts/layout/<config>/Libraries/`, find the types deriving from `Schema.Device`, and take their public get-and-set properties. Exact, and it needs a build — which is what `tools/docs-link-check` deliberately does not need, so this would be a test fixture under `tests/` rather than a step in the documentation workflow.
- **Parse the C# property declarations**, which needs nothing but the source tree and can run beside the other documentation checks, at the cost of being a regex over C# rather than the truth.

## What a plan would have to settle

- **Which pages are in scope.** The four device pages are the set today. A connection class is configured the same way (a `ConnectionStringBuilder`'s properties), and the `Schema.Device` base has settable properties of its own — `ConnectionParameters` is documented on `SQLDevice.md`, the others (`RequiresAuthentication` among them) are documented nowhere. Decide whether every device page repeats the base's attributes, one page owns them, or they stay undocumented, and say so on the page.
- **How the table says what the attribute means.** The two converted pages are HTML tables with a *Default Value* column that is empty on every row, the default being stated in prose inside the *Meaning* cell instead; `PGSQLDevice.md` is a Markdown pipe table doing the same thing without the empty column. A check that compares names does not care, but a check that compares defaults would, and the defaults are readable from the field initialisers. Comparing names only is a legitimate, complete answer — say if that is the choice.
- **What to do about a property that is settable but should not be documented as a setting.** Two of the six are like this. `MaxIdentifierLength` is the longest identifier the target system accepts, which each device states for itself in its constructor (PostgreSQL's is 63, SQL Server's is 128); attributes are applied after construction, so an attribute *does* override it — with a number the target system never agreed to. `IsAccess` is a vestigial flag for talking to a Microsoft Access database, which this release does not claim to support. Publishing either as a configuration option would invite a reader to set it; leaving either out fails a name-for-name check. So the check needs a way to record "a property, deliberately not a documented setting" — a list inside the check, or a marker in the source. This is the one real design decision in the ticket.

## Notes for whoever picks this up

- The measurement above is reproducible without a build: the property lists came from a short Python regex over the three device sources, and the documented names from `grep -o '<td><code>[A-Za-z0-9]*</code></td>'` on the two converted pages plus the first column of the Markdown table on `PGSQLDevice.md`. Re-measure before planning: these numbers are from 2026-12-09.
- `tickets/backlog/debt-doc-d4-examples-are-unchecked` is the same shape for a different artifact — the D4 code examples in the documentation, where the cheap high-signal check is that every `class "..."` string in an example resolves to a registered class. Whoever does one will have thought about the other's design question, and the two could share a fixture. They do not overlap: a class name is in a code block, an attribute name is in a table.
- `tickets/backlog/feat-reference-library-generated-sections` generates the *operator* and *schema* sections of these same pages from a running server. The settings tables are explicitly not part of it — a device attribute is a C# property, not a catalog object, so it cannot be read from the catalog the way an operator can. The two want the same fixture and different sources.
- A device attribute is part of the compatibility surface: an existing application's `create device` statement contains these names. This ticket only writes documentation and a check — if it ever looks like renaming a property, that is a different ticket and goes to `blocked/`.
