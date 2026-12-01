# The command groups of the dataphor tool

What each group of `dataphor` commands does: one page per group, because each carries the reasoning behind its own verbs. Part of the [Dataphor architecture](../../architecture.md); the five programs, the output formats and the exit-code contract are on the parent page, [command-line-tools.md](../command-line-tools.md), and how any of these commands reaches a server is in [connecting.md](connecting.md).

| Group | What it is for | Page |
|---|---|---|
| `dataphor d4` | Run a D4 script, evaluate one expression, or type D4 at an interactive prompt, in either output format | [d4-group.md](command-groups/d4-group.md) |
| `dataphor server` | Host an instance in a console session, and register, remove, start and stop the Windows service for one | [server-group.md](command-groups/server-group.md) |
| `dataphor catalog` | The catalog rebuild workflow from a command line: rebuild from an application's own scripts, write parts of a catalog out as D4, and check that every object a catalog holds still loads | [catalog-group.md](command-groups/catalog-group.md) |
| `dataphor library` | The four verbs a deployment of an application reaches for: list what an instance has and what is on disk, register a library, check a library folder before a server is given it, and run a library's own D4 documents | [library-group.md](command-groups/library-group.md) |

The plan's [WS10](../../modernization-plan.md#ws10-utilities-and-developer-tooling) section lists the group that follows (`docs`) and the work item that adds it; it becomes a page in this folder when it lands. This page was one page holding every group until the library group arrived and took it past the architecture pages' word limit, which is split rather than raised. The D4 group had no page of its own until the interactive prompt arrived with reasoning behind it.

What the groups have in common is that each adds as little mechanism as it can. Every verb drives operators the engine already ships, or host code the two shipped host executables already run, so that what an operator can do by hand in the development environment a deployment can do from a script - and so that the tool is never where a behaviour is decided. Where a verb does add something of its own, the page for its group says what, and why it could not be borrowed.
