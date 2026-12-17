description: Removing one of a storage device's settings takes it out of the saved definition but leaves the running device using the old value, and there are three defensible answers to what the running device should use instead, so a maintainer has to pick one before this can be fixed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/ClassLoader.cs, src/engine/DAE/Compiling/Compiler.cs, docs/migration-notes/d4-transactions.md, tests/DAE.Server.Tests/DeviceClassAttributeFixture.cs
repro: verified
----
**Blocked because the specification is silent, and the answer is a judgment call rather than a reading.** D4's grammar (`docs/reference/d4-grammar.md:670`) gives the syntax for removing a setting from an object's class definition and says nothing about what the running object should hold afterwards; the reference pages for the devices do not say either. Three answers are defensible and each is something an administrator could notice. **What unblocks this: pick one of the three options below.** Each says exactly what then happens — two of them become an `implement/` ticket, the third is a one-line code comment and this ticket closes.

**Revisited 2026-12-17 against the owner's statement that upgrading an existing server, and especially an existing catalog, is not a requirement.** Unaffected: no stored format or catalog is involved; the fix touches one statement's live effect. Option C's support ("today's behaviour is 3.1's") is about behaviour parity, not upgrade, and stands or falls with whether the owner wants 3.1 parity where 3.1 was wrong.

## What goes wrong

Some D4 objects are backed by a .NET class, and the statement that creates one carries a *class definition*: the class name plus named attributes that are applied to the live object as properties. A memory device's row limit is one of those, set by `alter device D alter class { create "MaxRowCount" = "100" }` and removed by `alter device D alter class { drop "MaxRowCount" }`.

The removal only half works. The attribute comes out of the saved definition — the device scripts out as if the setting had never been there — and the running device keeps the value. Until the server is restarted it goes on enforcing a limit nothing in the catalog mentions.

Measured on 2026-12-08 at commit `9b00cc8f`, driving the built command-line tool against an in-process engine (`dataphor d4 run --in-process`):

```
create device RowLimitDevice class "System.MemoryDevice";
alter device RowLimitDevice alter class { create "MaxRowCount" = "1" };
create table RowLimitTable in RowLimitDevice { ID : Integer, key { ID } };
insert table { row { 1 ID } } into RowLimitTable;
alter device RowLimitDevice alter class { drop "MaxRowCount" };
insert table { row { 2 ID } } into RowLimitTable;
```

The last statement fails:

```
Runtime error: Maximum physical row count (1) exceeded for table "General.RowLimitTable" in device
"General.RowLimitDevice"; to enable unlimited rows (with possible performance implications) use:
alter device General.RowLimitDevice alter class { alter "MaxRowCount" = "-1" };
```

and `Script(Name('General.RowLimitDevice'))` in the same instance afterwards emits

```
create device .General.RowLimitDevice
 reconciliation { mode = {command}, master = server } class "System.MemoryDevice";
```

— no row limit at all. So the administrator is told to change a setting that, as far as the catalog is concerned, does not exist.

## Where it is

`AlterNode.AlterClassDefinition` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1119`). Its three loops are not symmetric: the `alter` and `create` loops set the property on the live object through `ClassLoader.SetProperty` when there is one, and the `drop` loop only edits the stored definition. Present in the initial open-source commit; not a port consequence.

The *rollback* face of the same two lines — the undo of a created attribute, which the engine used to express as a drop — was fixed by `bug-rolled-back-class-attribute-stays-on-the-live-object` (landed; see `tickets/complete/1-bug-rolled-back-class-attribute-stays-on-the-live-object.md`), which left the `NOTE:` above this loop pointing here. That fix no longer replays an inverse alteration, so **this loop is now reached only by a forward statement** — whichever option is picked changes forward behaviour only. The rollback instruction already records the live property's value before a drop runs (`AlterClassDefinitionInstruction`, `src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:641`), so a rolled-back drop puts the old value back whatever is decided here, and none of the options needs that instruction changed.

The same two lines have a **second, independent defect** — dropping a setting by a name the definition does not carry reports *Index was outside the bounds of the array* instead of naming it. That one needs no decision and is filed as `implement/bug-dropping-an-unknown-device-setting-reports-an-array-error`. It is deliberately not waiting behind this ticket. Whichever of the two lands second rebases onto the other; they are two lines apart.

## What narrows the choice (measured 2026-12-08)

Three readings that change the picture from how this was first written, and that should be believed over the earlier framing:

- **Only devices are affected.** The live-object path exists at exactly one of the nine call sites of `AlterNode.AlterClassDefinition`: `AlterDeviceNode` (`DDLNodes.cs:2885`) passes the device. Scalar types, operators, representations and accessors all pass nothing, so for them the drop already does the whole job. This is not a general "objects backed by a class" question — it is a device question.
- **No device constructor in this repository does anything but assign fields.** Read all ten: `Schema.Device`, `MemoryDevice`, `CatalogDevice`, `ApplicationTransactionDevice`, `ServerCatalogDevice`, `FrontendDevice`, `SQLDevice`, `MSSQLDevice`, `PostgreSQLDevice`, `SimpleDevice`. Every device's start-up work — opening a connection, making a directory, reading a back end's version — is in `InternalStart`, not the constructor. The objection that reading a default by constructing a throwaway device "runs a device constructor for its side effects" is, for every device the product ships, not true.
- **The server already constructs a device from a class definition routinely.** `Compiler.cs:9422` does it on every `create device`, with constructor arguments `(int objectID, string deviceName)`, and the same path runs for every device at catalog load. Constructing one more is not a new kind of act.

What has not changed: "the value the object would have held had the attribute never been set" is the property's default on a freshly constructed object of that class, and the server holds no record of it. There is no fourth source for that number — a device's defaults are set partly in field initializers and partly in constructor bodies (`MemoryDevice` sets `IgnoreUnsupported` in its constructor), so nothing short of constructing an object can read them.

## The three options

**Option A — restore the class default (recommended).** On a drop against an object with a live instance, construct a throwaway object of that instance's own type, read the dropped property from it, and set that value on the live instance. The statement then does what it says: after the reproduction above, the second `insert` succeeds and the device enforces no limit, matching the catalog. Proposed text for the capability, for the reference and the migration notes: *Removing a setting from a device's class definition puts the running device back to the value it would have had if the setting had never been named.*

What it costs: the drop loop needs a constructor to call. The live instance's type comes from `instance.GetType()`, but the arguments do not come for free — devices take `(int, string)`, which is guaranteed by `Schema.Device` and is what the compiler already passes, so the implementation would construct that shape when the instance is a `Schema.Device` and leave anything else exactly as today (with a `NOTE:` saying so). A custom C# extension could still ship a device whose constructor does real work, and that device would now have its constructor run once per dropped attribute; the note should say so. A cheaper-at-drop-time variant, if a maintainer prefers no throwaway: have `ClassLoader.CreateObject` capture each settable property's value before it applies the definition's attributes, and have the drop read from that capture. It is correct in more cases and touches every object the class loader builds, which is the larger change; it is the alternative worth asking for if Option A's throwaway is the objection.

**Option B — refuse the statement.** The same function already refuses to change the *class name* of an object with a live instance (`RuntimeException.Codes.UnimplementedAlterCommand`); a drop could refuse the same way. Honest, two lines, and it never leaves the running server disagreeing with its catalog. Rejected as the recommendation because the refusal cannot be narrowed to the cases that matter: a device holds the property whether or not it has been started, so the refusal would have to apply always, which removes `alter class { drop … }` for devices entirely — and devices are the only objects it half-works on. Removing a working statement is the thing a compatibility-first port should not do, even when what it does today is wrong. The administrator's alternative — `alter "MaxRowCount" = "-1"` — has the same effect on the running device and leaves the setting visible in the emitted `create device` statement rather than absent, so it is not quite the same thing.

**Option C — write the limitation down and keep the behaviour.** Cheapest, and what the previous release did. Earlier triage leaned this way (`tickets/.garden-report.md`: *"Every fix is visible … and today's behaviour matches 3.1, so it stays in the backlog until someone meets it."*). If this is the answer, the whole of this ticket is one accepted-tradeoff comment replacing the `NOTE:` above the drop loop:

```
// NOTE: accepted tradeoff - dropping a class attribute does not reach the live instance: the running object keeps the
// value the dropped attribute set until the server restarts, where a created or altered attribute is applied below.
// Weighed 2026-12-08 against restoring the class default (needs a throwaway object constructed to read it) and against
// refusing the statement (removes it for devices, the only objects it half-works on), and today's behaviour kept because
// it is 3.1's. Revisit if an administrator meets it in practice, or if a setting lands whose stale value is worse than a
// row limit.
```

and `docs/migration-notes/d4-transactions.md` already carries the sentence this needs (*"Dropping an attribute still leaves the property it set in place; nothing about that changed"*), so nothing else changes and the ticket closes.

## What happens if we do nothing

The defect stays as it is: an administrator who removes a device setting rather than changing it gets a server that enforces the removed setting until the next restart, and an error message pointing at a setting the catalog does not hold. Nobody has met it — nothing in this repository's libraries, samples or coverage scripts uses `alter class { drop … }` at all (the three `alter class` lines in the tree are all `alter "MaxRowCount" = "-1"` on `System.Temp` in test-library register steps) — and the recovery is a restart. Doing nothing is also Option C without the comment, which is worse than Option C: the next reviewer re-discovers and re-files it, as has already happened once.

## Reversibility

All three are reversible in a point release. A and B change what one statement does, with one code site and no on-disk or wire format involved; C changes nothing at all. Option A is the only one that needs a migration-notes entry under *D4 transactions and rights* (which carries the current statement of the behaviour and would have to be corrected) as well as a line in the reference wording above. Option B needs one under *D4 language* for the new refusal.

## Not the answer, and why

The architectural fix — have the live object read its settings from its class definition instead of caching them in .NET properties, so that a dropped attribute takes effect with nothing to put back — would make the bad state unrepresentable, which is the rung this project's rules ask to be climbed first. It is out of proportion: `ClassLoader.SetProperty` is how every class-definition-backed object in the product and in every custom C# extension is configured, the properties are read on hot paths (`MemoryDevice.cs:514` reads `MaxRowCount` per inserted row), and the public property surface is itself a compatibility surface that extensions build against. Recorded here so the next reader does not re-derive it.

## How a fix to Option A or B would be confirmed

The reproduction above, as a case over `DeviceClassAttributeFixture` (`tests/DAE.Server.Tests/DeviceClassAttributeFixture.cs`), which already has the device, row-limit and emitted-create-statement helpers: a memory device given a row limit, the limit dropped, and the live device's limit asserted (Option A) or the statement's refusal asserted (Option B). It needs no database server. A new fixture is the place for it rather than `DeviceClassAttributeRollbackTest`, whose name is about rollback; the two siblings over this fixture are one theme each.
