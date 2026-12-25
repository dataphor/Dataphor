/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Dropping an operator that <c>create type</c> generated. An application drops the equality or the comparison of its own
	/// type to declare another in its place, so that drop has to leave a type that still loads, and nothing that goes on
	/// comparing with the operator that is gone.
	/// </summary>
	/// <remarks>
	/// What uses a generated operator is recorded as using the type instead (Plan.AttachDependency), so the drop used to find
	/// nothing that used it. The type's stored definition then named a missing object: a type like a system type is loaded as
	/// the server starts, and the server did not open (113239). The cases that restart the server have one of their own.
	/// </remarks>
	[TestFixture]
	public class GeneratedOperatorDropTest
	{
		/// <summary>The ID of the first of two rows in the order of their values: 1 by the generated comparison, 2 by the replacement below.</summary>
		private const string FirstInOrder = "ToList(cursor(table { row { 1 ID, OwnCmp(1) V }, row { 2 ID, OwnCmp(2) V } } order by { V }))[0].ID";

		private const string CreateReversedCompare =
			"create operator iCompare(const L : OwnCmp, const R : OwnCmp) : Integer begin result := R.Value ?= L.Value; end;\r\n";

		private static void Restart(TestServerInstance instance)
		{
			instance.Server.Stop();
			instance.Server.Start();
		}

		/// <summary>Requires the statement to be refused because the object it drops is in use, and returns the message.</summary>
		private static string AssertRefusedAsInUse(TestServerInstance instance, string statement)
		{
			Exception exception = Assert.Catch(() => instance.ExecuteScript(statement), statement + " was not refused.");
			for (Exception current = exception; current != null; current = current.InnerException)
				if ((current is CompilerException compilerException) && (compilerException.Code == (int)CompilerException.Codes.ObjectHasDependents))
					return current.Message;
			Assert.Fail(statement + " was refused for another reason: " + exception);
			return null;
		}

		[Test]
		public void ATypeLoadsAfterADropOfItsGeneratedOperators()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ATypeLoadsAfterADropOfItsGeneratedOperators)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create type NoEqual like Integer; drop operator iEqual(NoEqual, NoEqual);\r\n" +
					"create type NoCompare like Integer; drop operator iCompare(NoCompare, NoCompare);\r\n" +
					"create type NoIsSpecial like Integer; drop operator IsSpecial(NoIsSpecial);\r\n" +
					// Not like a system type, so it is loaded at its first use rather than as the server starts.
					"create type Pt { representation Pt { X : Integer, Y : Integer } }; drop operator iEqual(Pt, Pt);\r\n"
				);

				Restart(instance);

				Assert.That(instance.Evaluate("NoEqual(1).Value + NoCompare(2).Value + NoIsSpecial(3).Value + Pt(4, 5).Y"), Is.EqualTo(11));
			}
		}

		[Test]
		public void AReplacedComparisonOrdersTheSameBeforeAndAfterARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AReplacedComparisonOrdersTheSameBeforeAndAfterARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type OwnCmp like Integer;");
				// Ordering by the type is what makes its generated sort, which holds the comparison.
				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(1), "with the generated comparison");

				instance.ExecuteScript("drop operator iCompare(OwnCmp, OwnCmp);\r\n" + CreateReversedCompare);
				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(2), "with the replacement");

				Restart(instance);

				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(2), "with the replacement, after a restart");
			}
		}

		/// <summary>
		/// The same for equality, which has a sort of its own. The declared sort is there because a drop of the equality sort was
		/// carried out as a drop of the declared one.
		/// </summary>
		/// <remarks>The type has two properties because a list of a type held as a number is searched by hash first (NativeSet), so an equality that joins two different numbers is not asked.</remarks>
		[Test]
		public void AReplacedEqualityIsTheOneAListIsSearchedWith()
		{
			const string DistinctCount = "Count(Distinct({ Pt(1, 1), Pt(1, 2) }))";
			const string FirstPoint = "ToList(cursor(table { row { 1 ID, Pt(1, 1) V }, row { 2 ID, Pt(2, 2) V } } order by { V }))[0].ID";

			using (TestServerInstance instance = new TestServerInstance(nameof(AReplacedEqualityIsTheOneAListIsSearchedWith)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type Pt { representation Pt { X : Integer, Y : Integer } }; create sort Pt using right.value.X ?= left.value.X;");
				Assert.That(instance.Evaluate(DistinctCount), Is.EqualTo(2), "with the generated equality");

				instance.ExecuteScript
				(
					"drop operator iEqual(Pt, Pt);\r\n" +
					"create operator iEqual(const L : Pt, const R : Pt) : Boolean begin result := L.X = R.X; end;"
				);
				Assert.That(instance.Evaluate(DistinctCount), Is.EqualTo(1), "with the replacement");

				Restart(instance);

				Assert.That(instance.Evaluate(DistinctCount), Is.EqualTo(1), "with the replacement, after a restart");

				instance.ExecuteScript("drop operator iEqual(Pt, Pt);");
				Assert.That(instance.Evaluate(FirstPoint), Is.EqualTo(2), "The declared sort went with the equality.");
			}
		}

		[Test]
		public void ATypeWhoseListsWereSearchedIsDropped()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ATypeWhoseListsWereSearchedIsDropped)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type OwnCmp like Integer;");
				Assert.That(instance.Evaluate("Count(Distinct({ OwnCmp(1), OwnCmp(1) }))"), Is.EqualTo(1));

				Assert.DoesNotThrow(() => instance.ExecuteScript("drop type OwnCmp;"));
			}
		}

		[Test]
		public void ARolledBackDropLeavesTheTypeAsItWas()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ARolledBackDropLeavesTheTypeAsItWas)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type OwnCmp like Integer;");
				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(1), "before the drop");

				instance.ExecuteScript
				(
					"begin\r\n" +
					"\tBeginTransaction();\r\n" +
					"\tExecute('drop operator iCompare(OwnCmp, OwnCmp);');\r\n" +
					"\tRollbackTransaction();\r\n" +
					"end;"
				);
				Assert.That(((Schema.ScalarType)instance.Server.Catalog["General.OwnCmp"]).ComparisonOperator, Is.Not.Null, "The type no longer knows its comparison.");
				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(1), "after the rollback");

				Restart(instance);

				Assert.That(instance.Evaluate(FirstInOrder), Is.EqualTo(1), "after the rollback and a restart");
				Assert.That(instance.Evaluate("OwnCmp(1) ?= OwnCmp(2)"), Is.EqualTo(-1), "after the rollback and a restart");
			}
		}

		/// <summary>
		/// A representation without its selector or an accessor, and a special without its operators, cannot be loaded again, so
		/// dropping one of those is refused; dropping the special itself still takes its operators with it.
		/// </summary>
		[Test]
		public void AnOperatorItsOwnerCannotDoWithoutIsNotDropped()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnOperatorItsOwnerCannotDoWithoutIsNotDropped)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type Pt { representation Pt { X : Integer, Y : Integer }, special Origin Pt(0, 0) };");

				Assert.Multiple
				(
					() =>
					{
						Assert.That(AssertRefusedAsInUse(instance, "drop operator Pt(Integer, Integer);"), Does.Contain("Representation"));
						Assert.That(AssertRefusedAsInUse(instance, "drop operator Pt.ReadX(Pt);"), Does.Contain("Property"));
						Assert.That(AssertRefusedAsInUse(instance, "drop operator Pt.WriteX(Pt, Integer);"), Does.Contain("Property"));
						Assert.That(AssertRefusedAsInUse(instance, "drop operator PtOrigin();"), Does.Contain("Special"));
						Assert.That(AssertRefusedAsInUse(instance, "drop operator IsOrigin(Pt);"), Does.Contain("Special"));
					}
				);

				instance.ExecuteScript("alter type Pt { drop special Origin }; drop type Pt;");
			}
		}

		[Test]
		public void AComparisonAKeyUsesIsNotDropped()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AComparisonAKeyUsesIsNotDropped)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type OwnCmp like Integer; create table Keyed { V : OwnCmp, key { V } };");

				string message = AssertRefusedAsInUse(instance, "drop operator iCompare(OwnCmp, OwnCmp);");
				Assert.That(message, Does.Contain("OwnCmpUniqueSort").And.Contain("Keyed"));
				Assert.That(instance.Evaluate("OwnCmp(1) ?= OwnCmp(2)"), Is.EqualTo(-1), "The refused drop took the comparison.");

				instance.ExecuteScript("drop table Keyed; drop operator iCompare(OwnCmp, OwnCmp);");
			}
		}

		/// <summary>Dropping a type takes what depends on it too, a type like it included, although each has operators the other cases refuse to drop.</summary>
		[Test]
		public void ATypeIsStillDroppedWithATypeLikeIt()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(ATypeIsStillDroppedWithATypeLikeIt)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create type Outer like Integer; create type Inner like Outer; drop type Outer;");
				Assert.That(instance.Evaluate("exists (Objects where Name = 'General.Inner')"), Is.False);
			}
		}

		/// <summary>
		/// Dropping a special drops its generated operators, and the search for their device maps goes through what the catalog
		/// store lists as depending on the type. A constraint dropped just before is still listed there, and could not be resolved.
		/// </summary>
		[Test]
		public void AConstraintAndASpecialAreDroppedTogether()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AConstraintAndASpecialAreDroppedTogether)))
			{
				instance.Server.Start();
				instance.ExecuteScript
				(
					"create type Dropped like String { constraint TV Length(value.Value) = 3, special Unknown Dropped('999') };" +
					"create type Altered like String { constraint TV Length(value.Value) = 3, special Unknown Altered('999') };"
				);

				Assert.Multiple
				(
					() =>
					{
						Assert.DoesNotThrow(() => instance.ExecuteScript("drop type Dropped;"));
						Assert.DoesNotThrow(() => instance.ExecuteScript("alter type Altered { drop constraint TV, drop special Unknown };"));
					}
				);
				Assert.That(instance.Evaluate("Altered('12345').Value"), Is.EqualTo("12345"), "The constraint is still enforced.");
			}
		}

		/// <summary>
		/// A type mapped into a SQL device has generated maps for its operators, and the map of a dropped one named an operator
		/// that no longer resolved, so the type could be neither unmapped nor dropped. A map somebody declared refuses the drop.
		/// </summary>
		/// <remarks>
		/// No database server is contacted: the device's connection class is the recording one of TestFramework.SQLRecorder and
		/// every setting that connects on start is off, as in DeviceTranslationGoldenTests. The restart is what makes the maps
		/// load again from the store, which is where the leftover one failed.
		/// </remarks>
		[Test]
		public void TheDeviceMapOfADroppedOperatorGoesWithIt()
		{
			const string UseDeviceLibrary = "SetLibrary('MSSQLDevice');\r\n";
			const string IsSpecialIsMapped = "exists (Objects where (IndexOf(Name, 'MapDevice_MSSQLDevice.IsSpecial') >= 0) and (IndexOf(Description, 'OwnSpecial') >= 0))";

			using (TestServerInstance instance = new TestServerInstance(nameof(TheDeviceMapOfADroppedOperatorGoesWithIt), "Connection", "SQLDevice", "MSSQLDevice", "TestFramework.SQLRecorder"))
			{
				instance.Server.Start();
				instance.ExecuteScript("EnsureLibraryRegistered('MSSQLDevice'); EnsureLibraryRegistered('TestFramework.SQLRecorder');");
				instance.ExecuteScript
				(
					UseDeviceLibrary +
					"create device MapDevice reconciliation { mode = { command }, master = device } class \"MSSQLDevice.MSSQLDevice\"\r\n" +
					"\tattributes\r\n" +
					"\t{\r\n" +
					"\t\t\"ServerName\" = \"no.such.server.invalid\", \"DatabaseName\" = \"GeneratedOperatorDrop\", \"UseIntegratedSecurity\" = \"True\",\r\n" +
					"\t\t\"ConnectionClass\" = \"SQLRecorder.RecordingConnection\",\r\n" +
					"\t\t\"ShouldDetermineVersion\" = \"False\", \"ShouldEnsureDatabase\" = \"False\", \"ShouldEnsureOperators\" = \"False\"\r\n" +
					"\t};\r\n" +
					"create type OwnCmp like Integer;\r\n" +
					"create type OwnSpecial like Integer;\r\n" +
					"create type Pt { representation Pt { X : Integer, Y : Integer } };\r\n" +
					"alter device MapDevice\r\n" +
					"{\r\n" +
					"\tcreate type OwnCmp class \"SQLDevice.SQLInteger\",\r\n" +
					"\tcreate type OwnSpecial class \"SQLDevice.SQLInteger\",\r\n" +
					"\tcreate operator iEqual(Pt, Pt) class \"SQLDevice.SQLEqual\"\r\n" +
					"};"
				);

				Assert.That(AssertRefusedAsInUse(instance, UseDeviceLibrary + "drop operator iEqual(Pt, Pt);"), Does.Contain("MapDevice"));

				// The new special remakes IsSpecial, and the map of the one before it says every value is ordinary.
				Assert.That(instance.Evaluate(IsSpecialIsMapped), Is.True, "The device made no map for IsSpecial, so there is nothing here to leave behind.");
				instance.ExecuteScript(UseDeviceLibrary + "alter type OwnSpecial { create special Zero OwnSpecial(0) };");
				Assert.That(instance.Evaluate(IsSpecialIsMapped), Is.False, "The map of the IsSpecial that was remade is still there.");

				instance.ExecuteScript(UseDeviceLibrary + "drop operator iCompare(OwnCmp, OwnCmp);");

				Restart(instance);

				Assert.DoesNotThrow(() => instance.ExecuteScript(UseDeviceLibrary + "alter device MapDevice { drop type OwnCmp }; drop type OwnCmp;"), "The type could not be unmapped and dropped.");
			}
		}
	}
}
