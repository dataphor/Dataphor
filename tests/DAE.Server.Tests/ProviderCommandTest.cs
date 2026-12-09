/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Provider;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The ADO.NET provider's public command surface against a live engine: what a reader, ExecuteNonQuery,
	/// ExecuteScalar, a parameter, a transaction and the data adapter do, and the three defects
	/// bug-provider-command-connection-lifetime fixed.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This provider is reached by Dataphoria's script editor, whose three <em>Export</em> commands run the user's
	/// script through a DAEConnection and a DAEDataAdapter, so its behaviour is a shipped feature rather than dead
	/// code. What had never been exercised is the two routes this fixture's last three cases cover - a command made by
	/// <see cref="DAEConnection.CreateCommand"/> rather than by a constructor, and a parameter given a value with no
	/// type - which is why three defects sat in them unseen.
	/// </para>
	/// <para>
	/// An expression that is not a table is deliberately absent: ExecuteReader always opens a cursor over the plan, so
	/// "select 1" and "select Count(T)" come back as a raw InvalidCastException from the engine. That is a separate
	/// defect at a separate site, filed as bug-provider-cannot-run-a-scalar-expression, and this fixture gains a case
	/// for it when that lands.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static
	// state (see the note on TestServerInstance).
	public class ProviderCommandTest : InProcessTestFixture
	{
		/// <summary>Creates a table with an Integer key and a String column, and inserts the given rows into it.</summary>
		/// <remarks>
		/// One table per test, named after it: the fixture's server lives for the whole class, so a catalog object one
		/// case creates is still there for the next one.
		/// </remarks>
		private void CreateProbeTable(string tableName, params (int ID, string Name)[] rows)
		{
			ExecuteScript(String.Format("create table {0} {{ ID : Integer, Name : String, key {{ ID }} }};", tableName));
			foreach ((int id, string name) in rows)
				ExecuteScript(String.Format("insert row {{ {0} ID, '{1}' Name }} into {2};", id, name, tableName));
		}

		/// <summary>A connection on this fixture's own server, session and process - no alias and no network endpoint.</summary>
		private DAEConnection OpenConnection()
		{
			DAEConnection connection = new DAEConnection();
			try
			{
				connection.Open(Server, Session, Process);
				return connection;
			}
			catch
			{
				connection.Dispose();
				throw;
			}
		}

		/// <summary>The rows a reader gives back, each as "ID:Name".</summary>
		private static List<string> ReadProbeRows(DbCommand command)
		{
			List<string> rows = new List<string>();
			using (DbDataReader reader = command.ExecuteReader())
			{
				Assert.That(reader.FieldCount, Is.EqualTo(2), "The reader did not report the table's two columns.");
				while (reader.Read())
					rows.Add(reader["ID"] + ":" + reader["Name"]);
			}
			return rows;
		}

		[Test]
		public void AReaderGivesTheRowsOfASelect()
		{
			CreateProbeTable("ProviderCommandSelect", (1, "One"), (2, "Two"));

			using (DAEConnection connection = OpenConnection())
			{
				using (DbCommand command = new DAECommand("select ProviderCommandSelect", connection))
					Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One", "2:Two" }), "select <table>");

				// A bare table name is a D4 expression in its own right, so CommandType.Text takes one as it stands.
				using (DbCommand command = new DAECommand("ProviderCommandSelect", connection))
					Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One", "2:Two" }), "a bare table name");
			}
		}

		[Test]
		public void TableDirectPrependsSelectToTheCommandText()
		{
			CreateProbeTable("ProviderCommandTableDirect", (1, "One"));

			using (DAEConnection connection = OpenConnection())
			using (DbCommand command = new DAECommand("ProviderCommandTableDirect", connection))
			{
				command.CommandType = CommandType.TableDirect;

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }));
			}
		}

		/// <summary>
		/// ExecuteNonQuery reports 0 rather than the 1 the ADO.NET contract would suggest, the insert having succeeded.
		/// </summary>
		/// <remarks>
		/// Deliberate, and the comment at the return says why: Dataphor does not report how many rows a statement
		/// changed, so there is no number to give and the provider gives none rather than a guess. A case of its own
		/// because a consumer that tests the result against 1 would read a successful insert as a failed one.
		/// </remarks>
		[Test]
		public void ExecuteNonQueryReportsNoRowsForAnInsertThatSucceeded()
		{
			CreateProbeTable("ProviderCommandNonQuery");

			using (DAEConnection connection = OpenConnection())
			{
				using (DbCommand command = new DAECommand("insert row { 1 ID, 'One' Name } into ProviderCommandNonQuery;", connection))
					Assert.That(command.ExecuteNonQuery(), Is.Zero, "Dataphor does not report modified rows, so the provider reports none.");

				using (DbCommand command = new DAECommand("select ProviderCommandNonQuery", connection))
					Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }), "The insert did not reach the table.");
			}
		}

		[Test]
		public void ExecuteScalarGivesTheFirstColumnOfTheFirstRow()
		{
			CreateProbeTable("ProviderCommandScalar", (7, "Seven"));

			using (DAEConnection connection = OpenConnection())
			using (DbCommand command = new DAECommand("select ProviderCommandScalar", connection))
			{
				object value = command.ExecuteScalar();

				Assert.That(value, Is.EqualTo(7), "The scalar is the ID of the one row, the table's first column.");
			}
		}

		[Test]
		public void AParameterDeclaredWithADataphorTypeRestrictsTheQuery()
		{
			CreateProbeTable("ProviderCommandTypedParam", (1, "One"), (2, "Two"));

			using (DAEConnection connection = OpenConnection())
			using (DAECommand command = new DAECommand("select ProviderCommandTypedParam where ID = AID", connection))
			{
				command.DAEParameters.Add("AID", DAEDbType.Integer);
				command.DAEParameters.All[0].Value = 2;

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "2:Two" }));
			}
		}

		[Test]
		public void AParameterFromCreateParameterCarriesItsDbTypeToTheEngine()
		{
			CreateProbeTable("ProviderCommandCreateParam", (1, "One"), (2, "Two"));

			using (DAEConnection connection = OpenConnection())
			using (DbCommand command = new DAECommand("select ProviderCommandCreateParam where ID = AID", connection))
			{
				DbParameter parameter = command.CreateParameter();
				parameter.ParameterName = "AID";
				parameter.DbType = DbType.Int32;
				parameter.Value = 2;
				command.Parameters.Add(parameter);

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "2:Two" }));
			}
		}

		[Test]
		public void ATransactionRolledBackLeavesNoRowBehind()
		{
			CreateProbeTable("ProviderCommandRollback");

			using (DAEConnection connection = OpenConnection())
			{
				using (DbTransaction transaction = connection.BeginTransaction())
				{
					using (DbCommand command = new DAECommand("insert row { 1 ID, 'One' Name } into ProviderCommandRollback;", connection))
					{
						command.Transaction = transaction;
						command.ExecuteNonQuery();
					}
					transaction.Rollback();
				}

				Assert.That(connection.InTransaction, Is.False, "The rollback left the connection's process in a transaction.");
				using (DbCommand command = new DAECommand("select ProviderCommandRollback", connection))
					Assert.That(ReadProbeRows(command), Is.Empty, "The rolled-back insert left its row behind.");
			}
		}

		/// <summary>The path Dataphoria's three script-editor Export commands take.</summary>
		[Test]
		public void TheDataAdapterFillsADataSet()
		{
			CreateProbeTable("ProviderCommandFill", (1, "One"), (2, "Two"));

			using (DAEConnection connection = OpenConnection())
			using (DAEDataAdapter adapter = new DAEDataAdapter("select ProviderCommandFill", connection))
			using (DataSet dataSet = new DataSet())
			{
				int rows = adapter.Fill(dataSet);

				Assert.That(rows, Is.EqualTo(2), "Fill did not report the table's two rows.");
				Assert.That(dataSet.Tables[0].Rows.Count, Is.EqualTo(2));
				Assert.That(dataSet.Tables[0].Rows[0]["Name"], Is.EqualTo("One"));
			}
		}

		/// <summary>
		/// A command outlives a close and reopen of its connection: closing cancels it, which unprepares its plan, and
		/// it prepares a new one the next time it runs.
		/// </summary>
		[Test]
		public void ACommandRunsAgainAfterItsConnectionIsClosedAndReopened()
		{
			CreateProbeTable("ProviderCommandReopen", (1, "One"));

			using (DAEConnection connection = OpenConnection())
			using (DbCommand command = new DAECommand("select ProviderCommandReopen", connection))
			{
				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }), "before the close");

				connection.Close();
				connection.Open(Server, Session, Process);

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }), "after the reopen");
			}
		}

		/// <summary>
		/// CreateCommand gives back a command already associated with the connection, as DbConnection.CreateCommand is
		/// documented to - and with no transaction, which is what SqlConnection does and all this connection can do:
		/// BeginDbTransaction hands out a DAETransaction and keeps no reference to it, so there is no current
		/// transaction to copy.
		/// </summary>
		/// <remarks>
		/// Arm one of bug-provider-command-connection-lifetime. CreateDbCommand returned "new DAECommand()", so the
		/// command had no connection and executing it threw ProviderException 123107, "Connection is required and is
		/// not specified" - which is to say that the provider could not be used through the abstract ADO.NET classes at
		/// all, only through its own constructors.
		/// </remarks>
		[Test]
		public void CreateCommandGivesACommandAttachedToTheConnection()
		{
			CreateProbeTable("ProviderCommandCreateCommand", (1, "One"));

			using (DAEConnection connection = OpenConnection())
			using (DbCommand command = connection.CreateCommand())
			{
				Assert.That(command.Connection, Is.SameAs(connection), "CreateCommand must return a command associated with its connection.");
				Assert.That(command.Transaction, Is.Null, "A new command's transaction is the consumer's to assign.");

				command.CommandText = "select ProviderCommandCreateCommand";

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }));
			}
		}

		private const int DisposedCommandCount = 100;

		/// <summary>Creates and disposes commands on the connection, returning a weak reference to each.</summary>
		/// <remarks>
		/// In a method of its own rather than in the test body so that its frame - and with it every strong reference a
		/// Debug build's locals hold - is gone before the collection runs.
		/// </remarks>
		private static List<WeakReference> CreateAndDisposeCommands(DAEConnection connection)
		{
			List<WeakReference> references = new List<WeakReference>(DisposedCommandCount);
			for (int i = 0; i < DisposedCommandCount; i++)
			{
				DAECommand command = new DAECommand("select ProviderCommandDispose", connection);
				references.Add(new WeakReference(command));
				command.Dispose();
				command = null;
			}
			return references;
		}

		/// <summary>
		/// A disposed command lets go of its connection, so the ordinary ADO.NET shape - a using block around a command
		/// inside a loop over one open connection - does not accumulate commands for the life of the connection.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Arm two of bug-provider-command-connection-lifetime. Attaching a command to a connection subscribes the
		/// command to the connection's BeforeClose, so that closing the connection cancels the command, and nothing
		/// removed that subscription but assigning Connection again - which Dispose did not do. Measured before the
		/// fix: 100 of 100 disposed commands still reachable and 100 subscribers on the event, and a Close() did not
		/// release them either, so a connection closed and reopened cancelled every command ever made on it again.
		/// </para>
		/// <para>
		/// The assertion is reachability rather than the event's subscriber count, which needs reflection into a
		/// private field: holding the commands is the thing that matters, and the count is only how it happens.
		/// Reachability is also what an undisposed command does <em>not</em> give - a command and its connection are a
		/// reference cycle, so one never disposed is held until the connection is, which is the ADO.NET expectation to
		/// dispose and not a defect of this provider.
		/// </para>
		/// </remarks>
		[Test]
		public void DisposingACommandReleasesItFromItsConnection()
		{
			CreateProbeTable("ProviderCommandDispose", (1, "One"));

			using (DAEConnection connection = OpenConnection())
			{
				List<WeakReference> references = CreateAndDisposeCommands(connection);

				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();

				int alive = 0;
				foreach (WeakReference reference in references)
					if (reference.IsAlive)
						alive++;

				Assert.That(alive, Is.Zero, "Disposed commands are still reachable, so the connection is holding them: " + alive + " of " + DisposedCommandCount + ".");

				// The connection is still usable afterwards: unsubscribing the disposed commands took nothing else with it.
				using (DbCommand command = new DAECommand("select ProviderCommandDispose", connection))
					Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "1:One" }));
			}
		}

		/// <summary>
		/// A command lets go of its connection even where cancelling it fails - which is the case, a connection whose
		/// channel has faulted, in which a command left attached would be held for the rest of that connection's life.
		/// </summary>
		[Test]
		public void ACommandReleasesItsConnectionEvenWhereCancelFails()
		{
			using (DAEConnection connection = OpenConnection())
			{
				CancelThrowingCommand command = new CancelThrowingCommand("select ProviderCommandDispose", connection);

				Assert.That(() => command.Dispose(), Throws.InstanceOf<InvalidOperationException>(), "This command's Cancel is the test's own, and throws.");
				Assert.That(command.Connection, Is.Null, "Dispose left the command on its connection, so the connection is still holding it.");
			}
		}

		/// <summary>A command whose Cancel fails, as one unpreparing its plan over a faulted channel does.</summary>
		private class CancelThrowingCommand : DAECommand
		{
			public CancelThrowingCommand(string commandText, DAEConnection connection) : base(commandText, connection) { }

			public override void Cancel()
			{
				throw new InvalidOperationException("Cancel failed.");
			}
		}

		/// <summary>
		/// A parameter given a value and no type is declared to the engine as the Dataphor type of that value, so the
		/// convenience overload every ADO.NET consumer reaches for - Parameters.Add(name, value) - works for a value of
		/// any mapped type and not only for a string.
		/// </summary>
		/// <remarks>
		/// Arm three of bug-provider-command-connection-lifetime. The constructor behind that overload recorded the
		/// name and the value and left DAEDbType at its field initialiser, System.String, so an Integer parameter was
		/// declared as a String and the query failed in the compiler with "Unable to resolve operator reference
		/// iCompare with signature (System.Integer, System.String)" - an error naming operator resolution, with no hint
		/// that the parameter was the cause.
		/// </remarks>
		[Test]
		public void AParameterGivenAValueAndNoTypeIsSentAsTheTypeOfThatValue()
		{
			CreateProbeTable("ProviderCommandInferredParam", (1, "One"), (2, "Two"));

			using (DAEConnection connection = OpenConnection())
			using (DAECommand command = new DAECommand("select ProviderCommandInferredParam where ID = AID", connection))
			{
				command.DAEParameters.Add("AID", 2);

				Assert.That(ReadProbeRows(command), Is.EquivalentTo(new[] { "2:Two" }));
				Assert.That(command.DAEParameters.All[0].DAEDbType, Is.EqualTo(DAEDbType.Integer), "An Int32 value did not make an Integer parameter.");
			}
		}

		/// <summary>
		/// Which Dataphor type each CLR type a value can arrive as is inferred to, and the DbType the inference leaves
		/// in step with it.
		/// </summary>
		/// <remarks>
		/// The pairs are DAEDataReader.GetNativeType's, read the other way round, so that a value this provider hands
		/// back round-trips as a parameter of the same type. Money has no CLR type of its own - GetNativeType collapses
		/// Money and Decimal onto decimal - so a decimal infers Decimal. A null value and a type that is not in the map
		/// keep the String default rather than being guessed at.
		/// </remarks>
		[Test]
		public void TheInferredDataphorTypeOfEachValueType()
		{
			Assert.Multiple
			(
				() =>
				{
					Assert.That(new DAEParameter("A", true).DAEDbType, Is.EqualTo(DAEDbType.Boolean), "bool");
					Assert.That(new DAEParameter("A", (byte)1).DAEDbType, Is.EqualTo(DAEDbType.Byte), "byte");
					Assert.That(new DAEParameter("A", (short)1).DAEDbType, Is.EqualTo(DAEDbType.Short), "short");
					Assert.That(new DAEParameter("A", 1).DAEDbType, Is.EqualTo(DAEDbType.Integer), "int");
					Assert.That(new DAEParameter("A", 1L).DAEDbType, Is.EqualTo(DAEDbType.Long), "long");
					Assert.That(new DAEParameter("A", 1m).DAEDbType, Is.EqualTo(DAEDbType.Decimal), "decimal");
					Assert.That(new DAEParameter("A", "one").DAEDbType, Is.EqualTo(DAEDbType.String), "string");
					Assert.That(new DAEParameter("A", DateTime.Now).DAEDbType, Is.EqualTo(DAEDbType.DateTime), "DateTime");
					Assert.That(new DAEParameter("A", TimeSpan.Zero).DAEDbType, Is.EqualTo(DAEDbType.TimeSpan), "TimeSpan");
					Assert.That(new DAEParameter("A", Guid.NewGuid()).DAEDbType, Is.EqualTo(DAEDbType.GUID), "Guid");
					Assert.That(new DAEParameter("A", new byte[] { 1 }).DAEDbType, Is.EqualTo(DAEDbType.Raw), "byte[]");

					Assert.That(new DAEParameter("A", (object)null).DAEDbType, Is.EqualTo(DAEDbType.String), "a null value keeps the default");
					Assert.That(new DAEParameter("A", 1.0d).DAEDbType, Is.EqualTo(DAEDbType.String), "an unmapped type keeps the default");

					// The inference assigns through the DAEDbType property, so the DbType the ADO.NET side reports follows it.
					Assert.That(new DAEParameter("A", 1).DbType, Is.EqualTo(DbType.Int32), "int DbType");
					Assert.That(new DAEParameter("A", new byte[] { 1 }).DbType, Is.EqualTo(DbType.Binary), "byte[] DbType");
				}
			);
		}
	}
}
