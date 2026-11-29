/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Client.Controls;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A <see cref="DBGrid"/> bound to a live <see cref="DataView"/> on a form that is actually shown: the grid still
	/// shows the right rows, and still knows which one is current, after an edit, an insert and a delete.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The last of the four cases the deleted client test project took with it. The other three came back as
	/// <c>OutOfProcessClientTest</c> in tests/DAE.Server.Tests, which proves what the <em>view</em> does: an editable view
	/// over a real connection sees an inserted row, carries an edit to the server, posts an insert and lands on the right
	/// row after a delete. What this adds is the piece on top - a control bound to that view, with a message loop - and a
	/// data-bound control that loses its place after a post or a refresh is the class of defect this port risks. So every
	/// assertion here is about what the <em>grid</em> painted, never about the view it is bound to; reading the view after
	/// each step is the case that already exists.
	/// </para>
	/// <para>
	/// Messages are pumped between the steps with <see cref="Application.DoEvents"/>. The grid handles its data link's
	/// notifications synchronously, but it answers them by invalidating a region, so what it displays is only brought up
	/// to date by the WM_PAINT that its invalidation posted - and a case that never lets the queue drain is asking the
	/// control nothing. A posted continuation would need a message loop to run it, which means Application.Run and a case
	/// that hangs rather than fails when a step never completes.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	// Not [Parallelizable]: the server runs in this process, and the shipped client stack starts a LocalServer, which
	// starts a client-side engine of its own - so this fixture runs two engines in one process and they share whatever
	// engine statics are left (see the note on TestServerInstance in tests/DAE.Server.Tests). ClientStackTestFixture
	// records the same reason.
	public class AttachedDataViewTest
	{
		private const string InstanceName = "UIAttachedDataView";

		/// <summary>One server for the fixture: a start is a server start plus a catalog store creation.</summary>
		private HostedInstance _instance;

		/// <summary>The session the case creates its table through and opens its view on.</summary>
		private DataSession _session;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			// What keeps an exception thrown inside this case's paint path a failure rather than a thread-exception dialog
			// is WindowsFormsSetUp, which runs before every fixture of this assembly; it cannot be done here, see there.
			// No listener: the alias below is handed the port outright, and a listener would take the machine-wide
			// listener port, which belongs to this machine's real instances.
			_instance = new HostedInstance(InstanceName, false, 0);
			try
			{
				_session = new DataSession();
				_session.Alias = NewAlias();
				_session.Open();
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server is
				// already up by here: without this it would be left holding a port and a temporary folder.
				TearDownFixture();
				throw;
			}
		}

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

		/// <summary>An alias object carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>
		/// A name would resolve through this machine's and this user's Aliases.config, and resolving those two paths
		/// creates both folders - the machine state that made the deleted client test project unrunnable (known defect
		/// K18). OutOfProcessClientTest.NewAlias is the same code for the same reason. The one fixture here that does
		/// start the client from a named alias, WindowsClientSmokeTest, writes a private alias file instead and points
		/// the client at it with AliasManager's alias-directory override.
		/// </remarks>
		private ConnectionAlias NewAlias()
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = "AttachedDataViewCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			// Given, so that the client builds the service URI from it rather than asking a listener where the instance
			// is; this instance serves no listener.
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
		}

		/// <summary>The cursor definition a derived browse form opens its view on, over the given table.</summary>
		/// <remarks>
		/// Verbatim from OutOfProcessClientTest, which took it from the deleted cases: the view parses it as a cursor
		/// definition, keeps the browse order and discards the capabilities and isolation clauses, rebuilding those from
		/// its own properties.
		/// </remarks>
		private static string BrowseExpression(string tableName)
		{
			return tableName + " rename Main browse by { Main.ID } capabilities { navigable, backwardsnavigable, bookmarkable, searchable, updateable } isolation browse";
		}

		/// <summary>A browse view on the fixture's session, with application transactions off before it is ever opened.</summary>
		/// <remarks>
		/// Built here rather than taken from DataSession.OpenDataView, which opens the view before it returns it: the
		/// setting has to be made before the view opens, and the constructor's default is true. OutOfProcessClientTest's
		/// OpenBrowseView is the same shape and records the same reason.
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
		/// The whole life of a grid attached to a live view: it shows the row the session inserted, follows an edit, shows
		/// the posted insert as the current row, and shows only the row that remains after another session's delete and a
		/// refresh.
		/// </summary>
		/// <remarks>
		/// The delete goes through D4 on the session rather than through the view, which is what a second user deleting
		/// the row looks like: the view learns of it only when it is refreshed, and the grid only from the view.
		/// </remarks>
		[Test]
		public void TheGridShowsTheViewsRowsAcrossAnEditAnInsertAndADelete()
		{
			const string TableName = "AttachedDataViewGrid";
			_session.Execute("create table " + TableName + " { ID : Integer, Name : String, key { ID } };");
			_session.Execute("insert row { 1 ID, 'Joe' Name } into " + TableName + ";");

			using (DataView view = OpenBrowseView(TableName))
			using (DataSource source = new DataSource())
			using (RecordingGrid grid = new RecordingGrid())
			using (Form form = NewOnScreenForm(grid))
			{
				grid.Source = source;
				form.Show();
				Pump();

				// The view is attached after the form is up, which is both the order a form built from a document uses and
				// the order this grid needs: DBGrid.UpdateBufferCount rebuilds the grid's rows only while its handle
				// exists, so a view attached to a grid on a form that was never shown leaves the grid with no rows and
				// nothing to paint.
				grid.ClearPaintedRows();
				source.DataSet = view;
				Pump();

				// Main.ID and Main.Name because the browse expression renames the table to Main, as a derived browse form's
				// cursor definition does; the grid names its default columns after the view's own columns.
				Assert.That
				(
					grid.PaintedRows,
					Is.EqualTo(new string[] { "Main.ID=1,Main.Name=Joe*" }),
					"The grid did not show the row the session inserted."
				);

				grid.ClearPaintedRows();
				view.Edit();
				view["Name"].AsString = "John";
				view.Post();
				Pump();

				Assert.That
				(
					grid.PaintedRows,
					Is.EqualTo(new string[] { "Main.ID=1,Main.Name=John*" }),
					"The grid did not show the edited value after the post."
				);

				grid.ClearPaintedRows();
				view.Insert();
				view["ID"].AsInt32 = 2;
				view["Name"].AsString = "Jacob";
				view.Post();
				Pump();

				Assert.That
				(
					grid.PaintedRows,
					Is.EqualTo(new string[] { "Main.ID=1,Main.Name=John", "Main.ID=2,Main.Name=Jacob*" }),
					"The grid did not show both rows with the posted one current."
				);

				// Behind the view's back, which is what a second user deleting the row looks like.
				grid.ClearPaintedRows();
				_session.Execute("delete " + TableName + " where ID = 2;");
				view.Refresh();
				Pump();

				Assert.That
				(
					grid.PaintedRows,
					Is.EqualTo(new string[] { "Main.ID=1,Main.Name=John*" }),
					"After the delete and the refresh the grid is not showing just the row that remains."
				);
			}
		}

		/// <summary>Lets the message queue drain, which is what delivers the WM_PAINT the grid's own invalidation posted.</summary>
		private static void Pump()
		{
			Application.DoEvents();
		}

		/// <summary>A form sized for a few rows, holding the grid; on screen once the case shows it, never run modally.</summary>
		/// <remarks>
		/// On screen rather than at the off-screen position <see cref="ControlConstructionTest"/> uses, because Windows
		/// clips a window's update region to what is actually visible: a window with no visible area is asked to paint
		/// nothing, and this case is about what the grid paints. Nothing is shown modally and no message loop is started -
		/// a modal dialog in a test run is a hang, and a hang costs the whole ticket run.
		/// </remarks>
		// NOTE: this case therefore needs a session that can show a window. On a machine or a continuous-integration runner
		// where the test host has no desktop, the window has no visible area, the grid is asked to paint nothing and this
		// case fails rather than skipping - with an empty painted set, which reads as the grid not updating. If that ever
		// happens, the fix is to report a skip with the reason, not to assert on the grid's rows instead: the rows are
		// maintained synchronously and would pass without a message loop at all, which is the one thing this case is for.
		// test-ui-smoke carries the same question for the cases that drive whole applications.
		private static Form NewOnScreenForm(Control control)
		{
			Form form = new Form();
			try
			{
				form.ShowInTaskbar = false;
				form.StartPosition = FormStartPosition.Manual;
				form.Location = new Point(0, 0);
				form.ClientSize = new Size(420, 220);
				control.Dock = DockStyle.Fill;
				form.Controls.Add(control);
				return form;
			}
			catch
			{
				form.Dispose();
				throw;
			}
		}

		/// <summary>A <see cref="DBGrid"/> that records each cell the grid paints, through the grid's own paint hook.</summary>
		/// <remarks>
		/// The grid's row collection is internal to the control library and its data link is protected, so a derived class
		/// is how a test reads what the control holds rather than re-reading the view the control is bound to.
		/// <c>OnPaintDataCell</c> is where the base class hands each visible cell to its column, so what is recorded here
		/// is what was drawn - and recording nothing is the honest answer when the grid was never asked to paint.
		/// </remarks>
		private class RecordingGrid : DBGrid
		{
			private readonly List<PaintedCell> _paintedCells = new List<PaintedCell>();

			protected override void OnPaintDataCell
			(
				Graphics graphics,
				GridColumn column,
				Rectangle cellRect,
				IRow row,
				bool isSelected,
				Pen linePen,
				int rowIndex
			)
			{
				base.OnPaintDataCell(graphics, column, cellRect, row, isSelected, linePen, rowIndex);

				DataColumn dataColumn = column as DataColumn;
				_paintedCells.Add
				(
					new PaintedCell
					{
						RowIndex = rowIndex,
						ColumnName = dataColumn != null ? dataColumn.ColumnName : column.Title,
						Value = CellValue(dataColumn, row),
						IsSelected = isSelected
					}
				);
			}

			/// <summary>What the row holds for the given column, for a column that is bound to one of the view's columns.</summary>
			/// <remarks>
			/// An action or sequence column is not: it has no column in the row to read, and asking the row for one under
			/// its title would throw inside the paint path. Only its presence is recorded.
			/// </remarks>
			private static string CellValue(DataColumn column, IRow row)
			{
				if (column == null)
					return "<not a data column>";
				return row.HasValue(column.ColumnName) ? Convert.ToString(row[column.ColumnName]) : "<no value>";
			}

			public void ClearPaintedRows()
			{
				_paintedCells.Clear();
			}

			/// <summary>
			/// What the grid has painted since the last clear, one entry per row in the grid's own row order, as
			/// "&lt;column&gt;=&lt;value&gt;" per cell with the current row starred.
			/// </summary>
			/// <remarks>
			/// A step can paint a row more than once - an edit invalidates only the active row's rectangle, a post the
			/// whole client area - so a cell painted twice keeps the value it was painted with last, which is what the grid
			/// is showing when the step ends. A row the grid was never asked to paint has no entry at all, which is how a
			/// step whose messages were never pumped fails.
			/// </remarks>
			public string[] PaintedRows
			{
				get
				{
					List<int> rowIndexes = new List<int>();
					foreach (PaintedCell cell in _paintedCells)
						if (!rowIndexes.Contains(cell.RowIndex))
							rowIndexes.Add(cell.RowIndex);
					rowIndexes.Sort();

					List<string> result = new List<string>();
					foreach (int rowIndex in rowIndexes)
					{
						List<string> columnNames = new List<string>();
						Dictionary<string, string> values = new Dictionary<string, string>();
						bool isSelected = false;
						foreach (PaintedCell cell in _paintedCells)
							if (cell.RowIndex == rowIndex)
							{
								if (!values.ContainsKey(cell.ColumnName))
									columnNames.Add(cell.ColumnName);
								values[cell.ColumnName] = cell.Value;
								isSelected = cell.IsSelected;
							}

						string row = String.Empty;
						foreach (string columnName in columnNames)
							row += (row.Length > 0 ? "," : String.Empty) + columnName + "=" + values[columnName];
						result.Add(row + (isSelected ? "*" : String.Empty));
					}
					return result.ToArray();
				}
			}

			private struct PaintedCell
			{
				public int RowIndex;
				public string ColumnName;
				public string Value;
				public bool IsSelected;
			}
		}
	}
}
