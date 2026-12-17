/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What dropping one of a device's class attributes does. Some D4 objects are backed by a .NET class, and the attributes of
	/// their class definition are applied to the live object as properties; a drop took the attribute out of the definition and
	/// left the property it had set on the live object, so the running device went on enforcing a setting its own catalog no
	/// longer held until the server was restarted. The statement is now refused instead, and changes nothing.
	/// </summary>
	/// <remarks>
	/// The refusal is not about the device statement in particular: it covers every class definition with a live instance behind
	/// it, which is the device's own and the class definitions of an altered device type map and device operator map. All three
	/// reach the one check in AlterNode.AlterClassDefinition by the same call, so the device's own is the only one tested.
	/// A drop on an object with nothing live behind it - an operator, a scalar type, a representation, a property accessor - is
	/// unaffected and still removes the attribute; DeviceClassAttributeNameErrorTest and DeviceClassAttributeRerunTest cover that
	/// side over an operator.
	/// </remarks>
	[TestFixture]
	public class DeviceClassAttributeDropTest : DeviceClassAttributeFixture
	{
		/// <summary>
		/// Dropping a device's row limit is refused, and leaves both the catalog's definition and the running device as they were.
		/// Asserted by error code rather than by message text, because the engine wraps the statement and script errors around it.
		/// </summary>
		[Test]
		public void TestDroppingAnAttributeOfALiveDeviceIsRefused()
		{
			ExecuteScript("create device DropRefusedDevice class \"System.MemoryDevice\";");
			ExecuteScript("alter device DropRefusedDevice alter class { create \"MaxRowCount\" = \"1\" };");

			Exception exception = Assert.Catch(() => ExecuteScript("alter device DropRefusedDevice alter class { drop \"MaxRowCount\" };"));

			DataphorException error = FindError(exception, (int)Runtime.RuntimeException.Codes.ClassAttributeCannotBeDropped);
			Assert.That(error, Is.Not.Null, "The drop was not refused: " + exception);
			Assert.That(error.Message, Does.Contain("MaxRowCount"));
			Assert.That(Script("DropRefusedDevice"), Does.Contain("\"MaxRowCount\" = \"1\""));
			Assert.That(MaxRowCount("DropRefusedDevice"), Is.EqualTo(1));
		}

		/// <summary>
		/// A statement that mixes a drop with an alter applies neither, with nothing undoing it: the refusal is raised before any
		/// attribute is touched.
		/// </summary>
		/// <remarks>
		/// Run with the engine's per-statement transactions off, which is what makes the refusal's position visible at all. With
		/// them on, a refusal raised after the alter loop had already applied the alter is undone by the statement's own
		/// transaction, and the device and its definition read the same either way - measured both ways on 2026-12-17 by moving
		/// the refusal below the alter loop: green with implicit transactions on, red with them off. What the undo leaves behind
		/// for a statement that fails part-way is DeviceClassAttributeRollbackTest's subject, not this one's.
		/// </remarks>
		[Test]
		public void TestADropMixedWithAnAlterAppliesNeither()
		{
			ExecuteScript("create device MixedDropDevice class \"System.MemoryDevice\";");
			ExecuteScript("alter device MixedDropDevice alter class { create \"IgnoreUnsupported\" = \"true\", create \"MaxRowCount\" = \"1\" };");
			ExecuteScript("SetUseImplicitTransactions(false);");

			Exception exception = Assert.Catch(() => ExecuteScript("alter device MixedDropDevice alter class { alter \"IgnoreUnsupported\" = \"false\", drop \"MaxRowCount\" };"));

			Assert.That(FindError(exception, (int)Runtime.RuntimeException.Codes.ClassAttributeCannotBeDropped), Is.Not.Null, "The drop was not refused: " + exception);
			Assert.That(IgnoreUnsupported("MixedDropDevice"), Is.True);
			Assert.That(Script("MixedDropDevice"), Does.Contain("\"IgnoreUnsupported\" = \"true\""));
		}
	}
}
