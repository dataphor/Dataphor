/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
// Not System.Data itself: its DataView would be ambiguous with the client's, which is this
// fixture's subject. ConnectionState, the one type wanted from it, is named in full below.
using System.Data.Common;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Client.Provider;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The two pieces of the shipped data-access client that nothing else in this suite drives end to end: the editable
	/// result set a form binds to - a <see cref="DataView"/> over a <see cref="DataSession"/> - and opening a connection
	/// through the ADO.NET provider, <see cref="DAEConnection"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the coverage the deleted out-of-process client test project took with it. That project could not run at
	/// all: it registered an instance in the machine's instance list, started a built DAEServer.exe from a hard-coded
	/// path on the default port, and connected through an alias looked up by name in the machine's alias list. Its
	/// cursor cases were rewritten against the converted client protocol assembly by test-client-server-cursors; these
	/// could not be, because DAE.Client and the provider were still unconverted then. ui-client-layering made both
	/// plain net10.0 libraries, which is what lets this project reference them.
	/// </para>
	/// <para>
	/// Neither subject is wire behaviour - <see cref="OutOfProcessProtocolTest"/> and <see cref="CoreWcfProtocolTest"/>
	/// own that - and neither needs a separate process for its own sake; the reason the deleted cases were out of
	/// process was the project they were in. A child server is simply what this project already has for a server the
	/// shipped client stack reaches over a real connection, and reaching it through an alias <em>object</em> costs no
	/// machine state at all: see <see cref="OutOfProcessInstance.NewAlias"/>.
	/// </para>
	/// <para>
	/// One fixture, so that the cases in it start one child server between them rather than one each. The case the deleted
	/// project had that is not here is its attached data view - the same edit, insert and post with a DataSource and a
	/// DBGrid on a shown Windows Forms form, pumping messages between the steps - which needs the Windows control
	/// library and a message loop, and is recorded on ui-controls-port.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: the child server shares no engine state with this process, but the clients these cases build
	// do - each LocalServer starts a client-side engine here, and two engines in one process share whatever engine
	// statics are left (see the note on TestServerInstance). Nothing in this project is parallelizable.
	public class OutOfProcessClientTest
	{
		private const string InstanceName = "OutOfProcessClient";

		/// <summary>One child server for the whole fixture: a start is a server start plus a catalog store creation.</summary>
		private OutOfProcessInstance _instance;

		/// <summary>The session the data-view cases create their tables through and open their views on.</summary>
		private DataSession _session;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instance = new OutOfProcessInstance(InstanceName);
			try
			{
				_session = new DataSession();
				_session.Alias = _instance.NewAlias("DataViewCases");
				_session.Open();
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the child server
				// is already up by here: without this it would be left holding a port and a temporary folder.
				TearDownFixture();
				throw;
			}
		}

		/// <summary>Closes the session and stops the child; runs on the failure path too, for the reason above.</summary>
		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				if (_session != null)
				{
					_session.Dispose();
					_session = null;
				}
			}
			finally
			{
				if (_instance != null)
				{
					_instance.Dispose();
					_instance = null;
				}
			}
		}

		/// <summary>
		/// A table of this fixture's own on the child server: two columns and a key, created through the session.
		/// </summary>
		/// <remarks>
		/// Its own rather than a library's, so that no case depends on which libraries the child happens to register or
		/// on a sample's row count - and the cancel case needs an empty table in any event. One child server serves every
		/// case here and its catalog lives as long as the fixture, so each case names a table of its own.
		/// </remarks>
		private void CreateTable(string tableName)
		{
			_session.Execute("create table " + tableName + " { ID : Integer, Name : String, key { ID } };");
		}

		/// <summary>
		/// The other table the application-transaction cases need: a detail whose own key carries the master's column.
		/// </summary>
		private void CreateDetailTable(string tableName)
		{
			_session.Execute("create table " + tableName + " { Master_ID : Integer, Tag : String, key { Master_ID, Tag } };");
		}

		private void InsertRow(string tableName, int id, string name)
		{
			_session.Execute("insert row { " + id.ToString() + " ID, '" + name + "' Name } into " + tableName + ";");
		}

		/// <summary>The cursor definition a derived browse form opens its view on, over the given table.</summary>
		/// <remarks>
		/// Verbatim from the deleted cases, which is worth one note about what the view does with it: the view parses it
		/// as a cursor definition, keeps the browse order and discards the capabilities and isolation clauses, rebuilding
		/// those from its own properties (DataView.GetSeedExpression and InternalGetExpression).
		/// </remarks>
		private static string BrowseExpression(string tableName)
		{
			return tableName + " rename Main browse by { Main.ID } capabilities { navigable, backwardsnavigable, bookmarkable, searchable, updateable } isolation browse";
		}

		/// <summary>A browse view on the fixture's session, with application transactions off before it is ever opened.</summary>
		/// <remarks>
		/// Built here rather than taken from DataSession.OpenDataView, which opens the view before it returns it: whether
		/// a case posts inside an application transaction is part of its specification - the two paths through
		/// DataView.Post are different, and ApplicationTransactionTest covers the server side of the other one - so the
		/// setting has to be made before the view opens and not left to the constructor's default of true.
		/// </remarks>
		private DataView OpenBrowseView(string tableName)
		{
			DataView view = new DataView();
			try
			{
				view.Session = _session;
				view.Expression = BrowseExpression(tableName);
				view.UseApplicationTransactions = false;
				view.Open();
				return view;
			}
			catch
			{
				view.Dispose();
				throw;
			}
		}

		/// <summary>
		/// A detail view on the fixture's session over the given table, linked to the given master, and left to begin an
		/// application transaction of its own.
		/// </summary>
		/// <remarks>
		/// The last of those is the point of the two cases that use this - the view has to be the one that
		/// <em>begins</em> the transaction rather than one that joins a transaction somebody else began - so it is set
		/// here rather than left to the constructor's default of true, where a reader would have to know the default to
		/// see the case.
		/// </remarks>
		private DataView OpenDetailView(DataSource masterSource, string tableName)
		{
			DataView view = new DataView();
			try
			{
				view.Session = _session;
				view.Expression = tableName + " browse by { Master_ID, Tag } capabilities { navigable, backwardsnavigable, bookmarkable, searchable, updateable } isolation browse";
				view.MasterSource = masterSource;
				view.MasterKeyNames = "ID";
				view.DetailKeyNames = "Master_ID";
				view.UseApplicationTransactions = true;
				view.Open();
				return view;
			}
			catch
			{
				view.Dispose();
				throw;
			}
		}

		/// <summary>
		/// The whole of an editable view's life against a server in another program: it sees the row the session
		/// inserted, an edit to a column reaches the server, an inserted row posts and becomes the current one, and
		/// deleting that row leaves the view on the one that remains.
		/// </summary>
		/// <remarks>
		/// Refresh is what posts the edit: DataSet.Refresh calls EnsureBrowseState first, which posts an outstanding
		/// modification rather than discarding it. The deleted case relied on that and asserted nothing about it; it is
		/// asserted here, because an edit that was silently cancelled instead of posted would have looked the same.
		/// </remarks>
		[Test]
		public void TheViewEditsInsertsPostsAndDeletesAgainstAServerInAnotherProgram()
		{
			const string TableName = "DataViewEditInsertDelete";
			CreateTable(TableName);
			InsertRow(TableName, 1, "Joe");

			using (DataView view = OpenBrowseView(TableName))
			{
				Assert.That(view.IsEmpty(), Is.False, "The view did not see the row the session inserted.");

				view.First();
				view.Edit();
				view["Name"].AsString = "John";
				view.Refresh();

				Assert.That(view.State, Is.EqualTo(DataSetState.Browse), "The refresh left the view in a modification state.");
				Assert.That(view["Name"].AsString, Is.EqualTo("John"), "The edit did not reach the server, or the refresh did not read it back.");

				view.Insert();
				view["ID"].AsInt32 = 2;
				view["Name"].AsString = "Jacob";
				view.Post();

				Assert.That(view.State, Is.EqualTo(DataSetState.Browse), "The post left the view in a modification state.");
				Assert.That(view["ID"].AsInt32, Is.EqualTo(2), "The posted row is not the view's current row.");

				view.Delete();

				Assert.That(view.IsEmpty(), Is.False, "Deleting the inserted row emptied a view that still holds the first row.");
				Assert.That(view["ID"].AsInt32, Is.EqualTo(1), "The view is not on the row that remains.");
			}
		}

		/// <summary>
		/// Deleting the view's last row: the view is not empty afterwards and is on the row before it.
		/// </summary>
		/// <remarks>
		/// The engine-side boundary behaviour this case was really about - a browse cursor that deletes the row it is on
		/// at the end of the set - is covered in process by <see cref="CursorTest.TestDeleteAtEOF"/> and
		/// <see cref="CursorTest.TestDeleteAtBOF"/>, which is the lowest layer that shows it. What this adds is the
		/// view's own state after the delete, which is the part a bound form sees. The case above ends on that same
		/// behaviour - it deletes the last of two rows and lands on the first - so what is distinct here is only how the
		/// view arrived: a navigated browse buffer rather than one a post has just resynchronized. Kept for that, and
		/// because it is one of the deleted project's recorded intents; not because its assertions differ.
		/// </remarks>
		[Test]
		public void DeletingTheViewsLastRowLeavesItOnTheRowBefore()
		{
			const string TableName = "DataViewDeleteAtTheEnd";
			CreateTable(TableName);
			InsertRow(TableName, 1, "Joe");
			InsertRow(TableName, 2, "John");

			using (DataView view = OpenBrowseView(TableName))
			{
				view.Next();

				Assert.That(view["ID"].AsInt32, Is.EqualTo(2), "The view did not move to the last row.");

				view.Delete();

				Assert.That(view.IsEmpty(), Is.False, "Deleting the last row emptied a view that still holds the first one.");
				Assert.That(view["ID"].AsInt32, Is.EqualTo(1), "The view is not on the row before the one it deleted.");
			}
		}

		/// <summary>
		/// Starting an insert on a view over an empty table, filling both columns and cancelling it: the view goes back
		/// to browse and is empty again.
		/// </summary>
		/// <remarks>
		/// An empty set is the interesting one. Insert on an empty view has no row to position against and no bookmark to
		/// return to, and Cancel resynchronizes the cursor from the active row - so the cancel path has nothing to work
		/// from, which is what the deleted case was about.
		/// </remarks>
		[Test]
		public void AnInsertOnAnEmptyViewCanBeCancelled()
		{
			const string TableName = "DataViewCancelOnEmpty";
			CreateTable(TableName);

			using (DataView view = OpenBrowseView(TableName))
			{
				Assert.That(view.IsEmpty(), Is.True, "The table this case creates is empty, and the view over it is not.");

				view.Insert();

				Assert.That(view.State, Is.EqualTo(DataSetState.Insert), "Insert did not put the view into its insert state.");

				view["ID"].AsInt32 = 2;
				view["Name"].AsString = "Jacob";
				view.Cancel();

				Assert.That(view.State, Is.EqualTo(DataSetState.Browse), "Cancel did not return the view to browse.");
				Assert.That(view.IsEmpty(), Is.True, "The cancelled insert left a row behind.");
			}
		}

		/// <summary>A view closed and opened again shows the rows it showed the first time.</summary>
		/// <remarks>
		/// The two openings do not run the same statement. The view keeps the order its cursor reported and writes it into the
		/// next one as a browse by (TableDataSet.ClearOrder, DataView.InternalGetExpression), so the order a cursor reports has
		/// to say whether the rows with no value in its columns are in the list. The last case is the one list they are not
		/// in, read through the copy a static cursor makes.
		/// </remarks>
		[Test]
		public void AViewOpenedAgainShowsTheSameRows()
		{
			_session.Execute("create table ReopenedMaster { ID : Integer, Name : String { nil }, Rank : Integer { nil }, key { ID }, order { Rank } };");
			_session.Execute("create table ReopenedDetail { ID : Integer, Line : Integer, key { ID, Line } };");
			_session.Execute("insert table { row { 1 ID, 'Joe' Name, 1 Rank }, row { 2 ID, nil as String Name, nil as Integer Rank }, row { 3 ID, 'John' Name, 2 Rank } } into ReopenedMaster;");
			_session.Execute("insert row { 1 ID, 1 Line } into ReopenedDetail;");

			Assert.Multiple(() =>
			{
				foreach (var (expression, cursorType, expected) in new[]
				{
					("ReopenedMaster left join ReopenedDetail", CursorType.Dynamic, "1 2 3"),
					("ReopenedMaster left join ReopenedDetail order by { Name }", CursorType.Dynamic, "2 1 3"),
					("ReopenedMaster order by { Rank }", CursorType.Dynamic, "2 1 3"),
					("ReopenedMaster browse by { Name }", CursorType.Static, "1 3")
				})
					using (DataView view = new DataView())
					{
						view.Session = _session;
						view.Expression = expression;
						view.CursorType = cursorType;
						foreach (string opening in new[] { "first", "second" })
						{
							view.Open();
							var rows = new List<string>();
							for (; !view.EOF; view.Next())
								rows.Add(view["ID"].AsInt32.ToString());
							view.Close();
							Assert.That(String.Join(" ", rows), Is.EqualTo(expected), "The " + opening + " opening of " + expression);
						}
					}
			});
		}

		/// <summary>
		/// The ADO.NET provider against the same child server: a connection opens from an alias, a command runs on it,
		/// and ExecuteScalar gives back the engine's own value.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The deleted provider case, minus its connection string. The provider's ConnectionString is not a connection
		/// string in the ADO.NET sense - it is an alias <em>name</em>, which DAEConnection resolves through
		/// <see cref="AliasManager"/> - so there is no form of it that names a host, an instance and a port, and the one
		/// the deleted case used named an instance that exists only on a machine with a 3.1 installation. The alias
		/// constructor is the public way to say where to connect without naming the machine's alias list; see
		/// <see cref="OutOfProcessInstance.NewAlias"/>.
		/// </para>
		/// <para>
		/// The expression stays on built-in operators and types over the system catalog, for the reason ProtocolClient
		/// records: a class alias the client-side engine cannot find sends LocalServer down the library-download path.
		/// The group leaves one Integer column, so that is all that crosses the wire.
		/// </para>
		/// </remarks>
		[Test]
		public void TheProviderOpensAConnectionAndRunsACommandOnIt()
		{
			using (DAEConnection connection = new DAEConnection(_instance.NewAlias("ProviderCase")))
			{
				connection.Open();

				Assert.That(connection.State, Is.EqualTo(System.Data.ConnectionState.Open), "The connection did not report itself open.");

				// CreateCommand rather than a constructor, because that is what an ADO.NET consumer calls; the command
				// arrives already attached to the connection, as DbConnection.CreateCommand is documented to return.
				using (DbCommand command = connection.CreateCommand())
				{
					command.CommandText = "select Libraries group add { Count() LibCount }";

					object count = command.ExecuteScalar();

					Assert.That(count, Is.TypeOf<int>(), "A D4 Integer did not arrive as an Int32. Actual: " + (count == null ? "null" : count.GetType().FullName));
					// The child server registers no libraries of its own, but System is built in and it creates General,
					// so the only safe statement about the count is that the engine answered with one.
					Assert.That((int)count, Is.GreaterThan(0), "The server reported no libraries at all.");
				}
			}
		}

		/// <summary>
		/// A detail view that starts an application transaction of its own can insert a row, and the row arrives with the
		/// master's key already in it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The first of the two faults that stopped Sample.DetailAdd - a derived detail browse whose Add action is a
		/// script calling Insert on the browse's own source - from inserting anything at all. What both faults need is a
		/// view that names a param of its own <em>and</em> is the view that begins the application transaction; every
		/// other view either names none or joins a transaction somebody else began (a derived add form). A detail is the
		/// usual way to get the first, because the master restriction is what puts the params there, so it is what this
		/// case builds - but a root view carrying its own <c>ParamGroups</c> reaches this fault too, which is why the fix
		/// is not conditioned on there being a master.
		/// </para>
		/// <para>
		/// <c>DataView.PrepareApplicationTransactionServer</c> opens a second cursor on the view's own expression, into
		/// which <c>InternalGetExpression</c> has written the master restriction - and it copied the params that
		/// restriction names onto that cursor only when the main cursor was <em>not</em> open, which is the one case they
		/// are not needed. The insert failed with <c>Unknown identifier "AMasterMaster_ID"</c>.
		/// </para>
		/// </remarks>
		[Test]
		public void ADetailViewThatStartsItsOwnApplicationTransactionCanInsert()
		{
			const string MasterTableName = "DataViewATMaster";
			const string DetailTableName = "DataViewATDetail";
			CreateTable(MasterTableName);
			CreateDetailTable(DetailTableName);
			InsertRow(MasterTableName, 1, "Northwind");

			using (DataView master = OpenBrowseView(MasterTableName))
			using (DataSource masterSource = new DataSource())
			{
				masterSource.DataSet = master;

				using (DataView detail = OpenDetailView(masterSource, DetailTableName))
				{
					detail.Insert();

					Assert.That(detail.State, Is.EqualTo(DataSetState.Insert), "Insert did not put the detail view into its insert state.");
					Assert.That(detail["Master_ID"].HasValue(), Is.True, "The new row did not get the master's key from the restriction it is opened under.");
					Assert.That(detail["Master_ID"].AsInt32, Is.EqualTo(1), "The new row carries a master key the master view is not on.");

					detail["Tag"].AsString = "first";
					detail.Post();

					Assert.That(detail.State, Is.EqualTo(DataSetState.Browse), "The post left the detail view in a modification state.");
				}
			}

			// Read back on the session rather than off the view, so that the assertion is about what the application
			// transaction committed and not about what the view still has in its buffer.
			Assert.That
			(
				_session.Evaluate("Count(" + DetailTableName + " where Master_ID = 1 and Tag = 'first')").AsInt32,
				Is.EqualTo(1),
				"The posted detail row is not in the table."
			);
		}

		/// <summary>
		/// The same detail view with nothing in its master: the insert still starts, and the new row simply has no value
		/// for the column the master would have filled.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The second fault, and the empty master is what reaches it. With a master row,
		/// <see cref="TableDataSet.InternalInitializeRow"/> copies the master's key into the new row before it asks the
		/// cursor for defaults, so the restriction's own default has nothing left to fill and never evaluates the param
		/// it compares against. With no master row that copy is skipped, the default runs, and the param is read.
		/// </para>
		/// <para>
		/// The client answers a proposal in its own engine where it can (<c>LocalCursor.Default</c>) - and that program
		/// was started with no params, though the node tree it runs was compiled with one symbol per param. So reading
		/// the param failed with <c>Stack index out of range</c>. Both cases here take that local path (measured with a
		/// throw in the branch); only this one evaluates a param on it.
		/// </para>
		/// <para>
		/// The insert is cancelled rather than posted: with no master there is no value for the key column, so a post
		/// would be rejected by the table's own key and would say nothing about the fault.
		/// </para>
		/// </remarks>
		[Test]
		public void ADetailViewWithAnEmptyMasterCanStartAnInsertInItsOwnApplicationTransaction()
		{
			const string MasterTableName = "DataViewATEmptyMaster";
			const string DetailTableName = "DataViewATEmptyMasterDetail";
			CreateTable(MasterTableName);
			CreateDetailTable(DetailTableName);

			using (DataView master = OpenBrowseView(MasterTableName))
			using (DataSource masterSource = new DataSource())
			{
				Assert.That(master.IsEmpty(), Is.True, "The master table this case creates is empty, and the view over it is not.");

				masterSource.DataSet = master;

				using (DataView detail = OpenDetailView(masterSource, DetailTableName))
				{
					detail.Insert();

					Assert.That(detail.State, Is.EqualTo(DataSetState.Insert), "Insert did not put the detail view into its insert state.");
					Assert.That(detail["Master_ID"].HasValue(), Is.False, "The new row took a master key from a master that has no row.");

					detail.Cancel();

					Assert.That(detail.State, Is.EqualTo(DataSetState.Browse), "Cancel did not return the detail view to browse.");
				}
			}
		}
	}
}
