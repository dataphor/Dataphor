description: Nothing checks that a library can actually be installed on a server holding only the other libraries it says it needs, so a library whose setup script quietly uses a neighbour's feature installs only by luck of the order. One test could close the whole class.
architecture: docs/modernization-plan.md#ws3-test-suite
files: libraries/System.Internet/System.Internet.d4l, tests/DAE.Server.Tests/LibraryLoadingTest.cs, tests/DAE.Server.Tests/CorpusLibrary.cs, tests/DAE.Server.Tests/TestServerInstance.cs
tradeoffs: It is one server start per library to guard a class with one known member, now fixed, and the libraries that cannot register without a database server or a pre-created device need an exclusion list that a maintainer then has to keep honest - which is where the next person's time actually goes.
----
## The class of defect

A library declares the libraries it requires in its `.d4l` descriptor, and its `Documents/Register.d4` runs when it is registered. Nothing checks that the second only uses what the first declares. When they disagree the library registers or fails depending on what else is already on the server, which is a fault that hides until a deployment happens to register in a different order.

One instance was found and fixed: `System.Internet`'s registration script ended in `ExecuteScript`, a `Frontend` operator, while its descriptor declared only `System` (`bug-system-internet-registration-needs-frontend`). The fix for that ticket carries a reproduction for `System.Internet` alone - an arm of `tests/DAE.Server.Tests/LibraryLoadingTest.cs` - so the instance is covered, but the class is not.

At the time of filing it was the only dishonest descriptor among the thirteen libraries under `libraries/`: the other twelve declare requisites that cover what their scripts use, `Frontend` included, which declares `SimpleDevice`. The twelve samples under `samples/` and the ten test libraries under `tests/libraries/` were not checked - thirty of the thirty-five descriptors in the tree have a registration script.

## What would close it

A sweep that, for each library with a registration script, starts a server carrying only that library's declared requisite closure plus the library itself, and asserts registration succeeds. A server has to be started per library because registering two on one server would let the second see the first's objects, which is the very thing being ruled out. `tests/DAE.Server.Tests/TestServerInstance.cs` already takes the set of library folders to copy, and `tests/DAE.Server.Tests/CorpusLibrary.cs` already reads descriptors, so the pieces exist.

The sweep would also catch the opposite error - a descriptor declaring a requisite its scripts do not use - though only if it were extended to try the closure minus one, which multiplies the server starts and is probably not worth it.

## Why a maintainer might not want it

Three things make this less attractive than it first looks:

- **Cost.** Thirty server starts, run one after another because two engines in one process share the engine's static state (the note on `TestServerInstance` says so). Nobody has measured what that costs in this suite; a `fix/`-stage probe measured a few seconds per `dataphor d4 run --in-process`, process start included, which is the wrong figure for an in-process fixture but the only one to hand. **Measure one start before committing to this**, and say the figure in the ticket that implements it.
- **An exclusion list.** Some libraries cannot register on a bare server whatever their descriptor says: `TestFramework.Coverage.Devices` needs a device named `TestingDevice` to exist first, which the migration notes already record, and the live-device fixtures create such devices from environment variables. Those libraries have to be excluded by name, and each exclusion is a hole in the guard that someone has to keep honest.
- **One known member.** The class had exactly one instance in fifteen years, and it is fixed. The guard earns its keep only against future edits - a new library, or a registration script that grows a call to a neighbour's operator.

## What to decide

Either this sweep is worth thirty server starts in the suite, or the honest answer is that the per-library reproduction already filed is enough and the class should be closed with a `NOTE:` in the accepted-tradeoff form - at the top of `tests/DAE.Server.Tests/LibraryLoadingTest.cs`, saying the sweep was weighed and declined and what would make it worth revisiting. Either outcome is a result; what should not happen is this sitting on the board unread.
