/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a device definition's RequiresAuthentication attribute leaves on the running device. The setter used to discard its
	/// argument, so the setting could be turned off and never on; the in-memory device is what the case sets it on, because
	/// nothing outside the engine is needed to create one.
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
	}
}
