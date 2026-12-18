description: The command that checks every object in a server's catalog still loads reports a failure as a message and a name, so an operator whose stored definition no longer compiles is reported without showing the definition.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/hosts/Cli/CatalogCommands.cs, src/hosts/Cli/Program.cs
tradeoffs: The report already names the object, its library and its id, which is enough to go and look at the definition by hand; adding the source makes the report longer for every failure, and an operator wanting the text can script the object.
----
## Why

`dataphor catalog verify` walks every row of `System.CatalogObjects` and reports each object it cannot load. A failure to load is a failure to compile the object's stored definition, and after `feat-errors-carry-the-source-they-came-from` the exception behind it carries the source around the failing position. The report does not show it: `WriteVerifyReport` prints `failure.Message`, which `Failure.Describe` (`src/hosts/Cli/Program.cs:118`) builds from the exception's message and the messages of its causes, with no details.

This is the shape GitHub issue #106 described - a catalog failure reported with object ids and nothing to act on. Naming the object, its library and its id already answers most of that; showing the definition that will not compile would answer the rest.

## What it would take

Decide whether the source belongs in `Failure.Describe` (every command that reports a failure gets it) or only in the verify report (one command, one call site), and whether the JSON form carries it as a field of its own beside `message`. Then read the `Context` of the innermost exception in the chain that has one, the way the Windows client's error dialog reaches details.

## Expected behaviour

An operator or view whose stored definition no longer compiles is reported with the lines of that definition around the failure, so that an operator running the command can see what to fix without first scripting the object by hand. The readable report stays readable with several failures in it, and the JSON form stays a shape a script can read.
