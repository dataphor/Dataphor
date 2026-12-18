description: A Dataphor client used to keep one set of connection settings for the whole program, which is why it could only ever make one kind of connection; it now keeps one set per kind, so a later ticket can add an encrypted kind without disturbing the ordinary one.
architecture: docs/modernization-plan.md#ws11-security
files: src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/protocol/Common/Contracts/DataphorServiceClient.cs, src/protocol/Common/Listener/ListenerClient.cs, src/protocol/Common/Listener/ListenerFactory.cs, src/protocol/Client/Client/ClientServer.cs, src/protocol/NativeCLI/NativeCLI.cs, src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs, tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs, tests/DAE.Server.Tests/CoreWcfProtocolTest.cs, docs/migration-notes/extensions-client-and-protocol/client-and-provider.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
----
Groundwork only: no behaviour changes, and no product surface reaches a secured connection yet. `CheckSecurityMode` still refuses `ConnectionSecurityMode.Transport` at every client surface; `security-transport-client` is the ticket that lifts it.

Vocabulary note for the reviewer: the ticket said "protected"; the code says **secured/unsecured**, which is what `CheckSecurityMode`, `HasCustomBinding` and the rest of this file already said. Same thing, one word for it.

## What changed

**`DataphorServiceUtility`'s one memoized `Binding` became a two-entry table keyed on secured/unsecured.** `GetBinding(ConnectionSecurityMode)` replaces `GetBinding()`. The table is a `Binding[2]` indexed through `BindingKey(mode)`; `BindingMode(key)` turns a key back into the mode the hook is asked to build for, so a hook sees `Transport` or `Default` and never `None` - `Default` and `None` share the unsecured key and therefore must share one object. Read outside the lock, double-checked per key inside it, exactly the shape the single memo had.

Why a table and not a binding per connection, since a reviewer will ask: `Alphora.Common.WCF.EndpointDescriptor.Equals` compares bindings **by object identity**, and `ServiceClient<T>`'s cache of open channel factories is keyed on that comparison. A fresh binding per call turns that cache off silently - a channel factory built and opened per client and per instance-discovery call, nothing failing. Both classes already said so in their own remarks; the new remarks on `GetBinding` say it again at the site that now has to preserve it, and one of the new tests asserts it as object identity rather than equality.

**Both hooks now take what they are building for.** `BuildBindingCall` is `Func<ConnectionSecurityMode, Binding>`; `BuildEndpointIdentityCall` is `Func<string, EndpointIdentity>`, taking the name on the server's certificate, with `DnsEndpointIdentity` constructed directly (`EndpointIdentity.CreateDnsIdentity` is gone on this platform) and `null` for an empty name. `HasCustomBinding` still compares the delegate by reference against the product's own, unchanged in meaning. A hook that returns no binding is now refused with an `InvalidOperationException` naming `DataphorServiceUtility.BuildBindingCall`, as the host half (`DataphorServiceHostHooks.BuildBinding`) already did.

**The product's secured binding is built, and nothing in the product reaches it.** The unsecured binding plus one `SslStreamSecurityBindingElement`, between the encoding and the transport. A `NOTE:` at the site names `security-transport-client` so the unreached branch is not read as half-done work.

**`RevertHooksToDefault` clears every entry** (`Array.Clear`), not one.

**The mode is threaded through every client of the protocol, with no no-mode overload left behind.** `DataphorServiceClient<T>(Uri, ConnectionSecurityMode, string)`; `ListenerClient(string, int, ConnectionSecurityMode, string)`; `ListenerFactory.EnumerateInstances` and both `GetInstanceURI` overloads; `NativeCLIClient.GetNativeServerURI`'s four-argument overload became five. The one-argument `ListenerFactory.EnumerateInstances(hostName)` was dead (nothing in the tree called it) and is gone. `ClientServer` passes `_securityMode` and `_listenerSecurityMode`; `NativeCLIClient` passes its own; `EditAliasForm`'s instance browser passes `Default`, which is what it effectively asked for before.

**The certificate name has nowhere to come from yet**, that setting being `security-transport-client`'s. `ClientServer` and `NativeCLIClient` each carry `private const string ServerCertificateName = ""` with a remark naming that ticket, so there is one place for it to fill in rather than three empty literals; `EditAliasForm` passes `String.Empty` with the same note in a comment. **A reviewer should decide whether the named constant is worth it or whether the literal would have been plainer** - it is the one piece of this diff that exists for the next ticket's convenience rather than for this one's correctness.

**`NativeCLISession` needed no change at all** - it already passes both modes through to `NativeSessionCLIClient` - although the ticket listed it. Nothing was touched there.

## Tests

Four cases in `tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs`, which already owned this surface. One behaviour each; no test for the threading-through, which the compiler enforces and the existing protocol fixtures exercise end to end.

| Test | What it pins |
|---|---|
| `TestOnlyTheSecuredBindingSecuresTheTransport` | The secured key's binding carries `SslStreamSecurityBindingElement` and the unsecured key's does not - the only thing that says the two keys describe different channels, nothing in the product reaching the secured one yet |
| `TestEachSecurityConfigurationHasOneBindingObject` | One object per key handed back every time, `Default` and `None` sharing it, the two keys differing - asserted as object identity, because that is the comparison the channel-factory cache makes |
| `TestRevertingTheHooksDiscardsTheMemoizedBinding` (extended, not duplicated) | `RevertHooksToDefault` clears **both** entries, not just the one a connection has used |
| `TestTheBindingHookIsCalledWithTheModeItIsBuildingFor` | A replaced `BuildBindingCall` is called once per kind of connection, and with `Default` rather than `None` |

Adjusted rather than added: `TestASiteSuppliedBindingSuppressesTheRefusal` and `CoreWcfProtocolTest`'s three call sites. `TestHostBindingMatchesTheClientBinding` now names the unsecured key explicitly, with a comment saying why - the secured client binding carries an element this host's binding has no counterpart for, so comparing that one would fail on the element list. The fixture's own class summary and its not-parallelizable comment were updated: it is no longer only about a refusal, and more than two cases now touch process-wide state.

Run (targeted, per the project's stage rule):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~HostBindingHookTest|FullyQualifiedName~CoreWcfProtocolTest" --logger "console;verbosity=normal"
```

**Result: build 0 errors, no new compiler warnings in any touched file; 30 of 30 tests passed** (run three times over the course of the work, last after the final edit). No pre-existing failures surfaced.

## What a reviewer should push on

- **The thread-safety claim.** `_bindings[key]` is read outside the lock without `volatile`, which is the same double-checked-locking shape the single `_binding` field had - preserved deliberately, not improved. If the reviewer thinks that pattern wants fixing, it wants fixing for both halves of the protocol and is not this ticket's to take alone.
- **The `ServerCertificateName` constant**, above.
- **`CheckSecurityMode`'s message is unchanged**, as the ticket required, but it now says "the connection this version of Dataphor builds carries no transport security" while `DefaultBuildBinding` can in fact build one. The `<remarks>` were corrected to say *nothing asks it for one*; the message itself was left alone because a test asserts its content and `security-transport-client` deletes the whole method. Judge whether that is the right call for one ticket's worth of inaccuracy.
- **The migration note's `Look for` cell** names `new ListenerClient` and `new DataphorServiceClient`, which do not appear in the entry's own prose - the README's invented-symbol cross-check flags exactly that. They are real (`ListenerFactory` itself contains `new ListenerClient(`); they are the spelling an extension's *source* contains, which the README prefers. Worth a second reader's eye.

## Tripwire parked

**`USENAMEDPIPES` is dead, not merely off.** The ticket asked that the secured key fail loudly under that compile-time define, and it does - a `NotSupportedException` naming the define. While verifying it, the define turned out not to compile at all: `NamedPipeTransportBindingElement` is not in the .NET WCF client packages. Measured 2026-12-18 by building `src/protocol/Common/Common.csproj` with `DefineConstants=TRACE;USENAMEDPIPES`, which failed on the pre-existing `NamedPipeTransportBindingElement` line and on nothing of mine. Parked as a `NOTE:` at that line in `DataphorServiceUtility.DefaultBuildBinding`, not filed: the failure is a compile error, so no deployment can meet it by accident, and reviving named pipes means finding a transport this platform has rather than repairing that line. The consequence for this ticket is only that the secured branch's behaviour under the define is verified by reading, as the ticket itself allowed.

## Documentation

One entry appended to `docs/migration-notes/extensions-client-and-protocol/client-and-provider.md` for the four changed public members and the constructors, with a `Look for` cell naming the seven literal strings the ticket specified, plus its line in `tools/docs-migration-notes/pages.tsv` (key `9a38c351edd9`).

- `python tools/docs-migration-notes/check_notes.py` - 377 entries on 41 pages, 0 errors.
- `python tools/docs-size-check/check_size.py` - 71 files, 0 over the limit. That page measures **3,667 words** against the 4,000-word cap after the entry (it was 3,295 before; the ticket's figure was right).

No architecture page was touched: this ticket adds no architecture text, and `security-transport` is the ticket that owes the page.
