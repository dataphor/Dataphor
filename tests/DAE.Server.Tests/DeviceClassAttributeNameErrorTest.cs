/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a class-definition statement reports for an attribute name the definition does not carry, and what it leaves behind.
	/// Some D4 objects are backed by a .NET class, and the statement that alters one names the attributes to create, alter or
	/// drop; a drop by a name that is not there - which is what a typo looks like - read the list at index -1 and reported an
	/// internal array failure that said nothing about the name.
	/// </summary>
	/// <remarks>
	/// Both cases are over an operator, whose class is instantiated afresh on every compilation and so has no live object behind
	/// it. On an object that does have one - a device, or a device's type or operator map - a drop is now refused before the name
	/// is ever looked up (DeviceClassAttributeDropTest), so these two behaviours are reachable only over the no-instance objects:
	/// operators, aggregate operators, scalar types, representations and property accessors.
	/// </remarks>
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
			ExecuteScript("create operator DropUnknownAttributeOp() : Guid class \"System.NewGuidNode\";");

			Exception exception = Assert.Catch(() => ExecuteScript("alter operator DropUnknownAttributeOp() alter class { drop \"Bogus\" };"));

			DataphorException error = FindError(exception, 107164);
			Assert.That(error, Is.Not.Null, "The drop did not report ClassAttributeNotFound.");
			Assert.That(error.Message, Does.Contain("Bogus"));
		}

		/// <summary>
		/// A statement whose second drop names an attribute that is not there keeps the one it had already dropped. The drops are
		/// applied one at a time, so the error arrives with the class definition already changed, and what puts it back is the
		/// implicit transaction the statement runs in rather than the order of the read and the removal.
		/// </summary>
		[Test]
		public void TestADropThatFailsKeepsTheAttributeItAlreadyDropped()
		{
			ExecuteScript("create operator PartialDropOp() : Guid class \"System.NewGuidNode\";");
			ExecuteScript("alter operator PartialDropOp() alter class { create \"Nonesuch\" = \"100\" };");

			Assert.Catch(() => ExecuteScript("alter operator PartialDropOp() alter class { drop \"Nonesuch\", drop \"Bogus\" };"));

			Assert.That(OperatorScript("PartialDropOp()"), Does.Contain("\"Nonesuch\" = \"100\""));
		}
	}
}
