description: A setting that controls whether a database connection asks for per-user credentials could only be turned off, never on, because the code that stored it discarded the value given to it. It now stores what it is given, with a test covering both directions.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/DeviceRequiresAuthenticationTest.cs, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv, docs/developers-guide/devices.md
----
## What landed

**One line of engine code.** `src/engine/DAE/Schema/Device.cs:1254` — the `RequiresAuthentication` setter stored `false` whatever it was given; it now stores `value`. Nothing else in that file changed, and `MemoryDevice`'s constructor line (`RequiresAuthentication = false`) was deliberately left alone: it passes `false` and so behaved and behaves identically, but it now reads as what it does.

That setting decides whether `Device.GetDeviceSessionInfo` (same file, line 1276) resolves a *device user* — a per-Dataphor-user login for that device, created by the `CreateDeviceUser` operator — before connecting, instead of connecting as the single login the device definition names in its own `UserID` and `Password`. The setting defaults to on (the base constructor assigns the field directly, which is why nothing in the tree noticed the broken setter), so the only reason anyone ever writes the attribute is to turn it *off* — the direction that worked. The behaviour change is therefore narrow and bounded: a connection differs only where a definition or a device setting explicitly says `"RequiresAuthentication" = "True"` **and** a device user is defined for the Dataphor user connecting. There, the connection is now made as the device user rather than as the device's own `UserID`. Where no device user is defined, `ResolveDeviceUser(..., mustResolve: false)` returns null and the code falls through to the device's own `UserID` exactly as before.

**The reproduction**, `tests/DAE.Server.Tests/DeviceRequiresAuthenticationTest.cs` — one case, one behaviour: that a device definition's `RequiresAuthentication` attribute reaches the running device. It creates two in-memory devices, one with the attribute `"True"` and one `"False"`, and asserts each reports what its definition asked for. The `"False"` arm is asserted on purpose even though it already worked: it is what would catch someone later making the property read-only. Derives from the existing `DeviceClassAttributeFixture`, so it needs no database server. No coverage-manifest entry — this is a C# fixture, not a D4 script.

**Docs.** A migration-notes entry on `docs/migration-notes/devices-and-connections.md` (with its `pages.tsv` line), and one paragraph in `docs/developers-guide/devices.md` after the existing `UserID`/`Password` note saying that a device looks for a device user by default and that `"RequiresAuthentication" = "False"` makes it connect as its own `UserID` instead. The attribute had never been documented.

## Measured

- `dotnet build Dataphor.slnx` — 0 errors.
- The ticket's targeted filter, run once with the fix in place: `dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~DeviceRequiresAuthenticationTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~ServerLinkUserRollbackTest"` → **31 passed, 0 failed, 36 s** (30 pre-existing plus the new case).
- **The new case red without the fix**: the setter was reverted to `= false`, the test project rebuilt, and the new fixture alone run — 1 failed (`Expected: True, But was: False` at line 26). Then restored and the whole filter re-run green, as above.
- `python tools/docs-migration-notes/check_notes.py` → 265 entries on 21 pages, **0 errors**. `python tools/docs-size-check/check_size.py` → 45 files checked, **0 over the limit** (the devices page is well under its 4,000-word cap).

No pre-existing failures surfaced.

## What a reviewer should look at

- **The `Look for` cell of the new migration-notes entry** is `` `RequiresAuthentication`, `CreateDeviceUser`, `UserID` ``. All three are strings an application's own author writes — the class attribute, the operator a catalog script calls, the sibling attribute. Worth a second opinion on whether a deployment would more likely grep for the device-setting spelling instead.
- **The developers'-guide paragraph is longer than the ticket's "one sentence".** It took two: one for the default lookup-and-fall-back behaviour, one for what `"False"` does and that the internal devices are what use it. Trim if that reads as padding.
- **The migration-notes entry is long** — it has to state the two-condition case precisely, because "per-user logins start being used" is alarming without the bound on it. It could be cut roughly in half by dropping the paragraph about why writing the attribute is rare.

## Known gaps, deliberately

- **No test of the behaviour the setting actually controls** — that a device whose setting is on connects as the resolved device user. The engine-level path (`GetDeviceSessionInfo`) is unchanged by this ticket, and exercising it end to end means a device that really connects somewhere, i.e. a live SQL Server, which is not reachable here. The test pins the half this ticket changed: that the definition's value reaches the live object.
- **Line endings were briefly mangled.** A `sed -i` during the red/green measurement rewrote the whole of `Device.cs` to LF; it was converted back to CRLF and `git diff` confirms the file is a one-line change again. Worth one glance at `git diff src/engine/DAE/Schema/Device.cs` to confirm the same.
- **A dropped attribute still stays on the live object.** `alter device D alter class { drop "RequiresAuthentication" }` leaves the running device at the dropped value rather than the class default. That is the whole subject of `bug-dropped-class-attribute-stays-on-the-live-object` (in `tickets/fix/`, with a `NOTE:` at the site) and is a decision a maintainer has to make for every class attribute at once. This fix adds one more attribute to the set that ticket covers; it is evidence for it, not new work, and nothing here touched `DDLNodes.cs`.
- **Altering the setting on a running device takes effect** for the next device session, while already-open device sessions keep the `DeviceSessionInfo` they were given. That is how every other device property already behaves through that path; no `CheckNotRunning` guard was added, on purpose — consistency is the behaviour to keep.
- **A device setting naming the attribute is still swallowed on failure** by `ApplyDeviceSettings`, which logs and continues. Untouched here.

## Review findings

No tripwires parked and no tickets filed: the two conditional concerns above (the dropped-attribute path, the alter-while-running path) are each already recorded — the first as an open ticket with a `NOTE:` at its site, the second as the documented behaviour of that code path — so neither owes a new note.
