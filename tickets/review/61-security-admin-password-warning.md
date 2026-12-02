description: A Dataphor server being put on the network with no password on its built-in administrator account now says so in its own log, every time it starts, and says how to fix it.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/Server.Hosting/DataphorServiceHost.cs, tests/DAE.Server.Tests/AdministratorPasswordWarningTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/deployment-and-hosting.md, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/migration-notes.md, docs/README.md, docs/modernization-plan.md
----
## What landed

`DataphorServiceHost.Start` now writes one warning to the hosted server's own log when the instance's built-in `Admin` account has no password, immediately after the existing `ReportUnhonouredSecuritySettings` call and before any endpoint is opened. Nothing about logging in changed: an `Admin` login with a blank password works exactly as it did. Whether a new instance should be *required* to have an administrator password is untouched and still waits on an owner decision as `security-admin-default` (in `tickets/blocked/`).

Three pieces:

- **The check.** `ReportUnsetAdministratorPassword()` in `src/engine/Server.Hosting/DataphorServiceHost.cs` reads `_server.AdminUser.Password` and tests it against `String.Empty`. The comment at the site says it is deliberately the same test `Server.SaveSecurity` makes — the empty string is the stored form of no password, because `Schema.SecurityUtility.Encrypt` returns `String.Empty` unchanged — so the two cannot drift apart silently. A second comment says why this warning has no `DataphorServiceHostHooks.HasCustomBinding` escape where its neighbour does.
- **The message.** Names `Admin`, says that no right can be revoked from it, says the instance is about to be served on the network, and gives both remedies: `SetPassword('Admin', '<the password>')` executed against the instance, and the `Admin` user edited in Dataphoria's Manage Users form. Warning level, once per start, through `_server.LogMessage`.
- **A new public property**, `DataphorServiceHost.UnsetAdministratorPasswordWarning`: the message this start wrote, or null. See *The one judgement call* below — this is the thing to review first.

## The one judgement call: how the test reads the warning

The ticket said to reuse an existing way of reading a started instance's log entries if one of the hosting fixtures already had the machinery. **There is none.** `ConnectionSecurityModeTest` states the opposite in its own remarks: "asserting a log line needs a server with logging on, and this suite deliberately runs its servers with logging off", and the two warnings `protocol-transport-security` added are verified by inspection, not asserted. `HostBindingHookTest` never touches a log. Turning logging on for one fixture is what the suite avoids on purpose: a logging server in an elevated process (as on CI runners) also creates and writes the Windows event-log source.

So I added a seam instead: a read-only property on the host carrying what that start warned about, cleared by `Stop` with everything else `Start` built. The precedent is `IsListening` on the same class, a few members above, whose own remarks say "Start writes [it] to the server's log; this is how a caller (or a test) reads it without the log" — and the new property's remarks point at it and say why.

What a reviewer should weigh:

- Is a product property the right seam, or should the decision have been a static function both the host and the test call (which would test the decision but not that the host makes it), or should the fixture have turned logging on and read the file (which brings the event-log problem back)?
- The property holds the message text, not a `bool`, only so that the test can assert the message names `Admin`. A `bool` would be a smaller surface and would lose that one assertion.
- It is **not** on `IDataphorServiceHost`, matching `IsListening`, so no interface a host application implements changed.

## The test

One new fixture, `tests/DAE.Server.Tests/AdministratorPasswordWarningTest.cs`, one case, about 5 seconds:

| Test | What it pins |
|---|---|
| `TestAnInstanceWithNoAdministratorPasswordIsWarnedAboutUntilItHasOne` | Both arms of the only branching there is. A hosted instance started over a fresh instance directory (first run, so `Admin` is created with a blank password) warns, and the warning names `Admin`. The password is then set through D4 against that running server, the host is stopped, and a second host is started over the same directory and the same catalog: it does not warn. The second arm is what proves the check reads the stored password through `Server.ResolveCoreSystemObjects` rather than first-run state. |

Nothing else is asserted. The wording, the log level and the call site are read, not asserted — an assertion on message text pins prose rather than behaviour — except the one term `Admin`, because naming the wrong account would make the warning useless.

Driven through `HostedInstance.NewHost()` and `HostedInstance.Configuration(...)` (the static members, as `HostBindingHookTest.StartAndCatch` uses them) rather than the `HostedInstance` constructor, because the case has to start twice over one instance directory and the constructor owns its own temporary directory for the life of one host.

## Validation run

```
dotnet build Dataphor.slnx                     # 0 errors, 204 warnings (all pre-existing)
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AdministratorPasswordWarningTest|FullyQualifiedName~HostBindingHookTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~ServerConnectionHostSeamTest|FullyQualifiedName~HostStopSynchronizationContextTest"
                                               # 30 passed, 51 s
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~HostProgramTest|FullyQualifiedName~HostCommandLineTest|FullyQualifiedName~OutOfProcessProtocolTest"
                                               # 10 passed, 20 s
python tools/docs-migration-notes/check_notes.py            # 248 entries on 19 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes   # 9 tests, OK
python tools/docs-size-check/check_size.py                  # 43 files, 0 over the limit
python tools/docs-link-check/check_links.py                 # 4,010 links, 0 errors
```

No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.

Those filters cover every fixture that exercises `DataphorServiceHost.Start`, in process and out of it. The engine fixtures and the coverage scripts were not run: nothing under `src/engine/DAE` or `src/engine/Server` changed, which is the whole point of the chosen site.

## Collateral a reviewer has to look at: the migration notes page was split

This is the largest part of the diff and it is not about security at all. `docs/migration-notes/deployment-and-hosting.md` stood at **3,964 words against the 4,000-word cap** that `tools/docs-size-check` gates, so there was no room for the entry this change owes. `tools/docs-migration-notes/README.md` already predicted this page would want the next child and says the answer to a page at its limit is a child page — never a raised limit and never a reassignment of entries that belong there. So the child was cut first and the entry added after:

- New page `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md` — **what an installation and a Windows service registration contain**: where the installer puts the product and what it records, the firewall rule and the event-log source it creates, and how the service is registered, started and removed (by the installer, by `DAEService.exe -i`/`-u`, by the `dataphor` tool, or by the configuration utility). Seven entries moved, verbatim; the parent keeps what a *running* server contains.
- Measured after: parent 3,051 words, child 1,184. Nothing over the cap.
- `tools/docs-migration-notes/pages.tsv`: the seven keys repointed at the child (keys unchanged, because no entry's `Change` cell was edited), the child's block placed after the parent's as the other children are, and one new line for the new entry.
- The child is linked from both indexes, `docs/migration-notes.md` and `docs/README.md`, as the other children are.
- `tools/docs-migration-notes/README.md`: the children table and the "children that exist today" paragraph now include it, and the "page that will want the next child" paragraph is rewritten — it is `d4-language.md` (3,597 words) and `extensions-user-interface.md` (3,565) now.

**What to check here**, since the cut is a judgement: the configuration utility now has one entry on the child (it registers and controls the service) and three on the parent (its appearance, its gone `app.config`, the instance editor's store-class box). I judged those four to be independent facts about one program rather than a set that has to stay together — unlike the `ClientServer.Start`/`Open` example the README warns about — but a reviewer may disagree and want entry `9789098f9b00` back on the parent. Moving it back costs one `pages.tsv` line and leaves both pages inside the cap.

## The `Look for` cell, which is the other judgement

The ticket suggested the cell name the literal text of the new message. I used the `nothing literal` form instead: `nothing literal - affects every instance whose Admin account has no password; tell by logging in as Admin with an empty password`. The reason is the rule the cell exists for — it holds "the literal strings an application would contain if the change affects it" — and nobody's deployment contains the text of a message this release is the first to write. The message's own remedy text is in the `What to do` cell instead, where a reader building a monitoring rule will find it. A reviewer who reads the rule the other way should say so; it is one cell.

## Also changed

- `docs/users-guide/dataphor-service.md`: a paragraph at the end of *The settings*, directly after the secured-connection warning's own paragraph, telling an operator what the new warning means, both ways to clear it, and that nothing is refused in the meantime.
- `docs/modernization-plan.md`: a WS11 row for `security-admin-password-warning` before `security-admin-default`'s (it was split out of that item during planning, so a reader of the plan would otherwise not find it); `security-admin-default`'s own row now says the warning half landed and what is left is the decision; and the WS11 finding bullet "The built-in `Admin` user has an empty password by default" now says the server reports it.
- `tools/docs-migration-notes/README.md` also lost a stale sentence asserting that sixteen cells use the `nothing literal` form. `check_notes.py` prints 15 (14 before this change), so the figure was already wrong by two before I touched it; the sentence now points at the tool's output instead of restating a number. Nothing measured changed — a prose correction in a file the split already had me editing.

## Verified by inspection, not by a test

Each of these was checked by reading the code, and none is a branch worth a case of its own:

- **The engine and every in-process fixture stay silent.** Nothing under `src/engine/DAE` or `src/engine/Server` changed, and the 40 hosting cases above produced no new output.
- **The listener needs no warning.** `ListenerServiceHost` serves instance discovery and has no users of its own.
- **Both warnings fire where both apply**, and neither suppresses the other: they are two `if`-guarded calls in sequence writing two messages. The new one is placed *after* the existing one so that the message order a monitoring setup already sees is unchanged.
- **A configuration whose catalog store cannot be opened never reaches the check**, because `Server.Start` throws before `ReportUnsetAdministratorPassword` is called.
- **`Engine.ConnectAs` reconstructs a user's password to connect as them** and is untouched. It is the first thing `security-password-storage` has to deal with, and it is named here because a reader at this site meets it.

## Known gaps, honestly

- **The message text is unasserted prose.** If someone reworded it to drop the `SetPassword` remedy or the Dataphoria route, only the `Admin` substring assertion would notice. That is deliberate, but it is a gap.
- **The first-run arm and the stored-password arm are one test case**, not two, because the second arm needs the first arm's server to have set the password. A failure in the middle reports as one failure.
- **The fixture starts two servers in one process**, sequentially. It is not `[Parallelizable]`, for the reason recorded on `TestServerInstance`, and the note is at the top of the fixture.
- **Nothing checks that the warning reaches a real log file**, since the suite's servers do not log. A by-hand run of `artifacts/layout/debug/bin/DAEServer.exe -n <a throwaway instance>` with `DATAPHOR_INSTANCE_DIRECTORY` set to a temporary folder would show it in that instance's log; I did not do that run, and the reviewer may want it.
- **The warning fires before the endpoints open**, so it says the instance "is about to be served on the network" rather than that it is listening. If the host then fails to open its port, an operator has a warning about an instance that never came up. That matches `ReportUnhonouredSecuritySettings`, which has the same property and the same placement, and moving both after `_host.Start()` would be a change to the existing message's behaviour — out of scope here, and worth a sentence in the review notes either way.
