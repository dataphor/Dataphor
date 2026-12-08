description: A setting that controls whether a database connection asks for per-user credentials cannot be turned on: whichever value a definition gives it, the code stores "off". Make it store what it is given.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/DeviceRequiresAuthenticationTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeFixture.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv, docs/developers-guide/devices.md
repro: verified
difficulty: easy
----
## What is wrong

Every storage device has a `RequiresAuthentication` setting, which says whether the server looks up a *device user* - a per-Dataphor-user login for that device, created by `CreateDeviceUser` - before it connects, instead of connecting as whatever single login the device definition itself names. A device definition can set it, as a class attribute of the `create device` statement, and a deployment can set it per instance as a device setting. Its setter throws the value away:

```csharp
// src/engine/DAE/Schema/Device.cs:1251
public bool RequiresAuthentication
{
	get { return _requiresAuthentication; }
	set { _requiresAuthentication = false; }
}
```

So the setting can be turned off and never on. The base constructor assigns the field directly (`_requiresAuthentication = true`, line 646), which is why the default is nonetheless "on" and why nothing in the tree has noticed.

**Measured, 2026-12-08** (this is what moved the ticket from `repro: static` to `repro: verified`). A throwaway NUnit case over `DeviceClassAttributeFixture` on an in-process server, creating two in-memory devices:

```
create device AuthOnDevice class "System.MemoryDevice" attributes { "RequiresAuthentication" = "True" };
create device AuthOffDevice class "System.MemoryDevice" attributes { "RequiresAuthentication" = "False" };
```

`AuthOnDevice.RequiresAuthentication` came back **False** (`Expected: True, But was: False`). With `value` written in place of `false` in the setter, both devices reported what their definition asked for, and the 30 tests of the device-adjacent fixtures listed under *Tests to run* all passed. The temporary case and the one-word patch were both reverted; this ticket is where they land.

`git log -L 1250,1255:src/engine/DAE/Schema/Device.cs` puts the line in the initial open-source commit, unchanged since except for the field-renaming convention pass (`01f32a20`). It is not a consequence of the port.

## What it controls, and how far the correction reaches

`Device.GetDeviceSessionInfo` (`src/engine/DAE/Schema/Device.cs:1276`) resolves a device user **only** when the setting is on, and falls back to the device's own `UserID` and `Password`, and then to the Dataphor session's own user id and password. For a SQL device that is the difference between each Dataphor user reaching the database as themselves and every user reaching it as the one login the device was given.

The reach of the correction is narrower than that sounds, and worth stating exactly, because it is what makes this a repair rather than a decision for a maintainer. The resolution is `ResolveDeviceUser(this, user, mustResolve: false)`, which returns null when no device user is defined for the connecting user, and the code then falls through to the device's own `UserID` exactly as before. So after the fix, a connection changes **only** where both of these hold:

- the definition or a device setting says `RequiresAuthentication = "True"` explicitly - the setting is on by default, so the only reason to write it at all is to turn it *off*, and writing `"True"` on a device whose class does not already turn it off is a no-op either way; and
- a device user is defined for the Dataphor user connecting.

A deployment that wrote `"True"` and defined device users asked for per-user logins in two places and has been getting neither. Nothing reports it today: a device user that is never consulted looks exactly like one that was consulted and matched.

Three devices turn the setting off through the setter and are unaffected whichever way it behaves, because the value they pass is already `false`: `MemoryDevice` (`src/engine/DAE/Device.Memory/MemoryDevice.cs:29`) and, through it, `CatalogDevice` and `ApplicationTransactionDevice`. These are the internal devices the property's own doc comment is about, where the engine manages access itself. Nothing else in the tree calls the setter, and no `.d4`, `.d4l` or coverage script in the repository sets the attribute.

## The decision, and why it is this one

The ticket arrived framed as a choice for a maintainer: make the setter honour its argument, or delete the setter so the code says what it does and a definition naming the attribute fails. **Make it honour its argument.** The second option was filed as the one that "keeps today's behaviour exactly", and it does not:

- Class attributes are applied by reflection (`ClassLoader.SetProperty`, `src/engine/DAE/Device.Catalog/ClassLoader.cs:41`). Remove the setter and `create device D class "..." attributes { "RequiresAuthentication" = "False" }` stops executing - and `"False"` is the direction that *works today* and the only direction anyone has a reason to write, the setting being on by default. That breaks a statement a catalog rebuild script can contain, which this project's rules name as an application surface outright. The option sold as the conservative one is the one that breaks a working statement.
- It would also not fail the way the ticket expected. `ClassLoader.SetProperty` finds the property by name and calls `SetValue`, so a read-only property raises .NET's *property set method not found*, not the `PropertyNotFound` error D4 raises for a name no property matches. Making it fail cleanly would mean changing `SetProperty` as well.

Against that, honouring the argument leaves every statement executing exactly as it does now and changes runtime behaviour only in the two-condition case above - where the change is to do what the definition says. That is a change an application can notice, so it needs the migration-notes entry below; it is not a break of a compatibility surface that needs routing to a human.

## What else is at the same mechanism, and is not this ticket

- **A dropped attribute stays on the live object.** `alter device D alter class { drop "RequiresAuthentication" }` will leave the running device at the dropped value rather than the class default, because the drop loop in `AlterNode.AlterClassDefinition` never touches the live instance. That is the whole subject of `bug-dropped-class-attribute-stays-on-the-live-object` (in `tickets/fix/`, with a `NOTE:` at the site), which is a decision a maintainer has to make for every class attribute at once. This fix adds one more attribute to the set that ticket covers; it is evidence for it, not new work, and **nothing in this ticket should touch `DDLNodes.cs`**.
- **Altering it on a running device takes effect.** The `create` and `alter` loops of the same function do apply to the live instance, so `alter device D alter class { alter "RequiresAuthentication" = "True" }` on a running device will change what the next device session authenticates as, while device sessions already open keep the `DeviceSessionInfo` they were given. That is how `MaxRowCount`, `ConnectionParameters` and every other device property already behave through that path. Do not add a `CheckNotRunning` guard for this one property; consistency is the behaviour to keep.
- **A device setting naming it is swallowed on failure.** `ApplyDeviceSettings` logs and continues when a setting cannot be applied. Unchanged by this ticket and not to be changed in it.

## The reproduction to land

A new fixture over the existing `DeviceClassAttributeFixture`, which already has the helpers this needs (`Device(name)` reads the live catalog object) and needs no database server. This is the measured case above, verbatim; it was red before the one-word change and green after.

```csharp
/// <summary>
/// What a device definition's RequiresAuthentication attribute leaves on the running device. The setter used to discard its
/// argument, so the setting could be turned off and never on; the in-memory device is what the case sets it on, because
/// nothing outside the engine is needed to create one.
/// </summary>
[TestFixture]
public class DeviceRequiresAuthenticationTest : DeviceClassAttributeFixture
{
	[Test]
	public void TestRequiresAuthenticationAttributeIsApplied()
	{
		Process.Execute("create device AuthOnDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };", null);
		Process.Execute("create device AuthOffDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"False\" };", null);

		Assert.That(Device("AuthOnDevice").RequiresAuthentication, Is.True, "set to True");
		Assert.That(Device("AuthOffDevice").RequiresAuthentication, Is.False, "set to False");
	}
}
```

Both directions are asserted on purpose: the `"False"` arm is the one that works today, and it is what would catch the read-only-property option being reached for later. One case, one behaviour - that a device definition's `RequiresAuthentication` attribute reaches the running device - so do not split it in two.

The file needs the licence header every file in `tests/DAE.Server.Tests` carries, and the fixture's own style; copy the shape from `tests/DAE.Server.Tests/DeviceClassAttributeRerunTest.cs`. No coverage-manifest entry: this is a C# fixture, not a D4 script.

## Documentation this change owes

- **A migration-notes entry**, on `docs/migration-notes/devices-and-connections.md` - the page for the devices and "what reaches a back end differently", and the page the `ConnectionParameters` device-attribute entries are already on. Say that the attribute and the device setting now take effect in both directions where before they could only turn the setting off, and that a connection changes only on a device that explicitly says `"True"` *and* has device users defined, where it will now connect as the device user rather than as the device's own `UserID`. `Look for`: `` `RequiresAuthentication`, `CreateDeviceUser`, `UserID` ``. `What to do`: nothing for a device that does not name the attribute; on one that sets it to `"True"`, expect per-user device logins to start being used, and remove the attribute (or the device users) to go on connecting as the device. The page measured 1,723 words on 2026-12-08, well under its 4,000-word cap - re-measure rather than trusting that number.
- **A `pages.tsv` line** for the new entry: run `python tools/docs-migration-notes/check_notes.py`, copy the key out of its "no … line assigns it a page" finding, add the row, and run it again clean. Then `python tools/docs-size-check/check_size.py`.
- **One sentence in the developers' guide**, `docs/developers-guide/devices.md`, directly after the existing line "Note that the authentication information for the device can also be specified using the UserID and Password attributes of the device class definition." (near line 178, in the device-user example that `CreateDeviceUser` script sits in): that a device looks for a device user by default, and that `"RequiresAuthentication" = "False"` on the class definition makes it connect as its own `UserID` instead. The attribute has never been documented, and until this fix only half of it worked.

## Tests to run

Targeted only, per `tickets/rules/10-dataphor.md`. Build first (`dotnet build Dataphor.slnx`), then the new fixture together with the device-adjacent fixtures the setter can reach:

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DeviceRequiresAuthenticationTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~ServerLinkUserRollbackTest"
```

That set without the new fixture was run with the patch applied on 2026-12-08: 30 passed, 28 s. No D4 coverage script sets the attribute (the `Devices` and `SerializationDevices` scripts do not), so no script filter is owed; the live SQL Server fixtures need a server and are not reachable here. Name the filter in the handoff.

## TODO

- Write `value` in place of `false` in the `RequiresAuthentication` setter, `src/engine/DAE/Schema/Device.cs:1251`. Nothing else in that file changes; `MemoryDevice` keeps its constructor line, which now reads as what it does.
- Add `tests/DAE.Server.Tests/DeviceRequiresAuthenticationTest.cs` as given above, with the licence header and tabs/CRLF to match its neighbours.
- Add the migration-notes entry to `docs/migration-notes/devices-and-connections.md` and its `pages.tsv` line; run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` clean.
- Add the one sentence to `docs/developers-guide/devices.md` after the `UserID`/`Password` note.
- Build, then run the targeted filter above; report in the handoff what was run and that the new case fails without the setter change (it was measured both ways before this ticket was written).
