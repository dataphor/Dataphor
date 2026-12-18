/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A table created by copying an expression - create table B from (SomeQuery) - is held to its own key by the engine, in
	/// the session that creates it as well as in every session after a restart, and it records the same dependencies as the
	/// same table written out column by column.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of bug-a-copied-key-is-enforced-only-by-the-storage. Schema.TableVar.CopyTableVar marks every key it
	/// copies inherited and Compiler.CompileTableVarKeyConstraints skips an inherited key, so the statement used to compile no
	/// key constraint at all for such a table: nothing in the engine held it to one row per key value, and - because compiling
	/// that constraint is also what records the operators the constraint needs as dependencies of the table - the table was
	/// written into the catalog store with a dependency list that could not recompile its own stored definition.
	/// </para>
	/// <para>
	/// What a regression looks like differs between the two halves, which is worth knowing before reading the cases. The
	/// enforcement half fails as an assertion. The restart half does not: a stored definition recompiled against dependencies
	/// that are not there leaves the compiler unable to resolve =, and its fallback for that (Compiler.EmitEqualNode and
	/// Compiler.EmitBinaryNode, which rewrite = as Compare(..) = 0 and hand it back to each other) never terminates, so the
	/// whole test process dies on a .NET stack overflow no catch can intercept and NUnit reports nothing for any case in the
	/// run. That is why the restart case asserts only the positive - that the copied table is usable and its key enforced
	/// after the restart - rather than asserting on an error: a run of this fixture that produces no result at all is the
	/// failure, not the absence of one.
	/// </para>
	/// <para>
	/// Server-free and device-free: the default in-memory device shows all four, because the omission was the engine's and had
	/// nothing to do with any device. What the same omission looks like on a real database - a table of one picture column,
	/// which a SQL device identifies by no columns at all and builds no unique index for, so that it holds two identical rows
	/// where it should hold one - is LivePGSQLDeviceTest.ACopiedKeyOfNoColumnsStillHoldsTheTableToOneRow, which needs a
	/// PostgreSQL server.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server, and restarts it in two of the cases (see the note on TestServerInstance about
	// two engines in one process).
	[TestFixture]
	public class CopiedKeyEnforcementTest
	{
		/// <summary>One server for the fixture. Each case creates tables of its own, and the restarts below cost the others
		/// nothing: TestServerInstance connects a session per call, and what a restart loses - the rows in the in-memory
		/// device - no case reads across another.</summary>
		private TestServerInstance _instance;

		[OneTimeSetUp]
		public void StartTheServer()
		{
			_instance = new TestServerInstance(nameof(CopiedKeyEnforcementTest));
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
		/// The engine refuses a duplicate row in the session that created the copy, with its own key violation. Which layer
		/// refuses is the whole point of the case, so the message is what is asserted: before the fix the in-memory device's
		/// index refused this row instead, with Internal Index Error: "Duplicate key violation.", and a device that cannot
		/// build an index for the key - a SQL device over a picture column - refused nothing at all.
		/// </summary>
		[Test]
		public void TheEngineRefusesADuplicateRowInTheSessionThatCopiedTheTable()
		{
			_instance.ExecuteScript
			(
				"create table CopiedKeySource { PID : Integer, key { PID } };"
					+ " insert row { 1 PID } into CopiedKeySource;"
					+ " create table CopiedKeyTarget from (CopiedKeySource);"
			);

			Exception refusal = Refusal("insert row { 1 PID } into CopiedKeyTarget;", "the row already in the copied table was inserted again without being refused");
			AssertTheEngineRefusedItOverTheKey(refusal, "in the session that copied the table");
			Assert.That(_instance.Evaluate("Count(CopiedKeyTarget)"), Is.EqualTo(1), "the copied table does not hold exactly the one row its source held");
		}

		/// <summary>
		/// A copied table survives a restart and its key is enforced afterwards. The insert after the restart is the statement
		/// that used to kill the process: it is the first mention of the table, so it is where the stored definition is
		/// recompiled. The in-memory device starts empty, so the source's row is gone and the first insert must be accepted.
		/// </summary>
		[Test]
		public void ACopiedTableIsUsableAndItsKeyEnforcedAfterARestart()
		{
			_instance.ExecuteScript
			(
				"create table RestartKeySource { PID : Integer, key { PID } };"
					+ " insert row { 1 PID } into RestartKeySource;"
					+ " create table RestartKeyCopy from (RestartKeySource);"
			);

			_instance.Server.Stop();
			_instance.Server.Start();

			_instance.ExecuteScript("insert row { 2 PID } into RestartKeyCopy;");

			Exception refusal = Refusal("insert row { 2 PID } into RestartKeyCopy;", "the row already in the copied table was inserted again after the restart without being refused");
			AssertTheEngineRefusedItOverTheKey(refusal, "after the restart");
			Assert.That(_instance.Evaluate("Count(RestartKeyCopy)"), Is.EqualTo(1), "the copied table does not hold exactly the one row inserted into it after the restart");
		}

		/// <summary>
		/// The invariant both halves above reduce to: a table created by copying an expression records the same dependencies as
		/// the same table written out column by column. A dependency is what the loader brings in before recompiling a stored
		/// definition, so a missing one is what the restart case dies of, and this case is the one that names the gap instead
		/// of the symptom. The source is its own declared equivalent here - same columns, same key, same orders - and the orders
		/// are in it because the sort a copied order needs is recorded by its own line of the fix: one order takes the type's
		/// default sort and one carries a sort of its own, which that line records differently (the sort itself against what the
		/// sort's own definition is built from), so one case covers both of its branches.
		/// </summary>
		[Test]
		public void ACopiedTableRecordsTheSameDependenciesAsADeclaredOne()
		{
			_instance.ExecuteScript("create table DependencyDeclared { PID : Integer, Payload : String, Label : String, key { PID }, order { Payload }, order { Label sort CompareText(left.value, right.value) } };");
			_instance.ExecuteScript("create table DependencyCopied from (DependencyDeclared);");

			AssertNoDependencyTheOtherLacks("General.DependencyDeclared", "General.DependencyCopied");
			AssertNoDependencyTheOtherLacks("General.DependencyCopied", "General.DependencyDeclared");
		}

		/// <summary>
		/// A copied key that is sparse is still sparse after a restart. A sparse key ignores the rows that carry a nil in its
		/// columns, so any number of them may share that nil, and a strict key treats two nils as equal and permits one such row.
		/// Schema.TableVar.CopyTableVar copies the source key's sparseness as a flag and Schema.Key.EmitStatement stores no flag,
		/// so the statement has to write the sparseness into the key's metadata or the next server start reads the key as strict
		/// and refuses rows the session that copied the table accepted. The source is an outer join whose join columns are named
		/// differently, which is where a sparse key is inferred: the left rows that match nothing carry a nil in the right key's
		/// column, and two of them are copied here - which only a sparse key permits.
		/// </summary>
		[Test]
		public void ACopiedSparseKeyIsStillSparseAfterARestart()
		{
			_instance.ExecuteScript
			(
				"create table SparseKeyLeft { ID : Integer, Name : String, key { ID } };"
					+ " create table SparseKeyRight { RID : Integer, Note : String, key { RID } };"
					+ " insert row { 1 ID, 'a' Name } into SparseKeyLeft;"
					+ " insert row { 2 ID, 'b' Name } into SparseKeyLeft;"
					+ " create table SparseKeyCopy from (SparseKeyLeft left join SparseKeyRight by ID = RID);"
			);
			Assert.That(_instance.Evaluate("Count(SparseKeyCopy)"), Is.EqualTo(2), "the copy did not take both of the rows only its sparse key permits");

			_instance.Server.Stop();
			_instance.Server.Start();

			_instance.ExecuteScript("insert row { 1 ID, 'a' Name, nil RID, nil Note } into SparseKeyCopy;");
			Assert.That
			(
				() => _instance.ExecuteScript("insert row { 2 ID, 'b' Name, nil RID, nil Note } into SparseKeyCopy;"),
				Throws.Nothing,
				"a second row sharing the nil in the copied key's column was refused after the restart, so the key was read as strict"
			);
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
			return String.Format("((ObjectDependencies where Object_ID = ObjectID('{0}')) add {{ ObjectName(Dependency_Object_ID) DepName }} over {{ DepName }})", tableVarName);
		}

		/// <summary>The error the script raised, or a failure saying <paramref name="accepted"/> if it ran.</summary>
		private Exception Refusal(string script, string accepted)
		{
			try
			{
				_instance.ExecuteScript(script);
			}
			catch (Exception exception)
			{
				return exception;
			}
			Assert.Fail(accepted);
			return null;
		}

		/// <summary>
		/// That the error carries the code a violated constraint the engine compiled raises, and that its text is the key's own
		/// message. The code is the assertion that says which layer refused the row - the in-memory device's index refusal
		/// carries a code of its own (RowCannotBeStored, 104241, wrapping Internal Index Error: "Duplicate key violation.",
		/// which is the only thing it carried when this case saw it before the fix) - and the text is what says the engine
		/// refused it over the key rather than over anything else.
		/// </summary>
		private static void AssertTheEngineRefusedItOverTheKey(Exception refusal, string what)
		{
			string messages = FrontendFixture.FlattenMessages(refusal);
			Assert.That
			(
				InProcessTestFixture.FindError(refusal, (int)Runtime.RuntimeException.Codes.GeneralConstraintViolation),
				Is.Not.Null,
				String.Format("{0}: no constraint the engine compiled refused the row. {1}", what, messages)
			);
			Assert.That(messages, Does.Contain("already has a row with PID"), String.Format("{0}: the refusal is not the key's own message. {1}", what, messages));
		}
	}
}
