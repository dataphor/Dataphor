/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a class-definition statement reports for an attribute name the definition does not carry. Some D4 objects are backed
	/// by a .NET class, and the statement that alters one names the attributes to create, alter or drop; a drop by a name that is
	/// not there - which is what a typo looks like - read the list at index -1 and reported an internal array failure that said
	/// nothing about the name.
	/// </summary>
	[TestFixture]
	public class DeviceClassAttributeNameErrorTest : DeviceClassAttributeFixture
	{
		/// <summary>
		/// Dropping an attribute the definition does not carry reports it by name, with the same error the alter arm raises for the
		/// same condition: ClassAttributeNotFound, 107164. Asserted by code rather than by message text, because the engine wraps
		/// the statement and script errors around it.
		/// </summary>
		[Test]
		public void TestDroppingAnUnknownAttributeReportsItByName()
		{
			ExecuteScript("create device DropUnknownAttributeDevice class \"System.MemoryDevice\";");

			Exception exception = Assert.Catch(() => ExecuteScript("alter device DropUnknownAttributeDevice alter class { drop \"Bogus\" };"));

			DataphorException error = FindError(exception, 107164);
			Assert.That(error, Is.Not.Null, "The drop did not report ClassAttributeNotFound.");
			Assert.That(error.Message, Does.Contain("Bogus"));
		}
	}
}
