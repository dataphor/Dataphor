/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>Reading the first row of a held query plan, shared by the two fixtures below, which have different base fixtures.</summary>
	internal static class HeldPlan
	{
		/// <summary>The ID of the first row the given plan produces, through a cursor opened and closed around the read.</summary>
		/// <remarks>Closed before returning, because a plan with a cursor open is deliberately never recompiled.</remarks>
		public static int FirstID(IServerExpressionPlan plan)
		{
			IServerCursor cursor = plan.Open(null);
			try
			{
				IRow row = plan.RequestRow();
				try
				{
					Assert.That(cursor.Next(), Is.True, "the plan returned no rows");
					cursor.Select(row);
					return (int)row["ID"];
				}
				finally
				{
					plan.ReleaseRow(row);
				}
			}
			finally
			{
				plan.Close(cursor);
			}
		}
	}

	/// <summary>
	/// What a plan the caller compiled once and uses more than once answers after the catalog has changed underneath it. A
	/// compilation captures a great deal of the catalog as it stood - the sort a scalar type orders by, resolved into the plan's
	/// order; which operator overload a call takes; which conversion path a value follows; which parts of the plan a storage
	/// device said it can run - and nothing consulted the plan-cache timestamp for a plan the caller is already holding, so
	/// every answer after a catalog change was worked out from a catalog that was gone, with no error and nothing to say so.
	/// Such a plan is now compiled afresh before it answers again; for a query plan the new compilation is accepted only where
	/// it describes the same result the caller was already given, and is otherwise refused with error 106214.
	/// </summary>
	/// <remarks>
	/// K49 in the known-defects register. Nothing here opens a transaction: every statement commits, and what is under test is
	/// what the held plan answers afterwards. <c>PreparedPlanRecompileTest</c> is the sibling fixture and keeps K46's own rule -
	/// a compiled statement that changes the catalog is good for one execution, whether or not anything else moved the catalog -
	/// which fires on a *second* execution and so cannot reach the statement arm here, whose whole point is the first one.
	/// </remarks>
	[TestFixture]
	public class HeldPlanStalenessTest : InProcessTestFixture
	{
		private int _next;

		private string Unique(string prefix) { return prefix + (++_next).ToString(); }

		/// <summary>
		/// The load-bearing case: a scalar type gains a sort after a query plan over it was prepared, and the held plan orders
		/// by the new sort. Compiling resolves a scalar type's ordering into the plan's order and key columns
		/// (<c>Compiler.GetSort</c>), so the held plan was ordering by the generated sort the type had when it was compiled.
		/// </summary>
		/// <remarks>
		/// The same question <c>SchemaCacheInvalidationTest.CreateSortInvalidatesCachedPlans</c> asks of the server's shared
		/// memo of compiled plans, with one held plan in place of its two prepares. The sort created here compares the other way
		/// round, so the first row by <c>N</c> becomes the last.
		/// </remarks>
		[Test]
		public void TestCreatedSortReachesAHeldPlansCursor()
		{
			string type = Unique("HPSortType"), table = Unique("HPSortTable");
			ExecuteScript(String.Format(@"
				create type {0} like String;
				create table {1} {{ ID : Integer, N : {0}, key {{ ID }} }};
				insert table {{ row {{ 1 ID, 'a' N }}, row {{ 2 ID, 'b' N }}, row {{ 3 ID, 'c' N }} }} into {1};
			", type, table));

			IServerExpressionPlan plan = Process.PrepareExpression(String.Format("select {0} order by {{ N }}", table), null);
			try
			{
				Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(1));
				string order = plan.Order.Name;
				Schema.TableVar described = plan.TableVar;

				ExecuteScript(String.Format("create sort {0} using CompareText(right.value, left.value);", type));

				Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(3), "a held plan still orders by the sort the type had when it was prepared");
				// The published order is the same definition either way - the sort the compiler fills in from the column's own
				// type is not part of it - which is why this case passes the equivalence gate rather than being refused by it.
				Assert.That(plan.Order.Name, Is.EqualTo(order));
				// And the plan describes its result out of the compilation it holds now rather than out of the one that was
				// displaced, whose plan catalog has been disposed - the getter caches the table variable it resolved.
				Assert.That(plan.TableVar, Is.Not.SameAs(described));
				Assert.That(plan.TableVar.Name, Is.EqualTo(described.Name));
			}
			finally
			{
				Process.UnprepareExpression(plan);
			}
		}

		/// <summary>A better operator overload created after a held plan was prepared is the one the plan calls.</summary>
		[Test]
		public void TestCreatedOverloadReachesAHeldPlansEvaluate()
		{
			string op = Unique("HPOp");
			ExecuteScript(String.Format("create operator {0}(const X : Decimal) : String begin result := 'Decimal'; end;", op));

			IServerExpressionPlan plan = Process.PrepareExpression(String.Format("{0}(5)", op), null);
			try
			{
				Assert.That(plan.Evaluate(null).AsNative, Is.EqualTo("Decimal"));

				ExecuteScript(String.Format("create operator {0}(const X : Integer) : String begin result := 'Integer'; end;", op));

				Assert.That(plan.Evaluate(null).AsNative, Is.EqualTo("Integer"), "a held plan still calls the worse overload");
			}
			finally
			{
				Process.UnprepareExpression(plan);
			}
		}

		/// <summary>
		/// The statement arm, on the held plan's *first* execution: an insert prepared before a better operator overload
		/// arrived writes what the better overload returns.
		/// </summary>
		/// <remarks>
		/// K46's rule does not reach this - its trigger is "this plan's node tree contains a statement that changes the catalog,
		/// and it has been executed once already", and an insert is neither - which is why the trigger for this one is the
		/// timestamp rather than an execution count.
		/// </remarks>
		[Test]
		public void TestCreatedOverloadReachesAHeldStatementPlansFirstExecution()
		{
			string op = Unique("HPStmtOp"), table = Unique("HPStmtTable");
			ExecuteScript(String.Format(@"
				create operator {0}(const X : Decimal) : Integer begin result := 1; end;
				create table {1} {{ ID : Integer, N : Integer, key {{ ID }} }};
			", op, table));

			IServerStatementPlan plan = Process.PrepareStatement(String.Format("insert table {{ row {{ 1 ID, {0}(5) N }} }} into {1};", op, table), null);
			try
			{
				ExecuteScript(String.Format("create operator {0}(const X : Integer) : Integer begin result := 2; end;", op));

				plan.Execute(null);

				Assert.That(
					Instance.Evaluate(String.Format("({0} where ID = 1)[].N", table)),
					Is.EqualTo(2),
					"a held statement plan still called the worse overload on its first execution");
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}
		}

		/// <summary>
		/// A held plan whose statement is a <c>create type ... like</c>, recompiled: the type it builds is the one the
		/// statement describes.
		/// </summary>
		/// <remarks>
		/// The reproduction of a defect this fix's review found. Compiling a create scalar type statement with a like clause
		/// used to write the representations it generates from the liked type back into the statement, so the second
		/// compilation read the generated like representation's name as one the caller had written and generated an
		/// <c>As&lt;liked type&gt;</c> representation beside it, leaving the type with two system-provided representations:
		/// the execution failed with <c>CompilerException</c> 105236 rather than creating the type. Compiling such a statement
		/// now writes none of the definitions it builds into it, so a later compilation has no earlier output to meet
		/// (<c>Compiler.CompileCreateScalarTypeStatement</c>). This arm reaches it on the plan's *first* execution; K46's
		/// reaches it on a later one (<c>PreparedPlanRecompileTest</c> is that fixture, and the same fix covers it). The
		/// emitted create script is the instrument rather than the absence of an error, because the type also has to be the
		/// one a direct execution builds.
		/// </remarks>
		[Test]
		public void TestAHeldCreateTypePlanBuildsTheTypeItsStatementDescribes()
		{
			string type = Unique("HPCreateType"), op = Unique("HPCreateTypeOp");
			string statement = String.Format("create type {0} like String;", type);

			IServerStatementPlan plan = Process.PrepareStatement(statement, null);
			try
			{
				ExecuteScript(String.Format("create operator {0}(const X : Integer) : Integer begin result := 1; end;", op));

				plan.Execute(null);
				string fromTheRecompilation = Script(type);

				// The same statement run straight off, so the two scripts differ in nothing but how the type was built.
				ExecuteScript(String.Format("drop type {0};", type));
				ExecuteScript(statement);

				Assert.That(fromTheRecompilation, Is.EqualTo(Script(type)));
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}
		}

		/// <summary>
		/// A held <c>create type ... like</c> plan builds the new type out of the liked type as it stands when the plan runs,
		/// not as it stood when the plan was prepared.
		/// </summary>
		/// <remarks>
		/// A like clause copies what the liked type has - its representations, its default, its constraints, its specials, and
		/// for a class type the conveyor its parents supply - and the compiler used to write those copies into the statement it
		/// was compiling, each behind a guard asking whether the statement already had one of that name. So a second
		/// compilation found the first one's copies and skipped rebuilding them, and built the new type out of the liked type
		/// as it had been at the first compilation, with no error to say so. A constraint is the arm whose before and after are
		/// legible in one script; every other arm is the same change, and the case above fails loudly if a second generated
		/// representation ever appears again.
		/// </remarks>
		[Test]
		public void TestAHeldCreateTypePlanCopiesTheLikedTypeAsItStandsNow()
		{
			string parent = Unique("HPLikeParent"), child = Unique("HPLikeChild");
			ExecuteScript(String.Format("create type {0} like String {{ constraint Len Length(value) <= 5 }};", parent));

			IServerStatementPlan plan = Process.PrepareStatement(String.Format("create type {0} like {1};", child, parent), null);
			try
			{
				plan.Execute(null);
				string first = Script(child);
				Assert.That(first, Does.Contain("<= 5"), first);

				// The liked type's constraint is rewritten, and the type the plan made is taken away, between the two executions.
				ExecuteScript(String.Format("alter type {0} {{ alter constraint Len Length(value) <= 3 }};", parent));
				ExecuteScript(String.Format("drop type {0};", child));

				plan.Execute(null);

				string second = Script(child);
				Assert.That(second, Does.Contain("<= 3"), second);
				Assert.That(second, Does.Not.Contain("<= 5"), second);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}
		}

		/// <summary>The D4 that creates the named object of this process's current library, as the catalog emits it.</summary>
		private string Script(string objectName)
		{
			return (string)Process.Evaluate(String.Format("Script(Name(LibraryName() + '.{0}'))", objectName), null).AsNative;
		}

		/// <summary>
		/// The table the expression names is dropped: the held plan reports the compiler's error, where it used to return no
		/// rows and no error - which a caller cannot tell from an empty table.
		/// </summary>
		/// <remarks>
		/// The error is the one preparing the expression again would give, because nothing is swapped in when the recompilation
		/// fails; the plan is left as executable as it was, as a failed statement-plan recompilation leaves it.
		/// </remarks>
		[Test]
		public void TestDroppedTableRefusesAHeldPlansCursor()
		{
			string table = Unique("HPDropTable");
			ExecuteScript(String.Format(@"
				create table {0} {{ ID : Integer, N : String, key {{ ID }} }};
				insert table {{ row {{ 1 ID, 'a' N }} }} into {0};
			", table));

			IServerExpressionPlan plan = Process.PrepareExpression(String.Format("select {0}", table), null);
			try
			{
				Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(1));

				ExecuteScript(String.Format("delete {0}; drop table {0};", table));

				Exception caught = Assert.Catch(() => plan.Open(null));
				Assert.That(FindError(caught, (int)CompilerException.Codes.UnknownIdentifier), Is.Not.Null, caught.ToString());
			}
			finally
			{
				Process.UnprepareExpression(plan);
			}
		}

		/// <summary>
		/// The one case where recompiling would change what the caller was told: a view dropped and created again with an extra
		/// column. The plan is refused with error 106214 and left exactly as it was.
		/// </summary>
		[Test]
		public void TestRecreatedViewWithAnExtraColumnRefusesAHeldPlan()
		{
			string table = Unique("HPViewTable"), view = Unique("HPView");
			ExecuteScript(String.Format(@"
				create table {0} {{ ID : Integer, N : String, key {{ ID }} }};
				insert table {{ row {{ 1 ID, 'a' N }} }} into {0};
				create view {1} {0};
			", table, view));

			IServerExpressionPlan plan = Process.PrepareExpression(String.Format("select {0}", view), null);
			try
			{
				Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(1));
				string dataType = plan.DataType.Name;

				ExecuteScript(String.Format("drop view {1}; create view {1} {0} add {{ 7 Z }};", table, view));

				Exception caught = Assert.Catch(() => plan.Open(null));
				Assert.That(FindError(caught, (int)ServerException.Codes.RecompiledPlanResultChanged), Is.Not.Null, caught.ToString());
				// Refused rather than half-applied: the plan still reports the shape the caller was given.
				Assert.That(plan.DataType.Name, Is.EqualTo(dataType));
			}
			finally
			{
				Process.UnprepareExpression(plan);
			}
		}

		/// <summary>
		/// A plan the server's shared memo of compiled plans never admitted must not be recompiled on every use. Nothing else
		/// here would catch a regression of the stamping in <c>ServerProcess.CompileExpression</c>, and the cost of that
		/// regression is every expression batch of every script compiled twice - a batch plan is never offered to the memo
		/// either.
		/// </summary>
		/// <remarks>
		/// The plan's own <c>Plan</c> is the instrument: a recompilation swaps a new one in and disposes the one it displaced,
		/// so the reference staying put is what says no recompilation happened. On a session with the plan cache off, which is
		/// one of the ways a plan goes unadmitted (<c>ServerSession.AddCachedPlan</c> names them).
		/// </remarks>
		[Test]
		public void TestAnUnadmittedPlanIsNotRecompiledWithoutACatalogChange()
		{
			string table = Unique("HPNoCacheTable");
			ExecuteScript(String.Format(@"
				create table {0} {{ ID : Integer, N : String, key {{ ID }} }};
				insert table {{ row {{ 1 ID, 'a' N }} }} into {0};
			", table));

			IServerSession session = Instance.Server.Connect(new SessionInfo("Admin", "") { UsePlanCache = false });
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerExpressionPlan plan = process.PrepareExpression(String.Format("select {0}", table), null);
					try
					{
						Assert.That(((ServerPlan)plan).Header, Is.Null, "the plan cache admitted this plan, so the case exercises nothing");
						Plan compilation = ((ServerPlan)plan).Plan;

						Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(1));
						Assert.That(HeldPlan.FirstID(plan), Is.EqualTo(1));

						Assert.That(
							((ServerPlan)plan).Plan,
							Is.SameAs(compilation),
							"a plan the cache never admitted was recompiled with no catalog change, so it carries no timestamp of its own");
					}
					finally
					{
						process.UnprepareExpression(plan);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				Instance.Server.Disconnect(session);
			}
		}
	}

	/// <summary>
	/// The same staleness through the shipped client stack, which is what a program connecting over the network holds: a
	/// <c>LocalServer</c> over a <c>RemoteServer</c> over the engine.
	/// </summary>
	/// <remarks>
	/// One case, because one is what proves the remote route is covered: <c>LocalExpressionPlan.Open</c> passes straight
	/// through <c>RemoteServerExpressionPlan.Open</c> to the engine's <c>ServerExpressionPlan.Open</c>, so the fix is reached
	/// from here and the client's own staleness mechanism (<c>LocalPlan.IsSchemaCurrent</c>, which covers the three row
	/// proposals) has nothing to do with it. Asked of both stacks and asserted to agree, as the sibling fixtures on this stack
	/// do - there is no reference runtime to transcribe an expected value from - with the value named as well, so that both
	/// stacks being wrong the same way could not pass.
	/// </remarks>
	[TestFixture]
	public class HeldPlanStalenessClientTest : ClientStackTestFixture
	{
		[Test]
		public void TestCreatedSortReachesAHeldPlansCursorOnBothStacks()
		{
			ExecuteScript(@"
				create type HPCSortType like String;
				create table HPCSortTable { ID : Integer, N : HPCSortType, key { ID } };
				insert table { row { 1 ID, 'a' N }, row { 2 ID, 'b' N }, row { 3 ID, 'c' N } } into HPCSortTable;
			");

			const string Expression = "select HPCSortTable order by { N }";
			IServerExpressionPlan clientPlan = ClientProcess.PrepareExpression(Expression, null);
			try
			{
				IServerExpressionPlan enginePlan = EngineProcess.PrepareExpression(Expression, null);
				try
				{
					Assert.That(HeldPlan.FirstID(clientPlan), Is.EqualTo(1));
					Assert.That(HeldPlan.FirstID(enginePlan), Is.EqualTo(1));

					// The sort compares the other way round, so the first row by N becomes the last.
					ExecuteScript("create sort HPCSortType using CompareText(right.value, left.value);");

					int fromClient = HeldPlan.FirstID(clientPlan), fromEngine = HeldPlan.FirstID(enginePlan);
					Assert.That(fromClient, Is.EqualTo(fromEngine), "The client stack and the engine must answer a held plan the same way.");
					Assert.That(fromClient, Is.EqualTo(3), "a held plan still orders by the sort the type had when it was prepared");
				}
				finally
				{
					EngineProcess.UnprepareExpression(enginePlan);
				}
			}
			finally
			{
				ClientProcess.UnprepareExpression(clientPlan);
			}
		}
	}
}
