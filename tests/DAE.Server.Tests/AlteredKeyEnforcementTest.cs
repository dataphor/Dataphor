/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A table an alter statement has changed - its uniqueness rules switched on or off, one of them made sparse or made the
	/// one the rows are physically kept in, a sort order added - still loads at the next server start, and records what the
	/// same table declared that way from the start records.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of bug-altering-whether-a-key-is-checked-is-not-acted-on, whose seven measured symptoms are one
	/// omission: alter table and alter view rewrote the table's stored definition and re-derived nothing that definition
	/// needs. A stored definition is recompiled against its recorded dependencies alone (docs/architecture/catalog-and-store.md),
	/// so a definition that needs one operator more than the table records cannot be compiled, and every statement naming the
	/// table then fails for the life of the instance while its rows sit in the store with nothing able to reach them.
	/// </para>
	/// <para>
	/// Each case compares the altered table's dependency record with a <i>declared twin</i> - the same table written with the
	/// altered definition from the start, which loads correctly - rather than naming operators: which operator is missing is
	/// an artifact of which key happens to be clustered and of the column types, where the comparison with the twin is the
	/// whole class. Equality in both directions where nothing the alter does makes a recorded dependency unnecessary;
	/// one-directional where it does, because dependencies are added and never cleared (AlterTableVarNode.ReDeriveKeys says
	/// why).
	/// </para>
	/// <para>
	/// The in-server half of the same defect - switching a check off and having it stop refusing duplicates, switching it on
	/// over rows that break it and being refused, a tag value that is not a truth value being refused by the statement that
	/// writes it - is in the coverage script Tables.d4, which needs no restart and so belongs at the lower layer.
	/// </para>
	/// <para>
	/// Server-free and device-free: the default in-memory device shows all of these, because the omission was the engine's.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server and restarts it in every case (see the note on TestServerInstance about two
	// engines in one process).
	[TestFixture]
	public class AlteredKeyEnforcementTest
	{
		/// <summary>One server for the fixture. Each case creates tables of its own, and the restarts cost the others nothing:
		/// TestServerInstance connects a session per call, and what a restart loses - the rows in the in-memory device - no
		/// case reads across another.</summary>
		private TestServerInstance _instance;

		[OneTimeSetUp]
		public void StartTheServer()
		{
			_instance = new TestServerInstance(nameof(AlteredKeyEnforcementTest));
			try
			{
				_instance.Server.Start();
			}
			catch
			{
				_instance.Dispose();
				_instance = null;
				throw;
			}
		}

		[OneTimeTearDown]
		public void StopTheServer()
		{
			if (_instance != null)
			{
				_instance.Dispose();
				_instance = null;
			}
		}

		/// <summary>
		/// Switching a key's check on records what policing it needs. The first arm of the defect: the statement was accepted
		/// and the table could not be read from the next server start, missing the order operator the key constraint's
		/// restriction of the table is read through.
		/// </summary>
		[Test]
		public void EnforcingAKeyRecordsWhatThatCosts()
		{
			Declare("EnforceAltered", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\" } }");
			Declare("EnforceDeclared", "{ A : Byte, U : Byte, key { A }, key { U } }");
			_instance.ExecuteScript("alter table EnforceAltered { alter key { U } alter tags { alter DAE.Enforced = \"true\" } };");

			AssertTheSameDependenciesAs("EnforceAltered", "EnforceDeclared");
			AssertItLoadsAfterARestart("EnforceAltered");
		}

		/// <summary>
		/// Switching a key's check off stops the engine refusing duplicates in the same server, not only after a restart, and
		/// leaves a table that still loads. The dependency comparison is one-directional here: the operators the dropped
		/// constraint needed stay recorded, which is the residue drop key and drop order already leave.
		/// </summary>
		[Test]
		public void UnenforcingAKeyTakesEffectAtOnce()
		{
			Declare("UnenforceAltered", "{ A : Byte, U : Byte, key { A }, key { U } }");
			Declare("UnenforceDeclared", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\" } }");
			_instance.ExecuteScript("alter table UnenforceAltered { alter key { U } alter tags { create DAE.Enforced = \"false\" } };");

			_instance.ExecuteScript("insert row { 1 A, 30 U } into UnenforceAltered;");
			Assert.That
			(
				() => _instance.ExecuteScript("insert row { 2 A, 30 U } into UnenforceAltered;"),
				Throws.Nothing,
				"a second row sharing the unenforced key's value was refused in the server that ran the alter, so the statement had not been acted on"
			);

			AssertNoDependencyTheOtherLacks("UnenforceDeclared", "UnenforceAltered");
			AssertItLoadsAfterARestart("UnenforceAltered");
		}

		/// <summary>
		/// Making a key sparse takes effect at once and records what the sparse constraint needs. A sparse key ignores the rows
		/// that carry a nil in its columns, so any number of them may share that nil; a strict key treats two nils as equal and
		/// permits one such row. One-directional, as above: the strict constraint's operators stay recorded.
		/// </summary>
		[Test]
		public void MakingAKeySparseTakesEffectAtOnce()
		{
			Declare("SparseAltered", "{ A : Byte, U : Byte { nil }, key { A }, key { U } }");
			Declare("SparseDeclared", "{ A : Byte, U : Byte { nil }, key { A }, key { U } tags { DAE.IsSparse = \"true\" } }");
			_instance.ExecuteScript("alter table SparseAltered { alter key { U } alter tags { create DAE.IsSparse = \"true\" } };");

			_instance.ExecuteScript("insert row { 1 A, nil U } into SparseAltered;");
			Assert.That
			(
				() => _instance.ExecuteScript("insert row { 2 A, nil U } into SparseAltered;"),
				Throws.Nothing,
				"a second row sharing the nil in the sparse key's column was refused in the server that ran the alter, so the statement had not been acted on"
			);

			AssertNoDependencyTheOtherLacks("SparseDeclared", "SparseAltered");
			AssertItLoadsAfterARestart("SparseAltered");
		}

		/// <summary>
		/// Moving which key the rows are physically kept in records what the <i>other</i> keys' constraints then need. This arm
		/// compiles nothing of its own - it writes one tag - so nothing attached at a compilation site could have covered it:
		/// the operators change because the meaning of the definition changed, which is why the fix re-derives rather than
		/// attaching per site.
		/// </summary>
		[Test]
		public void ClusteringAKeyRecordsWhatTheOtherKeysThenNeed()
		{
			Declare("ClusterAltered", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\" } }");
			Declare("ClusterDeclared", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\", DAE.IsClustered = \"true\" } }");
			_instance.ExecuteScript("alter table ClusterAltered { alter key { U } alter tags { create DAE.IsClustered = \"true\" } };");

			AssertTheSameDependenciesAs("ClusterAltered", "ClusterDeclared");
			AssertItLoadsAfterARestart("ClusterAltered");
		}

		/// <summary>
		/// The same, written with the deprecated spelling of the tag. The engine reads only the current spelling when it works out
		/// which key the rows are kept in, and translates the deprecated one where a key is compiled - so a statement writing the
		/// deprecated spelling moved the clustering only at the next server start, by which time nothing was left to record what the
		/// move costs.
		/// </summary>
		[Test]
		public void ClusteringAKeyWithTheDeprecatedTagRecordsItToo()
		{
			Declare("ClusterOldAltered", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\" } }");
			Declare("ClusterOldDeclared", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\", DAE.IsClustered = \"true\" } }");
			_instance.ExecuteScript("alter table ClusterOldAltered { alter key { U } alter tags { create Storage.IsClustered = \"true\" } };");

			AssertTheSameDependenciesAs("ClusterOldAltered", "ClusterOldDeclared");
			AssertItLoadsAfterARestart("ClusterOldAltered");
		}

		/// <summary>
		/// Dropping a key and creating it again records what the created key needs. This is the route the defect's own fix
		/// ticket offered as the workaround for switching a check on, and it did not work either - which is why refusing the
		/// alter statement would not have been an answer on its own.
		/// </summary>
		[Test]
		public void DroppingAKeyAndCreatingItAgainRecordsWhatItNeeds()
		{
			Declare("RecreateAltered", "{ A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = \"false\" } }");
			Declare("RecreateDeclared", "{ A : Byte, U : Byte, key { A }, key { U } }");
			_instance.ExecuteScript("alter table RecreateAltered { drop key { U } }; alter table RecreateAltered { create key { U } };");

			AssertTheSameDependenciesAs("RecreateAltered", "RecreateDeclared");
			AssertItLoadsAfterARestart("RecreateAltered");
		}

		/// <summary>
		/// An order added to a table, or to a view, records the sort its column carries. Both statements are here because they
		/// are two code sites - AlterTableNode and AlterViewNode - sharing every helper, and the defect was measured on each.
		/// </summary>
		[Test]
		public void AddingAnOrderRecordsItsSort()
		{
			string sorted = "order { N sort CompareText(left.value, right.value) }";
			Declare("OrderAltered", "{ A : Byte, N : String, key { A } }");
			Declare("OrderDeclared", "{ A : Byte, N : String, key { A }, " + sorted + " }");
			_instance.ExecuteScript("create view OrderViewAltered OrderAltered;");
			_instance.ExecuteScript("create view OrderViewDeclared OrderAltered { " + sorted + " };");
			_instance.ExecuteScript("alter view OrderViewAltered { create " + sorted + " };");
			_instance.ExecuteScript("alter table OrderAltered { create " + sorted + " };");

			AssertTheSameDependenciesAs("OrderAltered", "OrderDeclared");
			AssertTheSameDependenciesAs("OrderViewAltered", "OrderViewDeclared");
			AssertItLoadsAfterARestart("OrderAltered");
			AssertItLoadsAfterARestart("OrderViewAltered");
		}

		/// <summary>Creates a table in the default in-memory device with the given definition.</summary>
		private void Declare(string name, string definition)
		{
			_instance.ExecuteScript(String.Format("create table {0} {1};", name, definition));
		}

		/// <summary>
		/// Restarts the server and reads the table variable, which is where a stored definition its own dependency record
		/// cannot recompile fails - the first statement naming it is what loads it.
		/// </summary>
		/// <remarks>
		/// The in-memory device starts empty, so every case's rows are gone and the count is zero; that the read answers at
		/// all is the assertion.
		/// </remarks>
		private void AssertItLoadsAfterARestart(string name)
		{
			_instance.Server.Stop();
			_instance.Server.Start();

			Assert.That
			(
				() => _instance.Evaluate(String.Format("Count({0})", name)),
				Throws.Nothing,
				String.Format("{0} could not be read after a restart, so its stored definition needs something its dependency record does not carry", name)
			);
		}

		/// <summary>Fails naming any dependency either table variable records and the other does not.</summary>
		private void AssertTheSameDependenciesAs(string left, string right)
		{
			AssertNoDependencyTheOtherLacks(left, right);
			AssertNoDependencyTheOtherLacks(right, left);
		}

		/// <summary>Fails naming the dependencies <paramref name="left"/> records and <paramref name="right"/> does not.</summary>
		private void AssertNoDependencyTheOtherLacks(string left, string right)
		{
			string difference = String.Format("{0} minus {1}", DependencyNames(left), DependencyNames(right));
			if (!Equals(_instance.Evaluate(String.Format("Count({0})", difference)), 0))
				Assert.Fail
				(
					String.Format
					(
						"{0} records dependencies {1} does not: {2}",
						left,
						right,
						_instance.Evaluate(String.Format("ScriptData('{0}')", difference.Replace("'", "''")))
					)
				);
		}

		/// <summary>The names of the objects the named table variable records a dependency on, as a D4 table expression.</summary>
		private static string DependencyNames(string tableVarName)
		{
			return String.Format("((ObjectDependencies where Object_ID = ObjectID('General.{0}')) add {{ ObjectName(Dependency_Object_ID) DepName }} over {{ DepName }})", tableVarName);
		}
	}
}
