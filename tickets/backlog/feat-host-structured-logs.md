description: Let a server's log be collected and searched by ordinary log tooling, by writing each entry as data with named fields alongside the existing human-readable file, instead of only as lines of text in a format from 2008.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/engine/Server/Server/Server.cs, src/hosts/Host/DataphorHost.cs
difficulty: medium
tradeoffs: The existing log file is a surface operators read and the product serves over its own protocol, so it cannot be replaced — only added to — which means carrying two logs; and a deployment that wants its logs in a collector can already tail the existing file with an agent that parses it.
----
## What is missing

A Dataphor instance writes one log: a rolling text file in the instance's own folder, in the format it has had since 3.1, one timestamped line per entry. An elevated process also writes to the Windows event log under the source `Dataphor Server`.

Nothing about that log is machine-readable. There are no field names, no severity other than what the text implies, no session or process identifier as a field, no correlation between the lines belonging to one request. A deployment that collects logs centrally — which is how anything is operated now — has to write a parser for this product's own line format, and that parser breaks whenever a message's wording changes.

## Why the existing log cannot simply be replaced

Three reasons, all of them firm:

- **Operators read it.** The format is what the administration documentation describes and what somebody diagnosing a problem on a customer machine opens.
- **The product serves it.** `Diagnostics.ListLogs` and `Diagnostics.ShowLog` are D4 operators that read the instance's log files and hand them back over the protocol, which is how Dataphoria shows a server's log. They are a compatibility surface.
- **It already survived the port deliberately.** The host program's own logging was rebuilt on the standard .NET logging abstraction when the Generic Host landed, and the comment at that site records the decision explicitly: the *server's* own logging was left alone, because re-implementing the rolling file on a logging provider would change a compatibility surface for no gain.

So this is an addition, not a change. Whatever is written in a structured form is written **beside** the existing file, which keeps working exactly as it does.

## What it would be

Each log entry emitted as data with named fields — timestamp, severity, instance, session identifier, process identifier, message, and the exception type and message where there is one — in a format log collectors already read, written either to a second file or through the standard .NET logging abstraction so that a deployment can choose a destination.

The host already has the second of those: the Generic Host is built with the standard logging builder, and the host's own lifecycle lines go through it. What is missing is the engine's own `LogMessage` reaching it. That is the seam this idea would have to open, and opening it carefully is most of the work: the engine does not depend on the hosting assembly, log entries are written from any thread at any time including during start-up before anything is configured, and the write must stay cheap enough that logging an instance under load does not change its behaviour.

## The decisions this needs before it is work

- **Where the structured log goes.** A second file in the instance folder is self-contained and needs no configuration; routing through the logging abstraction is more flexible and makes the destination a configuration question, which means a new instance setting, which changes the file an operator sees.
- **Whether both logs carry the same entries.** Two logs that disagree about what happened is worse than one log. The simplest honest answer is that they carry exactly the same entries in two forms, and that the structured one is off unless asked for.
- **What a session or process identifier in a log entry reveals.** This is a system that holds medical data; a message is already whatever the engine chose to write, but adding fields invites adding *more* fields, and a log that grows a parameter value or a statement text is a data-protection problem. Whatever is settled here should name what must never become a field.

## Why it is in the backlog

The plan lists structured logs as an idea rather than a commitment, and the practical path is already open: a collection agent that tails the existing file gets the same entries today, at the cost of a parser nobody wants to maintain. This ticket is worth doing when a deployment actually collects logs centrally and that parser becomes the thing that breaks.
