/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// DropLibrary refuses inside a transaction the session opened itself (113251), in the shape only a client can make: a
	/// transaction opened by a top-level <c>BeginTransaction()</c> that spans the session's later calls.
	/// </summary>
	/// <remarks>
	/// Why this is C# and not a D4 coverage script: a transaction outlives the call that opened it only when implicit transactions
	/// are off - with them on, the engine commits back down to the depth the statement started at, so a standalone
	/// <c>BeginTransaction()</c> ends with its own statement - and switching them off takes a *top-level* transactional call on the
	/// process, which the coverage harness never gives a script: it runs every script as a nested ExecuteScript inside one
	/// statement of its own. The block-scoped explicit transaction, opened with BeginTransaction() inside a begin...end, is a
	/// script's to cover and lives in LibraryAdministration.d4's error section, together with the displacement of 113104 and
	/// 113196 and the drop that runs once the transaction is rolled back; so does the positive half, every other DropLibrary in
	/// the library scripts, which runs inside the harness's implicit transaction and must keep working.
	///
	/// The case gets a session and process of its own rather than this fixture's, because it leaves implicit transactions
	/// switched off and opens a transaction on whatever process it runs on.
	/// </remarks>
	[TestFixture]
	public class LibraryDropTransactionTest : InProcessTestFixture
	{
		private const string LibraryName = "DropInSessionTransaction";

		[Test]
		public void DropIsRefusedInATransactionThatSpansTheSessionsCalls()
		{
			Instance.ExecuteScript
			(
				String.Format
				(
					"CreateLibrary(LibraryDescriptor('{0}', VersionNumber(1, 0, 0), \"\", list(FileReference){{}}, list(LibraryReference){{}}));",
					LibraryName
				)
			);

			IServerSession session = Instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					// Each statement is a top-level transactional call of its own. With implicit transactions off, the transaction the
					// second statement opens is nobody's to end but the session's, so it is still open for the drop to be refused in.
					process.ExecuteScript("SetUseImplicitTransactions(false);");
					process.ExecuteScript("BeginTransaction();");
					Assert.That(process.TransactionCount, Is.EqualTo(1), "The premise of this case: the transaction opened by its own statement spans the calls after it.");

					Exception exception = Assert.Catch(() => process.ExecuteScript(String.Format("DropLibrary('{0}');", LibraryName)));
					DataphorException error = FindError(exception, (int)Schema.SchemaException.Codes.CannotDropLibraryInExplicitTransaction);
					Assert.That(error, Is.Not.Null, exception.ToString());
					Assert.That(error.Message, Does.Contain(LibraryName));

					// The refusal is raised before anything is removed, and the drop runs once the transaction is gone - with
					// implicit transactions still off, so this is also the no-transaction-at-all shape.
					process.RollbackTransaction();
					Assert.That(LibraryExists(), Is.True, "The refused drop removed the library from the catalog anyway.");

					process.ExecuteScript(String.Format("DropLibrary('{0}');", LibraryName));
					Assert.That(LibraryExists(), Is.False);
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
		}

		/// <summary>Asked on a process of its own, so that the answer does not depend on the state of the process under test.</summary>
		private bool LibraryExists()
		{
			return (bool)Instance.Evaluate(String.Format("exists (Libraries where Name = '{0}')", LibraryName));
		}
	}
}
