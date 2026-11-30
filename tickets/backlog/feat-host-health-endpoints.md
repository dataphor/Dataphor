description: Let monitoring tools ask a running Dataphor server whether it is healthy and how busy it is over ordinary web requests, instead of the only answers being a log file on the machine and a connection attempt from a Dataphor client.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Host/DataphorHost.cs, src/engine/Server.Hosting/, src/engine/Server/Server/Server.cs
difficulty: medium
tradeoffs: Opening a web port on a server that holds medical data is a security decision, not a convenience; a monitoring system can already tell whether an instance is up by connecting to it the way a client does, and the product has no transport security of its own in 4.0 to protect a new endpoint with.
----
## What is missing

There is no way to ask a running Dataphor server how it is except by being a Dataphor client. A monitoring system that wants to know whether an instance is alive has three options today, and all three are poor:

- open a connection with the client stack and run something, which means deploying the client stack and a credential to the monitoring host;
- watch the Windows service's state, which says the process is running and nothing about whether the engine inside it is serving;
- read the instance's rolling log file off the machine.

Nothing reports how many sessions are open, how long the engine has been up, which libraries are registered, or whether the catalog store is answering.

## What it would be

Two ordinary web endpoints on the host that runs an instance:

- **a liveness and readiness answer** — is the process up, and is the engine started and able to reach its catalog store. A monitoring system polls it and gets a status code.
- **a metrics answer** — open sessions, open processes, uptime, registered library count, catalog store round-trip time, and whatever else is cheap to read. In a format a monitoring system already parses.

The host is already a .NET Generic Host (`src/hosts/Host/DataphorHost.cs`) and the two CoreWCF hosts under it already run on Kestrel, so the machinery for serving web requests is in the process. That is what makes this idea cheap to *build*; it is not what makes it cheap to *ship*.

## The decisions this needs before it is work

Three, and the first is the one that matters:

- **A new listening port is a security surface.** The product's wire protocol is unauthenticated at the transport level in 4.0 by design (WS11, decision D17), and a health endpoint that reports session counts and library names to anyone who can reach the port is a small information leak on a system that holds medical data. So the endpoint needs, at minimum, a setting that is **off by default**, a bind address that defaults to loopback, and a decision about whether it is readable without a credential. That makes this a WS11-shaped question as much as a WS10 one.
- **Which port, and who configures it.** 8060 and 8061 are compatibility surfaces (the listener and the default instance port) and must not be reused. A health port would be a new instance setting in `ServerConfiguration`, which changes the file an operator sees — the note on that class says the user guide's instance-configuration section has to be amended in the same change.
- **What format.** Plain JSON that anything can read, or the text format Prometheus scrapes, which is what most monitoring deployments would want and which would be the first thing anyone asked for.

## Why it is in the backlog

The plan lists health and metrics endpoints as an idea rather than a commitment. Nothing in the product needs them, no customer has asked, and the honest reading is that this is a feature for a deployment that runs Dataphor beside other monitored services — which may never be this deployment. The cheap half of the value is available without any of it: `dataphor server list` reports what instances exist and whether their services are running, and a scheduled `dataphor d4 eval` against an instance is a liveness check a monitoring system can run today.
