/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A transactional call ends the implicit transaction it began even when the statement switched implicit transactions off,
	/// so <c>SetUseImplicitTransactions(false)</c> does not leave a transaction behind for the session's later work to fall into.
	/// </summary>
	/// <remarks>
	/// The engine used to read the flag at the *end* of the call, so the one statement that switches it off abandoned the
	/// transaction it had itself begun: it stayed open, the program never knew of it, and everything the session wrote from then
	/// on was rolled back when the process was disposed - including work the program had committed in a transaction of its own,
	/// because its commit only collapsed its own level into the abandoned one.
	///
	/// No database server: the defect is in <c>ServerProcess.EndTransactionalCall</c> and a device-backed case would show nothing
	/// the default device does not. The writing process gets a session of its own, because it leaves implicit transactions
	/// switched off, and each statement goes through <c>ExecuteScript</c> separately, which is what makes each a top-level
	/// transactional call - the shape that formed the abandoned transaction.
	/// </remarks>
	[TestFixture]
	public class ImplicitTransactionSwitchTest : InProcessTestFixture
	{
		[Test]
		public void WorkCommittedAfterSwitchingImplicitTransactionsOffSurvivesTheProcess()
		{
			ExecuteScript("create table ImplicitSwitchTarget { ID : Integer, key { ID } };");

			IServerSession session = Instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript("SetUseImplicitTransactions(false);");
					Assert.That(process.TransactionCount, Is.EqualTo(0), "Switching implicit transactions off left its own call's transaction open.");

					// The documented way for a program to manage its own transactions once the implicit ones are off
					process.ExecuteScript("BeginTransaction();");
					process.ExecuteScript("insert row { 1 ID } into ImplicitSwitchTarget;");
					process.ExecuteScript("CommitTransaction();");
					Assert.That(process.TransactionCount, Is.EqualTo(0), "A transaction is open after the program committed the only one it began.");
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				Server.Disconnect(session);
			}

			// Read from this fixture's own process, and deliberately after the writing process and session are gone: a write still
			// sitting in a transaction is rolled back when its process is disposed, so surviving that is what tells a committed
			// write from a captive one - without relying on what one process can see of another's open transaction, which on the
			// default memory device is a known gap of its own.
			Assert.That
			(
				(bool)Process.Evaluate("exists (ImplicitSwitchTarget where ID = 1)", null).AsNative,
				Is.True,
				"The committed insert was discarded when the process that made it was disposed."
			);
		}

		/// <summary>
		/// A single statement that both switches implicit transactions off and opens a transaction of its own has that transaction
		/// committed along with the implicit one it was stacked on, rather than left open for the statements after it.
		/// </summary>
		/// <remarks>
		/// The deliberate consequence of the guard, recorded at the site and in the transactions migration notes: the call commits
		/// every level above the depth it started at, and level 0 - the implicit transaction it began for itself, which it must end -
		/// cannot be ended without ending what stands on top of it. A program that wants a transaction to span its later statements
		/// opens it in a statement of its own, as the case above does. Pinned because it is the only shape whose observable result
		/// the guard changed in a direction an application could mind, and nothing else reaches the loop with two levels to commit.
		/// </remarks>
		[Test]
		public void ATransactionOpenedInTheStatementThatSwitchedImplicitTransactionsOffIsCommittedWithIt()
		{
			ExecuteScript("create table ImplicitSwitchCompoundTarget { ID : Integer, key { ID } };");

			ExecuteScript("begin SetUseImplicitTransactions(false); BeginTransaction(); insert row { 1 ID } into ImplicitSwitchCompoundTarget; end;");

			Assert.That(Process.TransactionCount, Is.EqualTo(0), "The statement's own BeginTransaction() outlived it.");

			// On a process of its own, so that this says committed and not merely visible to the session that wrote it
			Assert.That
			(
				(bool)Instance.Evaluate("exists (ImplicitSwitchCompoundTarget where ID = 1)"),
				Is.True,
				"Ending both levels rolled the insert back instead of committing it."
			);
		}
	}
}
