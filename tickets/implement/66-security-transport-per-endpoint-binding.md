description: A Dataphor client keeps one set of connection settings for the whole program, which is why it can only ever make one kind of connection; this makes it keep one set per kind, so that a later ticket can add an encrypted kind without disturbing the ordinary one.
architecture: docs/modernization-plan.md#ws11-security
files: src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/protocol/Common/Contracts/DataphorServiceClient.cs, src/protocol/Common/Listener/ListenerClient.cs, src/protocol/Common/Listener/ListenerFactory.cs, src/protocol/Common/WCF/EndpointDescriptor.cs, src/protocol/Common/WCF/ServiceClient.cs, src/protocol/Client/Client/ClientServer.cs, src/protocol/NativeCLI/NativeCLI.cs, src/protocol/NativeCLI/NativeCLISession.cs, src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs, tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs, tests/DAE.Server.Tests/CoreWcfProtocolTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md
difficulty: hard
----
Decided by the owner, 2026-12-17: transport security is built as `security-transport-design` proposed — encryption by server certificate, the server proving who it is to the client and not the reverse, and a configuration that asks for a protected connection and cannot get one refusing to serve — and without the upgrade safeguards that design had built around the refusal, because carrying an existing server or catalog forward is not wanted. The consequence for *this* ticket is one line: **nothing is kept working for a site hook written against the old no-argument `BuildEndpointIdentityCall`.** Its signature changes, an extension that assigned it stops compiling, and that is the intended outcome; the change is recorded in the migration notes so a site meets it by searching rather than by a run-time surprise.

This is the first of five tickets and the only one that changes no behaviour. It is the groundwork: today one process can describe exactly one kind of connection, so there is nowhere to put an encrypted one.

## What is there now

`DataphorServiceUtility` holds **one** `Binding` — the object that describes how a connection is made — built on first use by `GetBinding()` and memoized for the life of the process. Every client of the protocol connects with that one object: `DataphorServiceClient<T>`, and so `ListenerClient` and every instance-discovery call; `ClientServer`, which builds its own channel factory; and `NativeCLIClient` through `NativeCLISession`. Beside it sits `BuildEndpointIdentityCall`, a hook of no arguments returning the identity a client checks the server against, whose default returns null.

**The single memoized object is load-bearing, and not for the reason it looks like.** `Alphora.Common.WCF.EndpointDescriptor.Equals` compares two bindings **by object identity** (`this._binding == that._binding`), and `ServiceClient<T>`'s cache of open channel factories is keyed on that comparison — both say so in their own remarks. So the memo is what makes that cache hit at all. Replacing it with a binding built per connection would quietly turn the cache off: a channel factory built and opened per client and per discovery call, nothing failing, just that work done again every time. That measurement is why what follows is a **small table**, not a per-call construction.

## What this ticket does

**The binding becomes a table keyed on whether the connection is protected.** `GetBinding(ConnectionSecurityMode mode)` replaces `GetBinding()`, normalizes the mode to protected (`Transport`) or unprotected (`Default`, `None`), and memoizes one binding per key under the existing `_syncHandle`, double-checked as the single memo is today. At most two live objects, each stable for the life of the process, so the channel-factory cache behaves exactly as it does now and `Default` and `None` keep sharing one object rather than splitting the cache between two descriptions of the same channel.

Read the plan's phrase "per-endpoint binding" as **per security configuration**: the address is already part of the channel-factory cache key, so it does not belong in the binding. The server's certificate name, which does vary per connection, goes on the address — which is the other half of this ticket.

**Both hooks take what they are building for.**

- `BuildBindingCall` becomes `Func<ConnectionSecurityMode, Binding>`. A site that supplies its own connection settings can then serve both kinds; one that ignores the argument behaves exactly as it does today. `HasCustomBinding` keeps comparing the delegate by reference against the product's own, so its meaning — *a site owns this channel, do not judge it* — is unchanged.
- `BuildEndpointIdentityCall` becomes `Func<string, EndpointIdentity>`, taking the name on the server's certificate. This is the measured requirement: a client checks the server's **name** on every protected connection, even where certificate checking itself is off, so the name is a per-connection fact and a process-wide function of nothing cannot carry it. The default returns null for an empty name and constructs `DnsEndpointIdentity` for a name — `EndpointIdentity.CreateDnsIdentity` no longer exists on this platform, the concrete identity types do.
- A hook that returns no binding is refused by name, as the host half already refuses one (`DataphorServiceHostHooks.BuildBinding`). The client has no such check today and should: a null from a hook otherwise fails deep inside the channel stack with nothing in the message naming the hook that produced it.

**The product's own protected binding is built here, and nothing reaches it yet.** The protected key's binding is the unprotected one plus the stream-security element this transport takes — one element, as the design's proof added on each side; on the client that is `SslStreamSecurityBindingElement` from `System.ServiceModel.Channels`, which the implementer confirms by building and by the end-to-end test the next ticket adds. It is built here so the table's key means something and can be tested; `CheckSecurityMode` still refuses `Transport` before any connection is made, so no production caller reaches it until `security-transport-client` lifts that refusal. Say so in a comment at the site, naming that ticket, so the unreached branch is not read as an oversight.

**The mode is threaded through every client of the protocol.** `DataphorServiceClient<T>`, `ListenerClient`, `ListenerFactory`, `ClientServer` and `NativeCLIClient` each take the connection's mode (and, where they build an address, the certificate name) and pass it on. Each caller passes what it already holds: `ClientServer` its `_securityMode` and `_listenerSecurityMode`, `NativeCLIClient` its own two, and `EditAliasForm`'s instance browser `Default`, which is what it effectively asks for today — `security-transport-client` gives it the alias's own listener mode. **No no-mode overload is left behind.** A caller that does not care passes `Default`, which still connects unprotected, so nothing loses meaning; what it gains is a compile error rather than a silent unprotected connection, and the owner's decision removes any obligation to keep the old shape compiling.

## Edge cases & interactions

- **The channel-factory cache (measured, and the reason for the whole shape).** Verified by a test asserting that the same key yields the *same object* every time — the identity comparison `EndpointDescriptor` makes — not merely an equal one.
- **`Default` and `None` must share one object.** Separate objects would describe the same channel twice and split the cache. Test.
- **A hook installed late.** The existing `NOTE:` says a hook installed after the first connection reaches no channel. With a table it becomes per key: a hook installed after a `Default` connection but before any protected one would reach the protected key only. Update that note; the guidance is unchanged (install from start-up code).
- **`RevertHooksToDefault` must clear every entry**, not one. Why it clears the memo at all is in its own comment: a site's binding left behind outlives the revert. Two entries, same hazard. Test.
- **Thread safety.** Writes under the existing lock, with a per-key double check; two threads asking for different keys at once must not lose either entry.
- **`USENAMEDPIPES`.** The compile-time named-pipe branch has no equivalent of this transport's stream security. Under that define the protected key must fail loudly rather than hand back an unprotected binding that looks protected — a `NotSupportedException` naming the define. By inspection; the define is off and nothing builds it.
- **`CoreWcfProtocolTest.TestHostBindingMatchesTheClientBinding`** compares the host's binding with the client's. It must keep passing: the unprotected key is the binding it has always compared, so pass that key explicitly rather than letting the test pick up a protected one.
- **An extension that assigned either hook stops compiling.** Intended (the decision above). It is the migration note's job to make it findable.
- **Nothing about `CheckSecurityMode` changes**, including its silence under `HasCustomBinding`. A protected connection is still refused at every product surface after this ticket.

## Tests

In `tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs`, which already owns this surface. One behaviour each, no more:

- The protected key's binding carries the stream-security element and the unprotected key's does not.
- The same key yields the same object, every time, and the two keys yield different ones — the contract the channel-factory cache depends on. `Default` and `None` yield the same object.
- `RevertHooksToDefault` clears both entries, extending `TestRevertingTheHooksDiscardsTheMemoizedBinding` rather than duplicating it.
- A replaced `BuildBindingCall` is called with the mode it is building for.

No test for the threading-through: the compiler enforces it, and the existing protocol fixtures exercise those paths end to end.

Run (targeted, per the project's stage rule):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~HostBindingHookTest|FullyQualifiedName~CoreWcfProtocolTest" --logger "console;verbosity=normal"
```

## Documentation owed

`docs/migration-notes/extensions-client-and-protocol/client-and-provider.md` (3,295 words against the 4,000-word cap, measured 2026-12-17) gains one entry for the changed public surface, with `Look for` naming the literal strings an extension would contain: `DataphorServiceUtility.BuildBindingCall`, `BuildEndpointIdentityCall`, `GetBinding`, `ListenerFactory.EnumerateInstances`, `ListenerFactory.GetInstanceURI`, `new ListenerClient`, `new DataphorServiceClient`. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

## TODO

- Replace the memoized binding in `DataphorServiceUtility` with a table keyed on protected/unprotected; `GetBinding(ConnectionSecurityMode)`, double-checked under the existing lock.
- Give `DefaultBuildBinding` the mode and build the protected binding's stream-security element; comment that nothing reaches it until `security-transport-client`.
- Change `BuildBindingCall` to take the mode and `BuildEndpointIdentityCall` to take the certificate name; keep `HasCustomBinding`'s reference comparison; refuse a null binding from the hook by name.
- Clear every table entry in `RevertHooksToDefault`.
- Thread the mode (and certificate name where an address is built) through `DataphorServiceClient<T>`, `ListenerClient`, `ListenerFactory`, `ClientServer`, `NativeCLIClient`/`NativeCLISession` and `EditAliasForm`'s instance browser; remove the no-mode overloads.
- Update the stale `NOTE:` about the memoized binding and the one about a late hook.
- The tests above; build and the targeted run above.
- The migration-notes entry and `check_notes.py`.
