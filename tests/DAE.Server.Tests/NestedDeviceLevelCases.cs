/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What rolling back a transaction inside another one owes a table on a SQL device: everything done in the inner one is undone
	/// in the database, and everything done in the outer one is still there. One body for both live device fixtures, because the
	/// answer must not depend on the database.
	/// </summary>
	internal static class NestedDeviceLevelCases
	{
		// Lower case, because PostgreSQL folds an unquoted name to it
		private const string LevelTable = "nestedleveltest";
		private const string RecreatedTable = "nestedlevelrecreatedtest";

		/// <summary>A write the engine never sees as a row operation, so only the database can undo it.</summary>
		public static void AnInnerRollbackUndoesADirectWriteAndKeepsTheOuterRow(TestServerInstance instance, string libraryName, string deviceName)
		{
			WithTables
			(
				instance,
				libraryName,
				deviceName,
				process =>
				{
					process.BeginTransaction(IsolationLevel.CursorStability);
					process.ExecuteScript(InsertInto(libraryName, LevelTable, 1));

					process.BeginTransaction(IsolationLevel.CursorStability);
					process.ExecuteScript
					(
						String.Format
						(
							"SQLDevice.SQLExecute('{0}.{1}', 'insert into \"{2}\" (\"ID\") values (2)');",
							libraryName,
							deviceName,
							LevelTable
						)
					);
					process.RollbackTransaction();

					process.CommitTransaction();
				},
				() =>
				{
					Assert.That(Count(instance, libraryName, LevelTable, "ID = 2"), Is.EqualTo(0), "the write made in the transaction that was rolled back is in the table.");
					Assert.That(Count(instance, libraryName, LevelTable, "ID = 1"), Is.EqualTo(1), "the row the outer transaction wrote and committed is not in the table.");
				}
			);
		}

		/// <summary>
		/// A table dropped and created again in a transaction that is rolled back is the table it was, rows included, and the undo of its
		/// definition does not cost an outer transaction its work.
		/// </summary>
		/// <remarks>
		/// The catalog undoes a definition change by sending the device the opposite statement. Sent after the database had restored the
		/// table, the drop that undid the create took the restored rows with it; and on SQL Server a create table for a table already
		/// there failed and took the outer transaction's row, with nothing but a log entry to say so.
		/// </remarks>
		public static void ARolledBackDropIsGivenBackWithItsRows(TestServerInstance instance, string libraryName, string deviceName, bool insideAnother)
		{
			WithTables
			(
				instance,
				libraryName,
				deviceName,
				process =>
				{
					if (insideAnother)
					{
						process.BeginTransaction(IsolationLevel.CursorStability);
						process.ExecuteScript(InsertInto(libraryName, LevelTable, 1));
					}

					process.BeginTransaction(IsolationLevel.CursorStability);
					process.ExecuteScript(String.Format("SetLibrary('{0}'); drop table {1};", libraryName, RecreatedTable));
					process.ExecuteScript(CreateTable(libraryName, deviceName, RecreatedTable));
					process.RollbackTransaction();

					if (insideAnother)
						process.CommitTransaction();
				},
				() =>
				{
					Assert.That(Count(instance, libraryName, RecreatedTable, "true"), Is.EqualTo(2), "the table did not come back with the two rows it held before the transaction that dropped it.");
					if (insideAnother)
						Assert.That(Count(instance, libraryName, LevelTable, "ID = 1"), Is.EqualTo(1), "the row the outer transaction wrote and committed is not in the table.");
				}
			);
		}

		/// <summary>
		/// A cursor opened in the outer transaction reads on after a transaction inside it has ended, however it ended. The cursor is read
		/// inside the inner one too, and most of its rows are ones only this process can see.
		/// </summary>
		/// <remarks>
		/// The device reads ten rows of a cursor at a time (SQLDeviceCursor.DefaultBufferSize), and only the read that fetches the next
		/// ten leaves the cursor holding the connection when the inner transaction ends. So there are forty rows, and tens are committed
		/// and rolled back in turn, which puts such a read before an end of each kind. A static cursor would not do: the device reads all
		/// of it the first time another statement needs the connection.
		/// </remarks>
		public static void AnOuterCursorReadsOnAfterAnInnerTransactionEnds(TestServerInstance instance, string libraryName, string deviceName)
		{
			WithTables
			(
				instance,
				libraryName,
				deviceName,
				process => process.ExecuteScript
				(
					String.Format
					(
						@"begin
							for var newID := 3 to 40 do
								insert table {{ row {{ newID ID }} }} into {0}.{1};
							var visited := 0;
							var rows := cursor({0}.{1} order by {{ ID }} type dynamic);
							try
								var found := rows.Next();
								while found do
								begin
									visited := visited + 1;
									var visitedID := rows.Select().ID;
									BeginTransaction();
									insert table {{ row {{ visitedID ID }} }} into {0}.{2};
									found := rows.Next();
									if (visitedID div 10) mod 2 = 0 then
										CommitTransaction()
									else
										RollbackTransaction();
								end;
							finally
								rows.Close();
							end;
							if visited <> 40 then
								raise Error('the cursor visited ' + ToString(visited) + ' of 40 rows.');
						end;",
						libraryName,
						RecreatedTable,
						LevelTable
					)
				),
				() =>
				{
					Assert.That(Count(instance, libraryName, LevelTable, "(ID div 10) mod 2 = 0"), Is.EqualTo(20), "a row written in a transaction that was committed is not in the table.");
					Assert.That(Count(instance, libraryName, LevelTable, "(ID div 10) mod 2 = 1"), Is.EqualTo(0), "a row written in a transaction that was rolled back is in the table.");
				}
			);
		}

		private static void WithTables(TestServerInstance instance, string libraryName, string deviceName, Action<IServerProcess> body, Action assertions)
		{
			instance.ExecuteScript(CreateTable(libraryName, deviceName, LevelTable));
			instance.ExecuteScript(CreateTable(libraryName, deviceName, RecreatedTable));
			try
			{
				instance.ExecuteScript(InsertInto(libraryName, RecreatedTable, 1) + InsertInto(libraryName, RecreatedTable, 2));
				OnAProcess(instance, body);
				assertions();
			}
			finally
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}'); drop table {1}; drop table {2};", libraryName, LevelTable, RecreatedTable));
			}
		}

		/// <summary>Runs the body on a process of its own, and ends whatever transactions a failure in it left open.</summary>
		public static void OnAProcess(TestServerInstance instance, Action<IServerProcess> body)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					body(process);
				}
				finally
				{
					while (process.InTransaction)
						process.RollbackTransaction();
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
		}

		private static string CreateTable(string libraryName, string deviceName, string tableName)
		{
			return String.Format("SetLibrary('{0}'); create table {1} in {2} {{ ID : Integer, key {{ ID }} }};", libraryName, tableName, deviceName);
		}

		private static string InsertInto(string libraryName, string tableName, int iD)
		{
			return String.Format("insert table {{ row {{ {2} ID }} }} into {0}.{1};", libraryName, tableName, iD);
		}

		private static object Count(TestServerInstance instance, string libraryName, string tableName, string condition)
		{
			return instance.Evaluate(String.Format("Count({0}.{1} where {2})", libraryName, tableName, condition));
		}
	}
}
