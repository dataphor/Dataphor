/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a device definition's RequiresAuthentication attribute leaves on the running device, and which login the device
	/// session it decides on is then given. The setter used to discard its argument, so the setting could be turned off and never
	/// on; the in-memory device is what the cases set it on, because nothing outside the engine is needed to create one.
	/// </summary>
	[TestFixture]
	public class DeviceRequiresAuthenticationTest : DeviceClassAttributeFixture
	{
		[Test]
		public void TestRequiresAuthenticationAttributeIsApplied()
		{
			Process.Execute("create device AuthOnDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\" };", null);
			Process.Execute("create device AuthOffDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"False\" };", null);

			Assert.That(Device("AuthOnDevice").RequiresAuthentication, Is.True, "set to True");
			Assert.That(Device("AuthOffDevice").RequiresAuthentication, Is.False, "set to False");
		}

		/// <summary>
		/// What the setting decides: with it on, a device session is given the device user defined for the Dataphor user that is
		/// connecting, and with it off the device's own UserID, whether a device user is defined for that user or not.
		/// </summary>
		/// <remarks>
		/// Read off GetDeviceSessionInfo rather than off a connection, because the in-memory device ignores the credentials it is
		/// given and no back end is reachable from an unattended run - but that call is the whole of the decision, and every device
		/// reaches its back end with what it returns. Both devices are given the same device user, so the only difference between
		/// the two answers is the setting.
		/// </remarks>
		[Test]
		public void TestRequiresAuthenticationDecidesWhichLoginTheDeviceSessionIsGiven()
		{
			Process.Execute("create device AuthOnLoginDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"True\", \"UserID\" = \"DeviceOwnLogin\" };", null);
			Process.Execute("create device AuthOffLoginDevice class \"System.MemoryDevice\" attributes { \"RequiresAuthentication\" = \"False\", \"UserID\" = \"DeviceOwnLogin\" };", null);
			Process.Execute("CreateDeviceUser('Admin', Name('AuthOnLoginDevice'), 'AdminDeviceLogin', 'AdminDevicePassword');", null);
			Process.Execute("CreateDeviceUser('Admin', Name('AuthOffLoginDevice'), 'AdminDeviceLogin', 'AdminDevicePassword');", null);

			Assert.That(DeviceSessionUserName("AuthOnLoginDevice"), Is.EqualTo("AdminDeviceLogin"), "on, with a device user defined");
			Assert.That(DeviceSessionUserName("AuthOffLoginDevice"), Is.EqualTo("DeviceOwnLogin"), "off, with the same device user defined");
		}

		/// <summary>The login a device session on the named device would be opened with, for the Dataphor user this fixture connects as.</summary>
		private string DeviceSessionUserName(string deviceName)
		{
			ServerProcess process = (ServerProcess)Process;
			return Device(deviceName).GetDeviceSessionInfo(process, process.ServerSession.User, process.ServerSession.SessionInfo).UserName;
		}
	}
}
