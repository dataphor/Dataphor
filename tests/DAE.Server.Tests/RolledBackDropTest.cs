/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A drop table rolled back at the outermost transaction level, which the coverage script Transaction.RolledBackDrop cannot
	/// reach: the harness runs every script inside an implicit transaction, so each of its blocks is a nested level. See
	/// bug-rolling-back-a-drop-empties-a-memory-table (K67).
	/// </summary>
	/// <remarks>
	/// The outermost level is the shape that differs. The server process rolls back every device session before the catalog's,
	/// so by the time the catalog's undo of the drop reaches the in-memory device that device session has ended its
	/// transaction and is in none at all; what it keeps for a dropped table is released there, after the undo, rather than at
	/// the next rollback. And the simple device's file can only be looked at from here: a table is read back from its file only
	/// by a server that has not read it yet, which takes a restart. Each case has a TestServerInstance of its own because the
	/// simple-device cases stop and start the server.
	/// </remarks>
	[TestFixture]
	public class RolledBackDropTest
	{
		/// <summary>
		/// Rows changed and the table dropped in one transaction, rolled back: the table comes back with the rows it held before
		/// the transaction began. The device keeps the storage and the undo of the rows past the drop, and the undo of the rows
		/// runs against that storage before the catalog's undo gives it back.
		/// </summary>
		[Test]
		public void ADropRolledBackAtTheOutermostLevelGivesTheTableBackAsItWas()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ADropRolledBackAtTheOutermostLevelGivesTheTableBackAsItWas)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create table RolledBackDropProbe in System.Temp { A : Byte, B : Byte, key { A } };\r\n" +
					"insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into RolledBackDropProbe;\r\n"
				);

				RollBackAtTheOutermostLevel
				(
					instance,
					"insert table { row { 3 A, 3 B } } into RolledBackDropProbe;\r\n" +
					"delete RolledBackDropProbe where A = 1;\r\n" +
					"drop table RolledBackDropProbe;\r\n"
				);

				Assert.That((bool)instance.Evaluate("RolledBackDropProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "The rolled-back drop did not give the table back as it was before the transaction.");
				Assert.DoesNotThrow(() => instance.ExecuteScript("insert table { row { 3 A, 3 B } } into RolledBackDropProbe;"), "The table given back by the rolled-back drop does not take a row.");
				Assert.That((int)instance.Evaluate("Count(RolledBackDropProbe)"), Is.EqualTo(3));
			}
		}

		/// <summary>
		/// The shape measured against the simple device: a table saved to its file by one server run, and dropped and rolled
		/// back by the next before anything has read it. The rows are then only in the file, so the device has no storage to
		/// keep, and the undo of the drop used to answer the catalog's create of the table by deleting the file.
		/// </summary>
		[Test]
		public void ADropRolledBackKeepsASimpleDeviceTablesFile()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ADropRolledBackKeepsASimpleDeviceTablesFile), "SimpleDevice"))
			{
				instance.Server.Start();
				instance.ExecuteScript(CreateTheProbeTable);

				string dataDirectory = Path.Combine(instance.Server.InstanceDirectory, "Data");
				string fileName = TheTablesFile(dataDirectory);
				long length = new FileInfo(fileName).Length;

				instance.Server.Stop();
				instance.Server.Start();

				RollBackAtTheOutermostLevel(instance, "drop table RolledBackDropFileProbe;\r\n");

				Assert.That(File.Exists(fileName), Is.True, "The rolled-back drop deleted the table's file.");
				Assert.That(new FileInfo(fileName).Length, Is.EqualTo(length), "The rolled-back drop changed the table's file.");
				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "The table given back by the rolled-back drop did not read its rows back from its file.");
			}
		}

		/// <summary>
		/// A simple-device table referred to for the first time since the server started inside the transaction that reads it,
		/// changes it, drops it and rolls it back. The catalog loads the table's definition from its store at that first
		/// reference, and the memory device took that load for a create in the transaction, so the drop looked like one of a
		/// table the transaction had created: it freed the rows read from the file, and the table came back empty while the
		/// device took its file as read.
		/// </summary>
		[Test]
		public void ADropRolledBackInTheTransactionThatFirstReadTheTableKeepsItsRows()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ADropRolledBackInTheTransactionThatFirstReadTheTableKeepsItsRows), "SimpleDevice"))
			{
				instance.Server.Start();
				instance.ExecuteScript(CreateTheProbeTable);

				instance.Server.Stop();
				instance.Server.Start();

				RollBackAtTheOutermostLevel
				(
					instance,
					"if Count(RolledBackDropFileProbe) <> 2 then raise Error('The table did not read its rows from its file.');\r\n" +
					"insert table { row { 3 A, 3 B } } into RolledBackDropFileProbe;\r\n" +
					"drop table RolledBackDropFileProbe;\r\n"
				);

				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "The rolled-back drop gave the table back without the rows it had read from its file.");
			}
		}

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
				instance.ExecuteScript(CreateTheProbeTable);

				string dataDirectory = Path.Combine(instance.Server.InstanceDirectory, "Data");
				string fileName = TheTablesFile(dataDirectory);
				long length = new FileInfo(fileName).Length;

				instance.Server.Stop();
				instance.Server.Start();

				RollBackAtTheOutermostLevel(instance, DropAndCreateTheProbeTable);

				Assert.That(File.Exists(fileName), Is.True, "The rolled-back create deleted the old table's file.");
				Assert.That(new FileInfo(fileName).Length, Is.EqualTo(length), "The rolled-back drop and create changed the old table's file.");
				Assert.That(TheProbeTablesFiles(dataDirectory), Is.EqualTo(new[] { fileName }), "The rolled-back drop and create left a file of the probe table behind.");
				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "The table given back by the rolled-back drop does not hold its rows.");

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 1 A, 1 B }, row { 2 A, 2 B } }"), Is.True, "After a restart the table given back by the rolled-back drop does not hold its rows.");
			}
		}

		/// <summary>
		/// The same drop and create, committed. The create sets the old table's file aside rather than deleting it, so that a
		/// rollback can put it back; once the drop is committed nothing is left of that file, and the new table holds its own
		/// rows alone, after a restart as well.
		/// </summary>
		[Test]
		public void ADropAndCreateOfTheSameNameCommittedLeavesOnlyTheNewTablesFile()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ADropAndCreateOfTheSameNameCommittedLeavesOnlyTheNewTablesFile), "SimpleDevice"))
			{
				instance.Server.Start();
				instance.ExecuteScript(CreateTheProbeTable);

				string dataDirectory = Path.Combine(instance.Server.InstanceDirectory, "Data");
				string fileName = TheTablesFile(dataDirectory);

				instance.Server.Stop();
				instance.Server.Start();

				CommitAtTheOutermostLevel(instance, DropAndCreateTheProbeTable);

				Assert.That(TheProbeTablesFiles(dataDirectory), Is.EqualTo(new[] { fileName }), "The committed drop and create left a file of the old table behind.");

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That((bool)instance.Evaluate("RolledBackDropFileProbe = table { row { 9 A, 'new' C } }"), Is.True, "After a restart the table created under the dropped table's name does not hold its own rows alone.");
			}
		}

		private const string CreateTheProbeTable =
			"RegisterLibrary('SimpleDevice');\r\n" +
			"create device RolledBackDropDevice class \"SimpleDevice.SimpleDevice\";\r\n" +
			"create table RolledBackDropFileProbe in RolledBackDropDevice { A : Byte, B : Byte, key { A } };\r\n" +
			"insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into RolledBackDropFileProbe;\r\n";

		// Run by a process of its own, whose current library is General, where the table name would resolve to another table
		// that General cannot create on the device, because it does not require SimpleDevice.
		private const string DropAndCreateTheProbeTable =
			"SetLibrary('SimpleDevice');\r\n" +
			"drop table RolledBackDropFileProbe;\r\n" +
			"create table RolledBackDropFileProbe in RolledBackDropDevice { A : Byte, C : String, key { A } };\r\n" +
			"insert table { row { 9 A, 'new' C } } into RolledBackDropFileProbe;\r\n" +
			"if Count(RolledBackDropFileProbe) <> 1 then raise Error('The new table did not start empty.');\r\n";

		/// <summary>The one file the simple device keeps the probe table in, named after the table's qualified name.</summary>
		private static string TheTablesFile(string dataDirectory)
		{
			string[] files = Directory.GetFiles(dataDirectory, "*.RolledBackDropFileProbe.dat");
			Assert.That(files, Has.Length.EqualTo(1), "The simple device did not save the table to one file in " + dataDirectory + ".");
			return files[0];
		}

		/// <summary>Every file in the data directory whose name carries the probe table's, the file a create sets aside included.</summary>
		private static string[] TheProbeTablesFiles(string dataDirectory)
		{
			return Directory.GetFiles(dataDirectory, "*RolledBackDropFileProbe*");
		}

		/// <summary>Runs the statements in a transaction the process opens itself, so that they run at its outermost level, and rolls it back.</summary>
		private static void RollBackAtTheOutermostLevel(TestServerInstance instance, string statements)
		{
			RunAtTheOutermostLevel(instance, statements, process => process.RollbackTransaction());
		}

		/// <summary>Runs the statements in a transaction the process opens itself, and commits it.</summary>
		private static void CommitAtTheOutermostLevel(TestServerInstance instance, string statements)
		{
			RunAtTheOutermostLevel(instance, statements, process => process.CommitTransaction());
		}

		/// <summary>
		/// Runs the statements in a transaction the process opens itself, so that they run at its outermost level, and ends it,
		/// then stops the process, which closes its device sessions.
		/// </summary>
		private static void RunAtTheOutermostLevel(TestServerInstance instance, string statements, Action<IServerProcess> endTransaction)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.BeginTransaction(IsolationLevel.Isolated);
					process.ExecuteScript(statements);
					endTransaction(process);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
		}
	}
}
