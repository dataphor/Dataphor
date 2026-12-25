/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What an operator runs, stores, scripts and recompiles once its body has been replaced by <c>alter operator</c> or
	/// <c>alter aggregate operator</c>.
	/// </summary>
	/// <remarks>
	/// The alter used to compile the new body and leave the operator's text alone, so a restart or a change of rights brought the
	/// old body back. A comment in the new body shows that the author's text was kept, because nothing emitted from a compiled body
	/// can contain one. The restarts have a server of their own.
	/// </remarks>
	[TestFixture]
	public class AlteredOperatorTest : InProcessTestFixture
	{
		private const string CreateAggregate =
			"create aggregate operator {0}(AValue : Integer) : Integer\r\n" +
			"initialization\r\n" +
			"begin\r\n" +
			"\tresult := 0;\r\n" +
			"end\r\n" +
			"aggregation\r\n" +
			"begin\r\n" +
			"\tresult := result + AValue;\r\n" +
			"end\r\n" +
			"finalization\r\n" +
			"begin\r\n" +
			"end;\r\n";

		// The aggregation block also declares a variable in the initialization, which the aggregation block reads: the number of
		// variables an initialization leaves behind is kept with the operator, and it has to be the altered block's.
		private const string AlterAggregate =
			"alter aggregate operator {0}(Integer)\r\n" +
			"\tinitialization begin var LAltered := 100; result := 0; end\r\n" +
			"\taggregation begin /* the altered block */ result := result   +   AValue + LAltered; end;\r\n";

		private const string TwoRows = "{0}(V from table {{ row {{ 3 V }}, row {{ 4 V }} }})";

		[Test]
		public void AnAlteredOperatorKeepsItsNewBodyAcrossARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnAlteredOperatorKeepsItsNewBodyAcrossARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript("create operator AlteredThenLoaded() : Integer begin result := 1; end;", new Debug.DebugLocator("doc:General:Creates", 1, 1));
				instance.ExecuteScript("alter operator AlteredThenLoaded() begin /* the altered body */ result := 1   +   1; end;", new Debug.DebugLocator("doc:General:Alters", 1, 1));

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That(instance.Evaluate("AlteredThenLoaded()"), Is.EqualTo(2));
				string script = (string)instance.Evaluate("Script('AlteredThenLoaded()')");
				Assert.That(script, Does.Contain("/* the altered body */ result := 1   +   1;"));
				Assert.That(script, Does.Not.Contain("result := 1;"));
				Assert.That
				(
					instance.Evaluate("(Operators where OperatorName = 'General.AlteredThenLoaded')[].Locator"),
					Is.EqualTo("operator:General.AlteredThenLoaded()"),
					"the catalog still places the operator in the document that created it"
				);
			}
		}

		[Test]
		public void AnAlteredAggregateOperatorKeepsItsNewBodyAcrossARestart()
		{
			using (TestServerInstance instance = new TestServerInstance(nameof(AnAlteredAggregateOperatorKeepsItsNewBodyAcrossARestart)))
			{
				instance.Server.Start();
				instance.ExecuteScript(String.Format(CreateAggregate, "AggregateThenLoaded"));
				instance.ExecuteScript(String.Format(AlterAggregate, "AggregateThenLoaded"));

				instance.Server.Stop();
				instance.Server.Start();

				Assert.That(instance.Evaluate(String.Format(TwoRows, "AggregateThenLoaded")), Is.EqualTo(207));
				string script = (string)instance.Evaluate("Script('AggregateThenLoaded(Integer)')");
				Assert.That(script, Does.Contain("/* the altered block */ result := result   +   AValue + LAltered;"));
				Assert.That(script, Does.Not.Contain("result := result + AValue;"));
			}
		}

		/// <summary>A change to the owner's rights has the next call compile the operator again, from the text it keeps.</summary>
		[Test]
		public void AnAlteredBodyIsTheOneCompiledAgainAfterARightsChange()
		{
			ExecuteScript("create operator AlteredThenRecompiled() : Integer begin result := 1; end;");
			ExecuteScript("alter operator AlteredThenRecompiled() begin result := 2; end;");
			ExecuteScript(String.Format(CreateAggregate, "AggregateThenRecompiled"));
			ExecuteScript(String.Format(AlterAggregate, "AggregateThenRecompiled"));
			Assert.That(Evaluate("AlteredThenRecompiled()"), Is.EqualTo(2), "before the change");
			Assert.That(Evaluate(String.Format(TwoRows, "AggregateThenRecompiled")), Is.EqualTo(207), "before the change");

			ExecuteScript("GrantRightToUser('System.CreateTable', 'Admin');");

			// The comment makes these new expressions, so that they are compiled now instead of being answered by a cached plan.
			Assert.That(Evaluate("/* after */ AlteredThenRecompiled()"), Is.EqualTo(2), "after the change");
			Assert.That(Evaluate("/* after */ " + String.Format(TwoRows, "AggregateThenRecompiled")), Is.EqualTo(207), "after the change");
		}

		[Test]
		public void AnAlteredBodyCanReadATable()
		{
			ExecuteScript
			(
				"create table AlteredReads { ID : Integer, key { ID } };\r\n" +
				"insert table { row { 1 ID }, row { 2 ID } } into AlteredReads;\r\n" +
				"create operator AlteredToRead() : Integer begin result := 0; end;\r\n"
			);
			ExecuteScript("alter operator AlteredToRead() begin result := Count(AlteredReads); end;");
			ExecuteScript(String.Format(CreateAggregate, "AggregateAlteredToRead"));
			ExecuteScript("alter aggregate operator AggregateAlteredToRead(Integer) finalization begin result := result + Count(AlteredReads); end;");

			Assert.That(Evaluate("AlteredToRead()"), Is.EqualTo(2));
			Assert.That(Evaluate(String.Format(TwoRows, "AggregateAlteredToRead")), Is.EqualTo(9));
		}

		/// <summary>A parameter a body does not assign to is passed by reference, so the altered body has to end that.</summary>
		[Test]
		public void AnAlteredBodyCanAssignToAParameterTheOldBodyDidNot()
		{
			ExecuteScript("create operator AlteredAssigns(AValue : Integer) : Integer begin result := AValue; end;");
			ExecuteScript("alter operator AlteredAssigns(Integer) begin AValue := AValue + 5; result := AValue; end;");
			ExecuteScript
			(
				"create operator CallsAlteredAssigns() : String\r\n" +
				"begin\r\n" +
				"\tvar LValue := 1;\r\n" +
				"\tresult := AlteredAssigns(LValue).ToString() + ' and ' + LValue.ToString();\r\n" +
				"end;\r\n"
			);

			Assert.That(Evaluate("CallsAlteredAssigns()"), Is.EqualTo("6 and 1"));
		}

		/// <summary>Caught by the program, so that no rollback is what puts the operator back.</summary>
		[TestCase("AlteredBadly()", "AlteredBadly()", "alter operator AlteredBadly() begin result := NoSuchOperator(1); end alter tags { create Test.Altered = \"true\" }")]
		[TestCase("AggregateAlteredBadly(Integer)", "AggregateAlteredBadly(V from table { row { 3 V }, row { 4 V } })", "alter aggregate operator AggregateAlteredBadly(Integer) aggregation begin result := NoSuchOperator(1); end alter tags { create Test.Altered = \"true\" }")]
		public void AnAlterThatDoesNotCompileLeavesTheOperatorAsItWas(string specifier, string call, string alter)
		{
			ExecuteScript(specifier.StartsWith("Aggregate") ? String.Format(CreateAggregate, "AggregateAlteredBadly") : "create operator AlteredBadly() : Integer begin result := 7; end;");
			string before = (string)Evaluate(String.Format("Script('{0}')", specifier));

			Exception caught = Assert.Catch(() => ExecuteScript(alter + ";"));
			CompilerException error = (CompilerException)FindError(caught, (int)CompilerException.Codes.OperatorNotFound);
			Assert.That(error, Is.Not.Null, caught.ToString());
			Assert.That(error.Context, Does.Contain("NoSuchOperator(1)"), "the text that does not compile is in neither the operator nor the error");

			ExecuteScript(String.Format("begin try Execute('{0}'); except end; end;", alter));
			Assert.That(Evaluate(String.Format("Script('{0}')", specifier)), Is.EqualTo(before));
			Assert.That(Evaluate(call), Is.EqualTo(7));
		}

		[Test]
		public void AD4BodyReplacesAHostClass()
		{
			ExecuteScript("create operator AlteredHost(const ALeft : Integer, const ARight : Integer) : Integer class \"System.IntegerAdditionNode\";");
			ExecuteScript("alter operator AlteredHost(Integer, Integer) begin /* the altered body */ result := ALeft - ARight; end;");
			ExecuteScript
			(
				"create aggregate operator AggregateAlteredHost(AValue : Integer) : Integer\r\n" +
				"\tinitialization class \"System.CountInitializationNode\"\r\n" +
				"\taggregation class \"System.ObjectCountAggregationNode\"\r\n" +
				"\tfinalization class \"System.EmptyFinalizationNode\";\r\n"
			);
			ExecuteScript("alter aggregate operator AggregateAlteredHost(Integer) aggregation begin /* the altered block */ result := result + 10; end;");

			Assert.That(Evaluate("AlteredHost(5, 3)"), Is.EqualTo(2));
			Assert.That(Evaluate("Script('AlteredHost(Integer, Integer)')"), Does.Contain("/* the altered body */"));
			Assert.That(Evaluate(String.Format(TwoRows, "AggregateAlteredHost")), Is.EqualTo(20));
			string script = (string)Evaluate("Script('AggregateAlteredHost(Integer)')");
			Assert.That(script, Does.Contain("/* the altered block */"));
			Assert.That(script, Does.Contain("System.CountInitializationNode"));
			Assert.That(script, Does.Contain("System.EmptyFinalizationNode"));
		}

		/// <summary>A recompile checks no rights, so an alter must not share that part of it; and altering is not executing.</summary>
		[Test]
		public void AnAlterChecksTheRightsOfTheUserRunningIt()
		{
			ExecuteScript
			(
				"CreateUser('Changer', 'Changer', '');\r\n" +
				"create table NotForChanger { ID : Integer, key { ID } };\r\n" +
				"create operator AlteredByChanger() : Integer begin result := 1; end;\r\n" +
				String.Format(CreateAggregate, "AggregateAlteredByChanger") +
				"grant { Alter } on AlteredByChanger() to user \"Changer\";\r\n" +
				"grant { Alter } on AggregateAlteredByChanger(Integer) to user \"Changer\";\r\n"
			);

			Exception caught = Assert.Catch(() => ExecuteScript("ExecuteAs('alter operator AlteredByChanger() begin result := Count(NotForChanger); end;', 'Changer', '');"));
			Assert.That(FindError(caught, (int)ServerException.Codes.UnauthorizedRight), Is.Not.Null, caught.ToString());
			ExecuteScript("ExecuteAs('alter aggregate operator AggregateAlteredByChanger(Integer) finalization begin result := result + 1; end;', 'Changer', '');");

			Assert.That(Evaluate("AlteredByChanger()"), Is.EqualTo(1));
			Assert.That(Evaluate(String.Format(TwoRows, "AggregateAlteredByChanger")), Is.EqualTo(8));
		}

		[Test]
		public void AnAlteredHostClassShowsInTheScriptOfAMixedAggregateOperator()
		{
			ExecuteScript
			(
				"create aggregate operator AlteredMixed(AValue : Integer) : Integer\r\n" +
				"initialization class \"System.IntegerInitializationNode\"\r\n" +
				"aggregation begin result := (if IsNil(result) then 1000 else result) + AValue; end\r\n" +
				"finalization class \"System.EmptyFinalizationNode\";\r\n"
			);
			ExecuteScript("alter aggregate operator AlteredMixed(Integer) initialization alter class \"System.CountInitializationNode\";");

			string script = (string)Evaluate("Script('AlteredMixed(Integer)')");
			Assert.That(script, Does.Contain("System.CountInitializationNode"));
			Assert.That(script, Does.Not.Contain("System.IntegerInitializationNode"));
			Assert.That(Evaluate(String.Format(TwoRows, "AlteredMixed")), Is.EqualTo(7));
		}

		/// <summary><c>alter operator</c> is accepted for an aggregate operator too, and means the class of its aggregation block.</summary>
		[Test]
		public void AlterOperatorOnAnAggregateOperatorKeepsTheNewClass()
		{
			ExecuteScript
			(
				"create aggregate operator AlteredAsOperator(AValue : Integer) : Integer\r\n" +
				"initialization class \"System.CountInitializationNode\"\r\n" +
				"aggregation class \"System.ObjectCountAggregationNode\"\r\n" +
				"finalization begin result := result + 100; end;\r\n"
			);
			ExecuteScript("alter operator AlteredAsOperator(Integer) alter class \"System.IntegerSumAggregationNode\";");

			Assert.That(Evaluate(String.Format(TwoRows, "AlteredAsOperator")), Is.EqualTo(107));
			string script = (string)Evaluate("Script('AlteredAsOperator(Integer)')");
			Assert.That(script, Does.Contain("System.IntegerSumAggregationNode"));
			Assert.That(script, Does.Not.Contain("System.ObjectCountAggregationNode"));
		}

		/// <summary>The second alter also names a host class, which is changed in place and so has an undo of its own to agree with.</summary>
		[Test]
		public void RollingBackAnAlteredAggregateOperatorRestoresItsTextAndItsDependencies()
		{
			ExecuteScript
			(
				"create table ReadBefore { ID : Integer, key { ID } };\r\n" +
				"create table ReadAfter { ID : Integer, key { ID } };\r\n" +
				"create aggregate operator AlteredThenRolledBack(AValue : Integer) : Integer\r\n" +
				"initialization begin result := Count(ReadBefore); end\r\n" +
				"aggregation begin result := result + AValue; end\r\n" +
				"finalization class \"System.EmptyFinalizationNode\";\r\n"
			);
			string before = (string)Evaluate("Script('AlteredThenRolledBack(Integer)')");

			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("alter aggregate operator AlteredThenRolledBack(Integer) finalization alter class \"System.CountInitializationNode\";");
			ExecuteScript("alter aggregate operator AlteredThenRolledBack(Integer) initialization begin result := Count(ReadAfter) + 100; end finalization begin end;");
			Assert.That(Evaluate(String.Format(TwoRows, "AlteredThenRolledBack")), Is.EqualTo(107), "inside the transaction");
			Process.RollbackTransaction();

			Assert.That(Evaluate("Script('AlteredThenRolledBack(Integer)')"), Is.EqualTo(before));
			Assert.That(Evaluate(String.Format(TwoRows, "AlteredThenRolledBack")), Is.EqualTo(7), "after the rollback");
			ExecuteScript("drop table ReadAfter;");
			Exception caught = Assert.Catch(() => ExecuteScript("drop table ReadBefore;"));
			Assert.That(FindError(caught, (int)CompilerException.Codes.ObjectHasDependents), Is.Not.Null, caught.ToString());
		}

		/// <summary>The alter script and the script that created the operator are each long enough that a position in either is not one in the operator's text.</summary>
		[Test]
		public void AnErrorInsideAnAlteredBodyNamesALineOfTheOperatorsOwnText()
		{
			ExecuteScript("\r\n\r\ncreate operator AlteredToFail() : Byte\r\nbegin\r\n\tresult := ToByte(1);\r\nend;");
			ExecuteScript
			(
				"\r\n\r\n\r\n\r\n\r\n\r\nalter operator AlteredToFail()\r\n" +
				"begin\r\n" +
				"\t// The line below fails.\r\n" +
				"\tresult := ToByte(300);\r\n" +
				"end;"
			);

			Exception caught = Assert.Catch(() => Evaluate("AlteredToFail()"));
			RuntimeException error = (RuntimeException)FindError(caught, (int)RuntimeException.Codes.GeneralConstraintViolation);
			Assert.That(error, Is.Not.Null, caught.ToString());
			Assert.That(error.Locator, Is.EqualTo(Debug.DebugLocator.OperatorLocator("General.AlteredToFail()")));
			Assert.That(error.Line, Is.EqualTo(4));
			Assert.That(error.Context, Does.Contain("4: \tresult := ToByte(300);"));
		}

		private object Evaluate(string expression)
		{
			return ((ServerProcess)Process).Evaluate(expression, null).AsNative;
		}
	}
}
