/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The live device fixtures' check that a device finds a row again when the row has no value in a column of its key.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A key column may be nilable, and D4 treats a nil there as one more value. A device finds the row to change, or the one
	/// whose deferred value to read, by its key, and it asked for a null with "column = null", which no row satisfies: an
	/// update or a delete did nothing and reported nothing, and a deferred read failed (K81 in
	/// docs/modernization-plan/known-defects.md).
	/// </para>
	/// <para>
	/// Each row of <see cref="Changes"/> is made twice, to a table on the device and to a table of the same rows in memory,
	/// and the two have to hold the same rows afterwards. No expected row is written here, for the reason
	/// <see cref="DeviceMapComparison"/> gives.
	/// </para>
	/// <para>
	/// The same changes are made inside an application transaction, the private copy of the rows a form edits. The engine fills
	/// that copy by looking each row up again by its key, and left out a row with a nil there (K82).
	/// </para>
	/// </remarks>
	public static class DeviceNilKeyProbe
	{
		private const string TableName = "NilKey";

		/// <summary>Two rows that differ only in whether the second key column has a value, and two that share neither.</summary>
		private const string Pair = "A : Integer, B : Integer { nil }, V : Integer, key { A, B }";
		private const string PairRows = "row { 1 A, 1 B, 1 V }, row { 1 A, nil as Integer B, 2 V }, row { 2 A, nil as Integer B, 3 V }, row { 3 A, 3 B, 4 V }";

		private const string Text = "S : String { nil }, V : Integer, key { S }";
		private const string TextRows = "row { 'a' S, 1 V }, row { nil as String S, 2 V }";

		private const string Several = "G : Guid { nil }, B : Boolean { nil }, D : DateTime { nil }, V : Integer, key { G, B, D }";
		private const string SeveralRows =
			"row { Guid('1d00f663-1111-2222-3333-444455556666') G, true B, DateTime(2026, 12, 25) D, 1 V }, " +
				"row { nil as Guid G, true B, nil as DateTime D, 2 V }, " +
				"row { Guid('1d00f663-1111-2222-3333-444455556666') G, nil as Boolean B, nil as DateTime D, 3 V }";

		/// <summary>
		/// A deferred column is read by a second query that finds the row by its key. Adopting a table puts the tag on a column of
		/// a large type; creating one does not, so it is written here.
		/// </summary>
		private const string Deferred = "A : Integer, B : Integer { nil }, D : Binary tags { Storage.Deferred = 'true' }, V : Integer, key { A, B }";
		private const string DeferredRows = "row { 1 A, 1 B, Binary('AQ==') D, 1 V }, row { 1 A, nil as Integer B, Binary('AQID') D, 2 V }";
		private const string DeferredColumns = "{ A, B, Length(D) L, V }";

		/// <summary>One row each, and no loop: a cursor that cannot search goes back to its start after a change.</summary>
		private const string UpdateThroughACursor =
			"begin var LCursor : cursor(typeof({0})) := cursor({0} where A = 2 capabilities {{ navigable, updateable }}); " +
				"try LCursor.Next(); LCursor.Update(row {{ 30 V }}); finally LCursor.Close(); end; end;";
		private const string DeleteThroughACursor =
			"begin var LCursor : cursor(typeof({0})) := cursor({0} where A = 2 capabilities {{ navigable, updateable }}); " +
				"try LCursor.Next(); LCursor.Delete(); finally LCursor.Close(); end; end;";

		/// <summary>
		/// Each change, with {0} where the table's name goes, the table it is made to, and the columns read back, which are all
		/// of them where none are given.
		/// </summary>
		private static readonly (string What, string Definition, string Rows, string Change, string Columns)[] Changes =
		[
			("an update of one row", Pair, PairRows, "update {0} set {{ V := 20 }} where A = 1 and IsNil(B);", ""),
			("an update of every row", Pair, PairRows, "update {0} set {{ V := V + 10 }};", ""),
			("a delete of one row", Pair, PairRows, "delete {0} where A = 1 and IsNil(B);", ""),
			("a delete of every row", Pair, PairRows, "delete {0};", ""),
			("an update that gives the key column a value", Pair, PairRows, "update {0} set {{ B := 5 }} where IsNil(B);", ""),
			("an update that takes the key column's value away", Pair, PairRows, "delete {0} where A = 1 and IsNil(B); update {0} set {{ B := nil }} where A = 1;", ""),
			("an update through a cursor", Pair, PairRows, UpdateThroughACursor, ""),
			("a delete through a cursor", Pair, PairRows, DeleteThroughACursor, ""),
			("an update by a key of one text column", Text, TextRows, "update {0} set {{ V := V + 10 }};", ""),
			("a delete by a key of one text column", Text, TextRows, "delete {0} where IsNil(S);", ""),
			("an update by a key with two nils at once", Several, SeveralRows, "update {0} set {{ V := V + 10 }};", ""),
			("a delete by a key with two nils at once", Several, SeveralRows, "delete {0} where V > 1;", ""),
			("an update beside a deferred column", Deferred, DeferredRows, "update {0} set {{ V := V + 10 }};", "{ A, B, V }"),
			("a deferred read", Deferred, DeferredRows, "", DeferredColumns)
		];

		/// <summary>
		/// Makes every change on the device and in memory, and answers a line for each that did not leave both with the same rows.
		/// Everything created is dropped on every path.
		/// </summary>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName)
		{
			return Disagreements(instance, libraryName, deviceName, RowsAfterChange);
		}

		/// <summary>
		/// As <see cref="Disagreements(TestServerInstance, string, string)"/>, with the device's change made inside an application
		/// transaction, whose rows are read before it is committed and again afterwards.
		/// </summary>
		public static List<string> DisagreementsInAnApplicationTransaction(TestServerInstance instance, string libraryName, string deviceName)
		{
			return Disagreements(instance, libraryName, deviceName, RowsAfterChangeInAnApplicationTransaction);
		}

		private static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName, Func<IServerProcess, string, string, string> deviceRowsAfter)
		{
			var disagreements = new List<string>();
			foreach (var change in Changes)
			{
				string RowsAfter(string targetName, Func<IServerProcess, string, string, string> rowsAfter)
				{
					IServerSession session = instance.Connect();
					try
					{
						IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
						try
						{
							process.ExecuteScript(String.Format("SetLibrary('{0}');", libraryName));
							process.ExecuteScript
							(
								String.Format
								(
									"create table {0} in {1} {{ {2} }}; insert table {{ {3} }} into {0};",
									TableName, targetName, change.Definition, change.Rows
								)
							);
							try
							{
								return rowsAfter(process, String.Format(change.Change, TableName), String.Format("{0} {1}", TableName, change.Columns));
							}
							finally
							{
								process.ExecuteScript(String.Format("drop table {0};", TableName));
							}
						}
						finally
						{
							session.StopProcess(process);
						}
					}
					finally
					{
						instance.Server.Disconnect(session);
					}
				}

				string fromEngine = RowsAfter("System.Temp", RowsAfterChange);
				string fromDevice;
				try
				{
					fromDevice = RowsAfter(deviceName, deviceRowsAfter);
				}
				catch (Exception exception)
				{
					fromDevice = String.Format("raised \"{0}\"", FrontendFixture.FlattenMessages(exception));
				}
				if (fromDevice != fromEngine)
				{
					disagreements.Add(String.Format("{0}: the device gave [{1}] where the engine gives [{2}].", change.What, fromDevice, fromEngine));
					// Written out as well, because the failed assertion shows only the first ten.
					TestContext.Out.WriteLine(disagreements[disagreements.Count - 1]);
				}
			}
			return disagreements;
		}

		private static string RowsAfterChange(IServerProcess process, string change, string expression)
		{
			if (change != "")
				process.ExecuteScript(change);
			return Rows(process, expression);
		}

		/// <summary>The rows the change left, which are given twice where the transaction and the table it was committed to differ.</summary>
		private static string RowsAfterChangeInAnApplicationTransaction(IServerProcess process, string change, string expression)
		{
			Guid id = process.BeginApplicationTransaction(true, false);
			string inside;
			try
			{
				inside = RowsAfterChange(process, change, expression);
				process.LeaveApplicationTransaction();
				process.CommitApplicationTransaction(id);
			}
			catch
			{
				process.RollbackApplicationTransaction(id);
				throw;
			}
			string committed = Rows(process, expression);
			return inside == committed ? inside : String.Format("({0}) inside the transaction and ({1}) once committed", inside, committed);
		}

		/// <summary>As the overload below, on a session of its own.</summary>
		public static string Rows(TestServerInstance instance, string expression)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					return Rows(process, expression);
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				instance.Server.Disconnect(session);
			}
		}

		/// <summary>The rows of an expression as text, sorted here because a device and the engine need not agree on an order.</summary>
		private static string Rows(IServerProcess process, string expression)
		{
			var rows = new List<string>();
			IServerCursor cursor = process.OpenCursor("select " + expression, null);
			try
			{
				while (cursor.Next())
					using (IRow row = cursor.Select())
						rows.Add(String.Join(" ", Enumerable.Range(0, row.DataType.Columns.Count).Select(index => row.HasValue(index) ? row[index].ToString() : "nil")));
			}
			finally
			{
				process.CloseCursor(cursor);
			}
			rows.Sort(StringComparer.Ordinal);
			return String.Join(" | ", rows);
		}
	}
}
