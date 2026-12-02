description: A Dataphor server that is reachable over the network and still has no password on its built-in administrator account says nothing about it; make it warn in its own log, every time it starts, and say how to fix it.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server.Hosting/DataphorServiceHost.cs, src/engine/DAE/Server/Engine.cs, tests/DAE.Server.Tests/, docs/users-guide/dataphor-service.md
difficulty: medium
----
## What is wrong

The built-in `Admin` account is created with an empty password and nothing ever says so. `Engine.InternalRegisterCoreSystemObjects` creates it as `new Schema.User(AdminUserID, "Administrator", String.Empty)` on the first run against a new catalog, and `Admin` is an account from which, as `docs/users-guide/security.md` already states, no right can be revoked. So a hosted instance that nobody has hardened accepts a full-rights login from anyone who can reach its port, with no password at all, and the only way to find that out today is to look.

This ticket is the half of the problem that needs no decision: **say so, loudly, in the place an operator looks.** Whether a new instance should be *required* to have an administrator password — and which of the five ways an instance comes into existence that requirement would cover — is the other half, and it is an owner's call: it is written up as `security-admin-default`, which waits on a decision. Nothing here depends on how that lands, and the warning this ticket adds stays useful afterwards for the instances that already exist.

## Where the warning goes, and why not somewhere simpler

Not in the engine. `Server` runs in three quite different situations and only one of them is exposed: the in-process test harness and every `DAE.Server.Tests` fixture start a full `Server` (`Server.IsEngine` is `false`), create a catalog, log in as `Admin` with a blank password and are not reachable by anyone. Warning from the engine would fire on every fixture start, teach everyone to ignore the message, and say nothing true — a server with no listener is not exposed by a blank password.

The right site is `DataphorServiceHost.Start` in `src/engine/Server.Hosting/DataphorServiceHost.cs`, beside `ReportUnhonouredSecuritySettings`, which `protocol-transport-security` added for exactly this shape of problem: a setting the operator can see, reported once as the instance starts, in the instance's own log, naming the remedy. That method is the pattern to follow — read it first. Being in the hosting assembly means the warning fires when and only when the server is being put on the network.

Read the administrator's password through the server's `AdminUser` property. On a non-first run `Server.ResolveCoreSystemObjects` assigns `_adminUser` from the catalog store (`ResolveUser(AdminUserID)`), and `ServerCatalogDeviceSession.SetUserPassword` mutates the same cached `User` instance that `ResolveUser` returns, so `AdminUser.Password` is the stored value and is current. The stored form of an empty password is the empty string: `Schema.SecurityUtility.Encrypt` returns its argument unchanged for `String.Empty`, which is why `Server.SaveSecurity` already tests `_adminUser.Password != String.Empty` to decide whether a catalog rebuild script needs to carry it. Use that same test, and say in a comment that it is the same test, so the two cannot drift apart.

## What the message has to say

The same standard the three messages in `protocol-transport-security` were held to: name the thing in the spelling the person who must act on it sees, and give the remedy. So: that this instance's `Admin` account has no password, that `Admin` is an account from which no right can be revoked, that the instance is now listening, and the two ways to set one — `SetPassword('Admin', '<password>')` executed against the instance, and the Dataphoria security form (`docs/users-guide/dataphoria-security.md`). Warning level, once per start, through `_server.LogMessage`, as its neighbour does.

Do not change any login behaviour. A blank-password `Admin` login keeps working exactly as it does today. That is the compatibility line this ticket does not cross, and crossing it is `security-admin-default`'s question.

## Edge cases & interactions

- **The in-process engine and every test fixture must stay silent.** This is the whole reason for the chosen site; verified by the site itself (nothing in `src/engine/DAE` or `src/engine/Server` changes) and by the existing fixtures continuing to produce no new log output.
- **An instance whose administrator password *is* set must stay silent**, including one where it was set after the first run. Covered by reading `AdminUser.Password` from the resolved user rather than from `_firstRun` state. This is the branching worth a test.
- **First run.** On a first run the catalog is created during `Server.Start`, so `AdminUser` is only readable after that; place the check where `ReportUnhonouredSecuritySettings` is called, which is already after the server has started. A first-run instance will warn, correctly — it has just created a blank-password administrator.
- **The listener.** `ListenerServiceHost` serves instance discovery, not sessions, and has no users of its own; it needs no warning. Verified by inspection.
- **Order against the existing warning.** An instance can trip both this and `ReportUnhonouredSecuritySettings`. Two warnings are right — they are different problems with different remedies — but they must not be merged into one message or made to suppress each other. Verified by inspection.
- **`DataphorServiceHostHooks.HasCustomBinding` does not apply here.** The existing warning suppresses itself when a site has supplied its own binding, because the product must not report a channel it did not build. A blank administrator password is weak over any channel, secured or not, so this warning has no such escape. Say that in a comment at the site, so the asymmetry with the method next to it reads as deliberate.
- **`Engine.ConnectAs` reconstructs a user's password to connect as them** (it is how a library upgrade runs as the library's owner). It is not touched by this ticket; it is named here because it is the first thing `security-password-storage` has to deal with and a reader at this site will meet it.
- **An instance configured with a catalog store the server cannot open never reaches this code**, because `Server.Start` throws first. Correct, and verified by inspection.

## How each case is verified

One new test, in `tests/DAE.Server.Tests`, for the one piece of branching logic: a hosted instance whose `Admin` password is empty logs the warning, and the same instance with a password set does not. The hosted-instance fixtures from `test-client-server-fixture` and `tests/TestFixtures/HostedInstance.cs` are the layer to write it at — that is the lowest layer at which the behaviour exists, since the behaviour *is* "the host warns". Read how `ConnectionSecurityModeTest` and `HostBindingHookTest` set an instance up and read its log before writing anything; if one of them already has the machinery for reading a started instance's log entries, use it rather than building a second way.

Nothing else here is tested. The message's wording, the log level and the call site are read, not asserted — an assertion on message text pins prose rather than behaviour. Do assert that the message names `Admin`, since naming the wrong account would make the warning useless, and that is one assertion, not a transcript.

## TODO

- Read `DataphorServiceHost.Start` and `ReportUnhonouredSecuritySettings` in full, plus `Server.SaveSecurity`'s administrator branch and `Server.ResolveCoreSystemObjects`, before writing anything.
- Add the check beside `ReportUnhonouredSecuritySettings`, reading `AdminUser.Password` and testing it against `String.Empty` with a comment tying it to `SaveSecurity`'s identical test.
- Write the warning: what is wrong, that `Admin` cannot have a right revoked, and both remedies.
- Comment at the site why this warning has no `HasCustomBinding` escape, unlike its neighbour.
- Add the fixture: empty administrator password warns, set administrator password does not, and the message names `Admin`.
- Add a short paragraph to the *Instance Configuration* material in `docs/users-guide/dataphor-service.md`, beside where the secured-connection warning is already documented for operators: the warning they will see, what it means and how to clear it.
- Decide against `tools/docs-migration-notes/README.md` whether an entry is owed. A new log warning that a monitoring setup could trip on is the kind of thing that page exists for; the `Look for` cell would name the literal text of the message. Add it in the same commit if so, and run `python tools/docs-migration-notes/check_notes.py`.
- Add a row for this ticket to the plan's WS11 table, beside `security-admin-default`, saying what landed and that it is the half of that work item which needed no decision. The slug is not in the plan today because this ticket was split out of `security-admin-default` during planning, so a reader of the plan would otherwise not find it.
- Build (`dotnet build Dataphor.slnx`), then run the new fixture and the neighbouring hosting fixtures with `--filter`; name the filters in the handoff.
- Handoff: the filters you ran, and whether you reused an existing way of reading a started instance's log or added one.
