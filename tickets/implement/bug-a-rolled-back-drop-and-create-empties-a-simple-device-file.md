description: On the device that keeps each table in a file, dropping a table and creating a new one with the same name inside one transaction, and then rolling that transaction back, brings the old table back but leaves its file deleted, so its rows are gone the next time the server starts.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SimpleDevice/Source/SimpleDevice.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, tests/DAE.Server.Tests/RolledBackDropTest.cs, docs/architecture/devices/the-memory-device/dropping-a-table.md, docs/modernization-plan/known-defects.md
repro: verified
----
## What is wrong

The simple device (class `SimpleDevice.SimpleDevice`, `libraries/SimpleDevice/Source/SimpleDevice.cs`) is a memory device that saves each table to a file named after the table's qualified name, `<instance>/Data/<Library>.<Table>.dat`. Its session (`SimpleDeviceSession.InternalExecute`, the `CreateTableNode` branch) answers every user `create table` by deleting any file of that name when the device's reconcile mode includes `Command` (the default), so that a new table does not pick up an old table's rows.

`bug-rolling-back-a-drop-empties-a-memory-table` (K67) made a rolled-back `drop table` give the table back: the memory device keeps a dropped table's storage until the drop can no longer be rolled back, and the simple device keeps the dropped table's header aside (`_droppedHeaders`) and, on the catalog's undo of the drop - a `create table` received while the process is rolling back (`InProcessRollback`) - puts the header back and leaves the file alone. But when the same transaction then creates a new table under the dropped table's name, that create is a user statement, takes the ordinary branch, and deletes the file - which is the old table's file. Rolling back then gives the old table back with whatever storage the memory device kept (its rows if the server had read the table since it started, none if not) and no file, so after a restart the table is empty.

## Reproduction (verified 2026-12-18)

The test below, added to `tests/DAE.Server.Tests/RolledBackDropTest.cs`, fails at HEAD `6e4ef931` on its first assertion: *The rolled-back create deleted the old table's file.* It was taken out of the tree again so that the push after this stage does not turn CI red; add it back as the first step. Two things it needed that are easy to miss: the existing test's local function `TheTablesFile` has to become a private static method of the fixture so both tests can use it, and the rolled-back script needs `SetLibrary('SimpleDevice')` first - `RollBackAtTheOutermostLevel` opens a new session whose current library is `General`, where the table name would resolve to a different table (`General.RolledBackDropFileProbe`) and the create is refused because `General` does not require `SimpleDevice`.

```csharp
		/// <summary>
		/// A simple-device table dropped and created again under the same name in one transaction, which is then rolled back.
		/// The table was saved by one server run and not read by the next, so its rows are only in its file; the new table is
		/// written to and read inside the transaction. The rollback must leave the old table's file as it was, and give the old
		/// table back with the rows in it, in this server run and after a restart.
		/// </summary>
		[Test]
		public void ADropAndCreateOfTheSameNameRolledBackKeepsASimpleDeviceTablesFile()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ADropAndCreateOfTheSameNameRolledBackKeepsASimpleDeviceTablesFile), "SimpleDevice"))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"RegisterLibrary('SimpleDevice');\r\n" +
					"create device RolledBackDropDevice class \"SimpleDevice.SimpleDevice\";\r\n" +
					"create table RolledBackDropFileProbe in RolledBackDropDevice { A : Byte, B : Byte, key { A } };\r\n" +
					"insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into RolledBackDropFileProbe;\r\n"
				);

				string fileName = TheTablesFile(Path.Combine(instance.Server.InstanceDirectory, "Data"));
				long length = new FileInfo(fileName).Length;

				instance.Server.Stop();
				instance.Server.Start();

				RollBackAtTheOutermostLevel
				(
					instance,
					"SetLibrary('SimpleDevice');\r\n" +
					"drop table RolledBackDropFileProbe;\r\n" +
					"create table RolledBackDropFileProbe in RolledBackDropDevice { A : Byte, C : String, key { A } };\r\n" +
					"insert table { row { 9 A, 'new' C } } into RolledBackDropFileProbe;\r\n" +
					"if Count(RolledBackDropFileProbe) <> 1 then raise Error('The new table did not start empty.');\r\n"
				);

				Assert.That(File.Exists(fileName), Is.True, "The rolled-back create deleted the old table's file.");
				Assert.That(new FileInfo(fileName).Length, Is.EqualTo(length), "The rolled-back drop and create changed the old table's file.");
				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "The table given back by the rolled-back drop does not hold its rows.");

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "After a restart the table given back by the rolled-back drop does not hold its rows.");
			}
		}

		/// <summary>The one file the simple device keeps the probe table in, named after the table's qualified name.</summary>
		private static string TheTablesFile(string dataDirectory)
		{
			string[] files = Directory.GetFiles(dataDirectory, "*.RolledBackDropFileProbe.dat");
			Assert.That(files, Has.Length.EqualTo(1), "The simple device did not save the table to one file in " + dataDirectory + ".");
			return files[0];
		}
```

The test deliberately takes the hardest shape: the old table was never read in this server run, so its rows are only in the file and the memory device kept no rows for it; and the new table is read inside the transaction, which matters for the second defect below. Its third assertion (the rows in this server run, before any restart) is the one that catches that second defect once the file is kept.

## Cause and correction

### The file

The create cannot just leave the file alone while a drop of the same name is pending: the new table would then read the old table's rows from it (`SimpleDevice.LoadTable` reads `<name>.dat` the first time a table is read), and if the transaction commits without the new table being saved, a restart would give the new table the old rows. So the create still has to make the file disappear from the new table's view - but reversibly. Proposed: **move it aside instead of deleting it**, and give it back on the rollback.

- At a deferred drop (the `DropTableNode` branch, where the header goes into `_droppedHeaders`), keep, with the header, whether the device had loaded the table (`Device.IsLoaded(tableVar)`) - see the next section. A small private class beside the header (header, was-loaded flag, claimed flag, aside path) is cleaner than adding session state to `SimpleDeviceHeader`, which is public.
- At a user create (the non-rollback branch, `Command` mode, not loading): if this session holds a kept entry whose file name (`Device.GetTableVarFileName`) is the new table's and which has not yet claimed the file, take the most recently kept such entry, mark it as having claimed the file, and if the file exists move it to a side name (for example `fileName + "." + Guid.NewGuid().ToString("N") + ".dropped"`; `LoadTable` reads only the exact name, so any other name is ignored), recording the side path on the entry. Otherwise delete the file as today. "Most recently kept" handles nesting: with drop T0 and create T1 at one level, then drop T1 and create T2 at a nested one, the nested create claims T1's file for T1's entry, and the outer claim on T0's entry is already made.
- At the catalog's undo of the drop (the `InProcessRollback` branch, `TakeDroppedHeader`): if the entry claimed the file, put it back - `File.Move(asidePath, fileName, overwrite: true)` when it had a side path (the new table may have been saved meanwhile by `SaveTable`, through an explicit save or `EndUpdate`), or delete whatever is at the real name when there was no file to move aside.
- In `ReleaseDroppedTables` (the override already there): delete the side file of every entry still holding one - the drop is then final - before clearing the list. That runs at the session's next outermost begin, after a rollback of the outermost level and at session close (`MemoryDeviceSession`, `src/engine/DAE/Device.Memory/MemoryDevice.cs`), never at the outermost commit, which is right here too: `InternalCommitTransaction` saves tables after the memory device's commit and can still fail, and the rollback that follows must find the side file.

Match a kept entry to the new table by file name, not by table variable: the new table is a different `Schema.TableVar` object with the same name, and a create on another device has another directory and so does not collide.

### The loaded mark (static; caught by the test's third assertion)

`SimpleDevice._loadedTables` is a `Schema.Objects`, which matches by **name** (`BaseObjects<T>.IndexOf(T)` goes through `InternalIndexOfName`), and nothing ever removes from it. So when the old table was never loaded but the new table under the same name is read inside the transaction, the name is marked loaded; after the rollback restores the old table's file, `LoadTable` sees the name as loaded and never reads the file, so the old table shows as empty in this server run - and its next save (any insert followed by a commit) overwrites the restored file with that empty-plus-new content. Correction: on the undo of the drop, if the entry says the old table was not loaded at the drop, remove its name from `_loadedTables` (a small `internal` method on `SimpleDevice` that takes the `_loadedTables` lock and removes by `IndexOfName`), so the next read loads the restored file into the storage the memory device gave back. Where the old table was loaded at the drop, its rows are in the kept storage and the mark stays. This is inferred from the code, not observed: the file deletion fails the test first today.

### Not in scope

- A crash between the create and the end of the transaction leaves the old file at its side name: the catalog never persisted the drop, so the old table comes back at the next start without its file - the same loss as the deletion today - plus a stray `.dropped` file. Record it as a `NOTE:` tripwire at the move-aside site rather than fix it (a startup sweep that restores side files would have to know which drop they belonged to).
- Two simple devices sharing one data directory, and the device's other reconcile modes (which never delete the file), are unchanged.

## Documentation to update in the same change

- Replace the `NOTE:` above `_droppedHeaders` in `SimpleDevice.cs` with a comment describing the move-aside and the loaded mark.
- `docs/architecture/devices/the-memory-device/dropping-a-table.md`, section *The simple device*: replace the paragraph naming this ticket with a short description of the behaviour; run `python tools/docs-size-check/check_size.py` (cap 1,500 words).
- `docs/modernization-plan/known-defects.md`, row K67: replace the closing *Not covered* sentence with a line saying the drop-and-create shape is covered by this ticket and `ADropAndCreateOfTheSameNameRolledBackKeepsASimpleDeviceTablesFile`.
- No migration note: an application cannot observe the change except as its data surviving a rollback, and no compatibility surface (class names, formats, error codes) moves. Say so in the handoff.

## Tests to run (targeted)

`dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RolledBackDropTest|Name~Transaction.RolledBackDrop"` - the fixture (now three cases) and the coverage script that covers nested-level drops (it runs on the in-memory device, which this change does not touch, but shares the code path through `MemoryDeviceSession`).

## TODO

- Add the reproduction test above to `RolledBackDropTest.cs` (CRLF, tabs, no byte-order mark - match the file) and the `TheTablesFile` hoist; confirm it fails on the first assertion.
- In `SimpleDeviceSession`, replace the `_droppedHeaders` list of headers with a list of kept entries carrying the header, the was-loaded flag, the claimed flag and the side path; keep `TakeDroppedHeader`/`HeaderFor` working on it.
- Move the file aside at a user create that matches a kept entry by file name; delete as today otherwise.
- On the undo of the drop, give the file back (or clear the real name if nothing was moved aside), and unmark the name in `_loadedTables` when the old table was not loaded at the drop (new `internal` method on `SimpleDevice`).
- In `ReleaseDroppedTables`, delete remaining side files.
- `NOTE:` tripwire at the move-aside site for the crash case.
- Update the comment, the architecture page and the K67 row as listed; run the docs size check and `python tools/docs-link-check/check_links.py` as the docs workflow does.
- Run the targeted tests; name the filter in the review handoff.
