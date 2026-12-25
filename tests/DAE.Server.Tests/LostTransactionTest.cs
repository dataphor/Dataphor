/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Device.Memory;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a program is told when a back end throws its transaction away and the program handles the error. The failure that lost
	/// the transaction must be reported by whatever comes to end that transaction - the program's own commit, or the end of the
	/// statement - rather than <em>No transaction in progress</em>, or nothing at all with the work gone. And what the program asks
	/// of a device before then is refused with that failure, rather than stored by itself.
	/// </summary>
	/// <remarks>
	/// LossTable is on an in-memory device that reports a lost transaction when a row with a negative ID is inserted, the way a SQL
	/// device reports a deadlock or a dropped connection. Each loss is written two ways: directly in the program's own block, where the
	/// loss is still pending when the handler runs, and through <c>Execute</c>, a call of its own whose end has already rolled every
	/// level back by then.
	/// </remarks>
	[TestFixture]
	public class LostTransactionTest : InProcessTestFixture
	{
		private const int TransactionFailure = (int)DAE.Device.DeviceException.Codes.TransactionFailure;
		private const int NoTransactionActive = (int)ServerException.Codes.NoTransactionActive;

		private const string LoseDirectly = "insert row { -1 ID } into LossTable;";
		private const string LoseInACallOfItsOwn = "Execute('insert row { -1 ID } into LossTable;');";

		[OneTimeSetUp]
		public void SetUpTables()
		{
			Schema.LoadedLibrary system = Instance.Server.Catalog.LoadedLibraries[Engine.SystemLibraryName];
			Schema.RegisteredAssembly assembly = new Schema.RegisteredAssembly(typeof(LosingDevice).Assembly, system);
			Instance.Server.Catalog.ClassLoader.Classes.Add(new Schema.RegisteredClass(LosingDevice.ClassName, system, assembly, typeof(LosingDevice).AssemblyQualifiedName));

			Instance.ExecuteScript(String.Format(@"
				create device LossDevice class ""{0}"";
				create table LossTable in LossDevice {{ ID : Integer, key {{ ID }} }};
				create table OtherTable {{ ID : Integer, key {{ ID }} }};
				create table CheckedTable {{ ID : Integer, key {{ ID }} }};
				create reference CheckedTable_OtherTable CheckedTable {{ ID }} references OtherTable {{ ID }};
			", LosingDevice.ClassName));

			const string UseADevice = "Execute('Count(OtherTable);');";
			foreach ((string table, string lose, string then) in new[] { ("HandledDirectly", LoseDirectly, UseADevice), ("HandledInACall", LoseInACallOfItsOwn, UseADevice), ("BegunAgain", LoseInACallOfItsOwn, "BeginTransaction();") })
				Instance.ExecuteScript(String.Format(@"
					create table {0} {{ ID : Integer, key {{ ID }} }};
					create operator On{0}(const ARow : row {{ ID : Integer }})
					begin
						try {1} except end;
						{2}
					end;
					attach operator On{0} to {0} on after insert tags {{ DAE.IsDeferred = ""true"" }};
				", table, lose, then));
		}

		[SetUp]
		public void ClearTables()
		{
			ExecuteScript("delete LossTable; delete CheckedTable; delete OtherTable;");
		}

		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void ALossHandledInsideTryCommitIsWhatTheStatementReports(string lose)
		{
			AssertReportsTheLoss(() => ExecuteScript("try insert row { 1 ID } into LossTable; try " + lose + " except end; commit;"));
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// Used to succeed, with row 1 gone.
		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void ALossHandledInAPlainStatementFailsTheStatement(string lose)
		{
			AssertReportsTheLoss(() => ExecuteScript("begin insert row { 1 ID } into LossTable; try " + lose + " except end; end;"));
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// The nested call used to forget a loss still pending, and begins an implicit transaction of its own over one already acted on.
		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void ACallAfterTheHandlerDoesNotHideTheLoss(string lose)
		{
			AssertReportsTheLoss(() => ExecuteScript("begin insert row { 1 ID } into LossTable; try " + lose + " except end; Execute('insert row { 2 ID } into OtherTable;'); end;"));
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// The engine makes nested calls of its own to log and to validate a deferred check, so a loss still pending meets them too.
		[TestCase("begin insert row { 1 ID } into OtherTable; try insert row { -1 ID } into LossTable; except end; insert row { 1 ID } into CheckedTable; end;")]
		[TestCase("try insert row { 1 ID } into OtherTable; insert row { 1 ID } into CheckedTable; try insert row { -1 ID } into LossTable; except end; commit;")]
		public void ADeferredCheckAroundTheLossDoesNotHideIt(string statement)
		{
			AssertReportsTheLoss(() => ExecuteScript(statement));
		}

		[Test]
		public void TheFirstFailureIsTheOneReported()
		{
			Exception exception = AssertReportsTheLoss(() => ExecuteScript("begin try insert row { -1 ID } into LossTable; except end; try insert row { -2 ID } into LossTable; except end; end;"));
			Assert.That(exception.ToString(), Does.Contain(LosingDeviceSession.FailureMessage(-1)));
		}

		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void ALossOfTheClientsTransactionIsReportedByTheStatementAndByTheCommit(string lose)
		{
			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("insert row { 1 ID } into LossTable;");

			AssertReportsTheLoss(() => ExecuteScript("try " + lose + " except end;"));
			Assert.That(Process.InTransaction, Is.False);
			AssertReportsTheLoss(() => Process.CommitTransaction());

			// Begun afresh, the client's next transaction has nothing to do with the one that was lost.
			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("insert row { 2 ID } into LossTable;");
			Process.CommitTransaction();
			Assert.That(RowCount("LossTable where ID = 2"), Is.EqualTo(1));
			Assert.That(RowCount("LossTable"), Is.EqualTo(1));
		}

		// The commit runs the deferred handlers, so the loss is met inside it. The client's used to report success where the handler met
		// the loss directly, and "Collection was modified" where it met it in a call, which rolled back the level whose handlers were running.
		[TestCase("HandledDirectly")]
		[TestCase("HandledInACall")]
		public void ALossADeferredHandlerHandlesFailsTheCommit(string table)
		{
			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript(String.Format("insert row {{ 1 ID }} into {0};", table));
			AssertReportsTheLoss(() => Process.CommitTransaction());
			while (Process.InTransaction)
				Process.RollbackTransaction();

			AssertReportsTheLoss(() => ExecuteScript(String.Format("insert row {{ 2 ID }} into {0};", table)));
			Assert.That(RowCount(table), Is.EqualTo(0));
		}

		// With implicit transactions off a program can leave its transaction for a later statement to commit. Both used to succeed
		// in silence, and the commit said that no transaction was in progress.
		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void TheLossOfATransactionLeftOpenIsReportedByItsCommit(string lose)
		{
			ExecuteScript("SetUseImplicitTransactions(false);");
			Action losingStatement = () => ExecuteScript("begin BeginTransaction(); insert row { 1 ID } into LossTable; try " + lose + " except end; end;");
			if (lose == LoseDirectly)
				AssertReportsTheLoss(losingStatement);
			else
				losingStatement();

			Process.Evaluate("1", null);
			AssertReportsTheLoss(() => ExecuteScript("CommitTransaction();"));
			ExecuteScript("SetUseImplicitTransactions(true);");
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// A program that manages its own transactions lost only the one it began, so beginning another is the end of the matter. The
		// handler's call before its rollback and the retry's call after it both meet a loss still pending when it was met directly:
		// neither may roll back what the program is about to end, or has just begun, itself. The handler's call touches no device,
		// because work in the lost transaction is refused.
		[TestCase(LoseDirectly, "Execute('var LX : Integer := 1;'); RollbackTransaction();")]
		[TestCase(LoseInACallOfItsOwn, "")]
		public void AProgramThatRetriesItsOwnTransactionSucceeds(string lose, string rollback)
		{
			ExecuteScript("SetUseImplicitTransactions(false);");
			ExecuteScript
			(
				"begin BeginTransaction(); try insert row { 1 ID } into LossTable; " + lose + " CommitTransaction(); except " + rollback +
				" BeginTransaction(); Execute('insert row { 2 ID } into LossTable;'); CommitTransaction(); end; end;"
			);
			ExecuteScript("SetUseImplicitTransactions(true);");

			Assert.That(RowCount("LossTable where ID = 2"), Is.EqualTo(1));
			Assert.That(RowCount("LossTable"), Is.EqualTo(1));
		}

		// The program's own commit is of the outermost level here, so nothing is left at the end of the statement to show the loss.
		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void TheCommitOfAProgramsOwnLostTransactionReportsTheLoss(string lose)
		{
			ExecuteScript("SetUseImplicitTransactions(false);");
			AssertReportsTheLoss(() => ExecuteScript("begin BeginTransaction(); insert row { 1 ID } into LossTable; try " + lose + " except end; CommitTransaction(); end;"));
			ExecuteScript("while TransactionCount() > 0 do RollbackTransaction();");
			ExecuteScript("SetUseImplicitTransactions(true);");

			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// Row 2 used to be accepted, and after a loss in a call of its own it was stored, by a statement that reported everything rolled
		// back. The error raised after it is what a statement reports if it is accepted.
		[TestCase(LoseDirectly, "insert row { 2 ID } into LossTable;")]
		[TestCase(LoseInACallOfItsOwn, "insert row { 2 ID } into LossTable;")]
		[TestCase(LoseInACallOfItsOwn, "Execute('insert row { 2 ID } into LossTable;');")]
		[TestCase(LoseInACallOfItsOwn, "BeginTransaction(); insert row { 2 ID } into LossTable; CommitTransaction();")]
		[TestCase(LoseInACallOfItsOwn, "var LCount : Integer := Count(LossTable);")]
		public void WorkAfterALossIsRefused(string lose, string work)
		{
			Exception exception = AssertReportsTheLoss(() => ExecuteScript("begin insert row { 1 ID } into LossTable; try " + lose + " except end; " + work + " raise Error('accepted'); end;"));
			Assert.That(exception.ToString(), Does.Contain(LosingDeviceSession.FailureMessage(-1)));
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// With implicit transactions off, where a write needs no transaction to be stored. AProgramThatRetriesItsOwnTransactionSucceeds
		// is the program that does begin another.
		[TestCase(LoseDirectly)]
		[TestCase(LoseInACallOfItsOwn)]
		public void AProgramThatLostItsOwnTransactionMustBeginAnother(string lose)
		{
			ExecuteScript("SetUseImplicitTransactions(false);");
			AssertReportsTheLoss(() => ExecuteScript("begin BeginTransaction(); insert row { 1 ID } into LossTable; try " + lose + " except end; insert row { 2 ID } into LossTable; raise Error('accepted'); end;"));

			// The statement is over, and the loss with it
			ExecuteScript("insert row { 3 ID } into LossTable;");
			ExecuteScript("SetUseImplicitTransactions(true);");

			Assert.That(RowCount("LossTable where ID = 3"), Is.EqualTo(1));
			Assert.That(RowCount("LossTable"), Is.EqualTo(1));
		}

		// The first commit leaves the client its transaction, as a commit that fails in its deferred handlers does. The second used to
		// succeed: the loss was forgotten with the call that had met it.
		[Test]
		public void AClientsLostTransactionCanOnlyBeRolledBack()
		{
			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("insert row { 1 ID } into HandledDirectly;");
			AssertReportsTheLoss(() => Process.CommitTransaction());

			AssertReportsTheLoss(() => Process.CommitTransaction());
			AssertReportsTheLoss(() => ExecuteScript("insert row { 2 ID } into LossTable;"));
			Process.RollbackTransaction();

			Assert.That(Process.InTransaction, Is.False);
			Assert.That(RowCount("HandledDirectly"), Is.EqualTo(0));
			Assert.That(RowCount("LossTable"), Is.EqualTo(0));
		}

		// The statement began with one level open, so the one its handler begins looked like the client's own and was left open.
		[Test]
		public void ATransactionBegunAfterTheClientsWasLostDoesNotOutliveTheStatement()
		{
			Process.BeginTransaction(IsolationLevel.Isolated);
			AssertReportsTheLoss(() => ExecuteScript("begin try " + LoseInACallOfItsOwn + " except end; BeginTransaction(); end;"));
			Assert.That(Process.TransactionCount, Is.EqualTo(0));
		}

		// Left open, it would be what the client's next commit commits, and that would succeed.
		[Test]
		public void ATransactionADeferredHandlerBeginsAfterTheLossDoesNotOutliveTheCommit()
		{
			Process.BeginTransaction(IsolationLevel.Isolated);
			ExecuteScript("insert row { 1 ID } into BegunAgain;");
			AssertReportsTheLoss(() => Process.CommitTransaction());
			Assert.That(Process.TransactionCount, Is.EqualTo(0));
		}

		[Test]
		public void ACommitWithNothingBegunStillSaysSo()
		{
			// After a loss, which is over with the statement that reported it
			AssertReportsTheLoss(() => ExecuteScript("begin try insert row { -1 ID } into LossTable; except end; end;"));
			ExecuteScript("SetUseImplicitTransactions(false);");

			Exception exception = Assert.Catch((Action)(() => ExecuteScript("CommitTransaction();")));
			Assert.That(FindError(exception, NoTransactionActive), Is.Not.Null, exception.ToString());
			Assert.That(FindError(exception, TransactionFailure), Is.Null, exception.ToString());
		}

		// The statement's own implicit transaction, under the one whose rollback failed, used to stay open, and what later statements
		// wrote went into it and was discarded with the process.
		[Test]
		public void AnInnerRollbackThatFailsLeavesNoTransactionOpen()
		{
			((LosingDevice)Instance.Server.Catalog.Objects["LossDevice"]).FailNextRollback = true;
			Exception exception = Assert.Catch((Action)(() => ExecuteScript("begin BeginTransaction(); insert row { 1 ID } into LossTable; raise Error('ended early'); end;")));

			Assert.That(exception.ToString(), Does.Contain(LosingDeviceSession.RollbackFailureMessage));
			Assert.That(Process.TransactionCount, Is.EqualTo(0));
		}

		private static Exception AssertReportsTheLoss(Action call)
		{
			Exception exception = Assert.Catch(call);
			Assert.That(FindError(exception, TransactionFailure), Is.Not.Null, exception.ToString());
			Assert.That(FindError(exception, NoTransactionActive), Is.Null, exception.ToString());
			return exception;
		}

		private int RowCount(string tableExpression)
		{
			return (int)Process.Evaluate(String.Format("Count({0})", tableExpression), null).AsNative;
		}

		/// <summary>A device that reports the loss of its transaction when a row with a negative ID is inserted, and fails a rollback when told to. Its siblings, in TransactionBeginTest and PartialCommitTest, fail a begin and a commit instead.</summary>
		public class LosingDevice : MemoryDevice
		{
			public const string ClassName = "Test.LosingDevice";

			public LosingDevice(int iD, string name) : base(iD, name) {}

			public bool FailNextRollback { get; set; }

			protected override Schema.DeviceSession InternalConnect(ServerProcess serverProcess, Schema.DeviceSessionInfo deviceSessionInfo)
			{
				return new LosingDeviceSession(this, serverProcess, deviceSessionInfo);
			}
		}

		public class LosingDeviceSession : MemoryDeviceSession
		{
			public static string FailureMessage(int iD)
			{
				return String.Format("The test device threw the transaction away over row {0}.", iD);
			}

			public LosingDeviceSession(Schema.Device device, ServerProcess serverProcess, Schema.DeviceSessionInfo deviceSessionInfo) : base(device, serverProcess, deviceSessionInfo) {}

			protected override void InternalInsertRow(Program program, Schema.TableVar table, IRow row, BitArray valueFlags)
			{
				int iD = (int)row["ID"];
				if (iD < 0)
					throw new TransactionLostException(FailureMessage(iD));
				base.InternalInsertRow(program, table, row, valueFlags);
			}

			public const string RollbackFailureMessage = "The test device failed the rollback.";

			protected override void InternalRollbackTransaction()
			{
				base.InternalRollbackTransaction();
				LosingDevice device = (LosingDevice)Device;
				if (device.FailNextRollback)
				{
					device.FailNextRollback = false;
					throw new InvalidOperationException(RollbackFailureMessage);
				}
			}

			protected override bool IsTransactionFailure(Exception exception)
			{
				return exception is TransactionLostException;
			}
		}

		private class TransactionLostException(string message) : Exception(message) {}
	}
}
