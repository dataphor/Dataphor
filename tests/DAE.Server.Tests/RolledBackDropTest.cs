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
	/// second one stops and starts the server.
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
				instance.ExecuteScript
				(
					"RegisterLibrary('SimpleDevice');\r\n" +
					"create device RolledBackDropDevice class \"SimpleDevice.SimpleDevice\";\r\n" +
					"create table RolledBackDropFileProbe in RolledBackDropDevice { A : Byte, B : Byte, key { A } };\r\n" +
					"insert table { row { 1 A, 1 B }, row { 2 A, 2 B } } into RolledBackDropFileProbe;\r\n"
				);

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

			// The one file the simple device keeps the probe table in, named after the table's qualified name.
			static string TheTablesFile(string dataDirectory)
			{
				string[] files = Directory.GetFiles(dataDirectory, "*.RolledBackDropFileProbe.dat");
				Assert.That(files, Has.Length.EqualTo(1), "The simple device did not save the table to one file in " + dataDirectory + ".");
				return files[0];
			}
		}

		/// <summary>Runs the statements in a transaction the process opens itself, so that they run at its outermost level, and rolls it back.</summary>
		private static void RollBackAtTheOutermostLevel(TestServerInstance instance, string statements)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.BeginTransaction(IsolationLevel.Isolated);
					process.ExecuteScript(statements);
					process.RollbackTransaction();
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
