# Transport security

What protects a Dataphor connection, what that protection is made of at each end, who resolves the certificate, and what refuses to serve without one. Part of the [Dataphor architecture](../architecture.md); the hosts themselves, the three services and the addresses they answer on are in [hosting, protocol, discovery](hosting-protocol-discovery.md).

A Dataphor connection is **unprotected unless configured otherwise**, and was unprotected in every release before 4.0 (decision D17 in [modernization-plan.md](../modernization-plan.md#decisions)): the binding both halves of the protocol build is a binary message encoder over TCP and nothing else, so a session's statements, its rows and its login all cross the network readable. Protection here means **the whole channel encrypted under a server certificate, and nothing else**: the server proves who it is to the client, and the client proves nothing about itself to the server, because nothing in the two services or in session set-up reads an identity off the connection - who is connecting stays the ordinary Dataphor login, unchanged. Asking a client for a certificate of its own is the first step of integrated authentication, and is parked whole rather than folded in here.

## What a protected connection is made of

One binding element, in the same position on both sides - between the message encoder and the transport, which is where a stream upgrade sits:

| | Unprotected | Protected |
|---|---|---|
| Host, `DataphorServiceHostBinding.Build(secureTransport)` | binary encoder, TCP transport | binary encoder, `CoreWCF.Channels.SslStreamSecurityBindingElement`, TCP transport |
| Client, `DataphorServiceUtility.DefaultBuildBinding(mode)` | the same two, from `System.ServiceModel` | the same three, from `System.ServiceModel` |

The two stacks' `Binding` types are unrelated, so the settings are declared twice and `CoreWcfProtocolTest` compares the two declarations element for element so that neither can be changed alone. The certificate is **not** part of the binding: it is installed into the host's service credentials instead, which is why a site hook that only reaches credentials protects nothing on its own.

An unprotected client cannot reach a protected server at all, and a protected client cannot reach an unprotected one: the channel is fail-closed by construction, and both ends have to be changed together. A client whose setting asked for protection names it when the connection fails, rather than reporting a bare communication failure.

## Where the certificate comes from

From the computer's own certificate store and from nowhere else. There is deliberately no setting for a certificate *file*, because such a file's private-key password would have to be written into the machine's instance list, which is world-readable - the same weakness WS11's password work exists to remove.

`InstanceCertificate.Resolve` reads it, from the instance's `certificatestorelocation`, `certificatestorename` and either `certificatethumbprint` or `certificatesubjectname`, and it runs **once per start, before either of the process's hosts is built**. That placement is load-bearing: a certificate the server cannot use refuses the start before anything is listening, where resolving per host would refuse it after the instance's own endpoints were already open. Every way of not having a usable certificate throws, each naming what to do about it (errors 106224 to 106228); the one to expect is the service account having no permission on the private key.

`DataphorServiceHost` hands the resolved certificate to both of its hosts - its own and `ListenerServiceHost` - and each installs it with `InstanceCertificate.InstallInto`, which sets `serviceHost.Credentials.ServiceCertificate.Certificate` through CoreWCF's `ConfigureAllServiceHostBase`. **One certificate covers both**, and there is no second certificate setting: one computer's listener and its instances are the same computer, and one certificate names it. A client that discovers an instance through a protected listener therefore needs a protected discovery connection too, which is why a client carries two security settings rather than one.

## The three client surfaces

Each asks for protection in its own vocabulary, and each needs the name on the server's certificate beside it, because a protected connection checks that name against the address it dialled on **every** connection - even with certificate checking off:

| Surface | Asks for protection with | Names the certificate with |
|---|---|---|
| A connection alias (`Aliases.config`, the alias editor) | `SecurityMode` and `ListenerSecurityMode`, set to `Transport` | `ServerCertificateName` |
| A program using the client library (`ClientServer`, `NativeCLISession`) | constructor arguments of the same two modes | a `ServerCertificateName` argument |
| A D4 server link | the `UseSecureConnection` and `UseSecureListenerConnection` metadata tags | the `ServerCertificateName` tag |

Leave it empty where the host dialled is itself that name, the ordinary case; fill it in for a server dialled by address, or by a name its certificate does not carry. `Default` keeps meaning unprotected, because every alias in existence says `Default` and the other reading would make each one's protection depend on the server it happened to reach. Who *issued* the certificate is not a Dataphor setting: the client trusts it as every other program on that computer does, and there is no setting for skipping the check (an accepted-tradeoff note at `DataphorServiceUtility.DefaultBuildBinding` says why).

## Why the client's bindings are a table of two

`DataphorServiceUtility.GetBinding` holds **one binding object per security configuration** - two keys, protected and unprotected, with `Default` and `None` sharing the unprotected one - built on first use and held for the life of the process. Not one object, because the two kinds of channel are different channels; and not one per connection, because that would be a silent performance defect rather than an inefficiency to accept: `ServiceClient<T>`'s cache of open channel factories is keyed on `EndpointDescriptor`, which compares bindings **by object identity**, so a binding built per connection turns that cache off - a channel factory built and opened again for every client and every instance-discovery call, nothing failing, just all that work done over. The address is left out of the binding for the same reason reversed: it is already part of that cache's key. One consequence: a key's binding is built by the first connection of that key made anywhere in the process, so a hook installed after that reaches no channel of that key. Install the hooks from start-up code.

## Where a site's own settings take over

Either half of the protocol can have its channel replaced from a host application's start-up code: `DataphorServiceHostHooks.BuildBindingCall` on the server, `DataphorServiceUtility.BuildBindingCall` on the client, with `DataphorServiceHostHooks.ServiceBuilderHook` and `DataphorServiceUtility.ServiceEndpointHook` for a last look at each host's service builder and each client's endpoint. That was the only route to a protected Dataphor connection before this capability existed, and it stays, for a channel the product's settings cannot express.

**The two arrangements are never mixed.** Where `DataphorServiceHostHooks.HasCustomBinding` holds, the product builds no protection, reads none of the certificate settings, installs no certificate, says nothing about the channel and refuses nothing - because it cannot know what a replaced channel protects, and reporting a channel it did not build as unprotected would be a guess. `HasCustomBinding` asks about the binding alone, and deliberately: transport security lives in a binding element, so a site that replaced only the builder hook has protected nothing and is not a reason for the product to stay quiet.

## The refusal, and its one carve-out

`securetransport` says *serve encrypted*. `requiresecureconnection` and `requiresecurelistenerconnection` say *do not serve at all unless the connection is encrypted*, and one rule covers both: **a configuration that asks for a protected connection and cannot get one does not serve.** `DataphorServiceHost.CheckSecuritySettingsCanBeHonoured` refuses the start, with an `InvalidOperationException` naming the setting, the instance list it is set in and both ways out; the hosting assembly has no error-code table of its own, and the failure reaches an operator as the service failing to start with that message in its log. It runs where the warning it replaced ran - before anything listens, so a refused instance never has an open port - and after the certificate is resolved, so that an instance which asks for protection *and* names an unusable certificate is refused by the more specific of the two messages.

The carve-out is the shared listener. There is one listener per computer, so whichever server starts first decides what it serves. An instance whose own configuration is consistent - it sets `securetransport`, so the listener it would itself host would be protected - but which finds the listener port already taken **warns rather than refuses**: its own listener is not running, another process's is, and it cannot see what that one serves. Refusing to start the second instance on a computer would be a worse failure than the one the setting guards against. This is the one place in the design where a setting named *require* does not refuse, which is why the operator's guide states it in those terms. Note the sequencing it rests on: the refusal is a question about the *configuration* and is answered before anything starts, while the carve-out is a question about what *happened* and can only be answered once the listener host has tried for its port.
