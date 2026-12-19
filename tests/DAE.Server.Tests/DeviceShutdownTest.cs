/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>What the engine's stop does with the devices it stops.</summary>
	[TestFixture]
	public class DeviceShutdownTest
	{
		/// <summary>
		/// A simple-device table whose rows a rolled-back transaction changed, which leaves the device counting it as changed
		/// since its last save: the server's stop saves it. The save compiles against the catalog, and the stop used to stop the
		/// catalog device first, so the save started the catalog device again, which needed a catalog device session, which
		/// started it again, until the process died of a stack overflow.
		/// </summary>
		[Test]
		public void TheStopSavesASimpleDeviceTableWithChangesNotYetSaved()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(TheStopSavesASimpleDeviceTableWithChangesNotYetSaved), "SimpleDevice"))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"RegisterLibrary('SimpleDevice');\r\n" +
					"create device ShutdownDevice class \"SimpleDevice.SimpleDevice\";\r\n" +
					"create table ShutdownProbe in ShutdownDevice { A : Byte, key { A } };\r\n" +
					"insert table { row { 1 A } } into ShutdownProbe;\r\n"
				);

				IServerSession session = instance.Connect();
				try
				{
					IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
					try
					{
						process.BeginTransaction(IsolationLevel.Isolated);
						process.ExecuteScript("insert table { row { 2 A } } into ShutdownProbe;");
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

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That((bool)instance.Evaluate("ShutdownProbe = table { row { 1 A } }"), Is.True, "The table saved at the stop does not hold its rows.");
			}
		}
	}
}
