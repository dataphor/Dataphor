/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	using D4 = Alphora.Dataphor.DAE.Language.D4;

	/// <summary>
	/// The live device fixtures' check of the key a device gives a table it did not create, which has to identify one row.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A device finds the row to change by its key. A unique index that accepts several rows with the same values was adopted as
	/// one, so a change to one of those rows changed them all (K89 in docs/modernization-plan/known-defects.md). Two kinds do: on
	/// PostgreSQL one over a nullable column, and on either server one that some rows are exempt from.
	/// </para>
	/// <para>
	/// Each table is made on the server with statements of the server's own, then adopted by name rather than with the whole
	/// device, because the fixtures share a database with the device-coverage corpus.
	/// </para>
	/// </remarks>
	public static class DeviceAdoptedKeyProbe
	{
		private const string TableName = "adoptedkey";

		/// <summary>A table to adopt: its statements, with {0} where its name goes, its keys, orders and excluded indexes once adopted, and a statement that has to run before it can be dropped.</summary>
		public sealed record Shape(string What, string[] Statements, string Adopted, string CleanUp = null);

		private const string PairTable = "create table {0} (a integer not null, b integer null, v integer null)";
		private const string UniquePair = "create unique index {0}_x on {0} (a, b)";
		private const string UniquePairWithNoNull = UniquePair + " where b is not null";
		private const string SingleTable = "create table {0} (a integer not null, v integer null)";
		private const string UniqueWhere = "create unique index {0}_x on {0} (a) where v > 100";
		private const string Excluded = "excluded " + TableName + "_x (does not cover every row)";

		private static readonly Shape[] SharedShapes =
		[
			new("a unique index with a where clause", [SingleTable, UniqueWhere], Excluded + "; imposed key { a, v }"),
			new
			(
				"a unique index over columns that are not null",
				["create table {0} (a integer not null, b integer not null, v integer null)", UniquePair],
				"key { a, b }"
			),
			new
			(
				"a unique index that includes a column",
				["create table {0} (a integer not null, c integer null, v integer null)", "create unique index {0}_x on {0} (a) include (c)"],
				"key { a }"
			),
			new
			(
				"an index with one column descending",
				["create table {0} (id integer not null primary key, a integer null, b integer null)", "create index {0}_x on {0} (a asc, b desc)"],
				"key { id }; order { a asc, b desc }"
			)
		];

		public static IEnumerable<Shape> MSSQLShapes =>
			SharedShapes.Concat
			([
				new("a unique index over a nullable column", [PairTable, UniquePair], "key { a, b }"),
				new
				(
					"a unique index with a where clause beside a primary key",
					["create table {0} (id integer not null primary key, a integer not null, b integer null)", UniquePairWithNoNull],
					Excluded + "; key { id }"
				),
				new
				(
					"a disabled unique index",
					[SingleTable, "create unique index {0}_x on {0} (a)", "alter index {0}_x on {0} disable"],
					Excluded + "; imposed key { a, v }"
				)
			]);

		public static IEnumerable<Shape> PGSQLShapes(int majorVersion)
		{
			Shape[] shapes =
			[
				new("a unique index over a nullable column", [PairTable, UniquePair], "imposed key { a, b, v }; sparse key { a, b }"),
				new
				(
					"a unique index over a nullable column beside a primary key",
					["create table {0} (id integer not null primary key, a integer not null, b integer null)", UniquePair],
					"key { id }; sparse key { a, b }"
				),
				new("a unique index over every column", ["create table {0} (a integer not null, b integer null)", UniquePair], "imposed key { a, b }"),
				new
				(
					"an invalid unique index",
					[SingleTable, "create unique index {0}_x on {0} (a)", "update pg_index set indisvalid = false where indexrelid = '{0}_x'::regclass"],
					Excluded + "; imposed key { a, v }"
				),
				new
				(
					"a unique index over a column whose old name another column has now",
					[
						"create table {0} (a integer not null, b integer not null)",
						"create unique index {0}_x on {0} (a)",
						"alter table {0} rename a to z",
						"alter table {0} rename b to a"
					],
					"key { z }"
				),
				new
				(
					"a unique index over an expression that PostgreSQL gives the name of a column",
					["create table {0} (name varchar(10) not null, lower varchar(10) not null)", "create unique index {0}_x on {0} (lower(name))"],
					"excluded " + TableName + "_x (lower(name::text)); imposed key { name, lower }"
				),
				new
				(
					"a unique index of a table with a child table, whose rows it does not hold",
					[SingleTable, "create unique index {0}_x on {0} (a)", "create table {0}_child () inherits ({0})"],
					Excluded + "; imposed key { a, v }",
					"drop table {0}_child"
				)
			];
			Shape[] shapesOfVersion15 =
			[
				new("a unique index that holds nulls equal", [PairTable, UniquePair + " nulls not distinct"], "key { a, b }"),
				new
				(
					"two unique indexes over the same columns",
					[PairTable, UniquePair, "create unique index {0}_y on {0} (a, b) nulls not distinct"],
					"key { a, b }"
				)
			];
			return SharedShapes.Concat(shapes).Concat(majorVersion >= 15 ? shapesOfVersion15 : []);
		}

		/// <summary>Adopts a table of each shape, and answers a line for each that did not get the keys recorded for it.</summary>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName, IEnumerable<Shape> shapes)
		{
			var disagreements = new List<string>();
			foreach (Shape shape in shapes)
				WithTable
				(
					instance,
					libraryName,
					deviceName,
					shape.Statements,
					() =>
					{
						try
						{
							List<string> errors = Reconcile(instance, libraryName, deviceName, TableName);
							string adopted = errors.Count > 0 ? "refused: " + String.Join(" | ", errors) : Describe(FindTableVar(instance, TableName));
							if (adopted != shape.Adopted)
								disagreements.Add(String.Format("{0}: adopted with [{1}] and not [{2}].", shape.What, adopted, shape.Adopted));
						}
						finally
						{
							if (shape.CleanUp != null)
								ExecuteOnServer(instance, libraryName, deviceName, shape.CleanUp);
						}
					}
				);
			return disagreements;
		}

		/// <summary>
		/// Changes one row and deletes another in each of the two kinds of table, and holds the table to the rows that leaves.
		/// </summary>
		/// <remarks>
		/// The first table holds one row twice, which is read once: with a sparse key beside the imposed one, the read still has to
		/// leave out repeated rows.
		/// </remarks>
		public static void AssertAChangeReachesOneRow(TestServerInstance instance, string libraryName, string deviceName, bool nullsAreDistinct)
		{
			AssertRowsAfterChange
			(
				instance,
				libraryName,
				deviceName,
				[
					PairTable,
					nullsAreDistinct ? UniquePair : UniquePairWithNoNull,
					"insert into {0} values (1, null, 1), (1, null, 2), (1, null, 3), (1, 1, 4), (2, null, 5), (2, null, 5)"
				],
				"1 1 4 | 1 nil 3 | 1 nil 50 | 2 nil 5"
			);
			AssertRowsAfterChange
			(
				instance,
				libraryName,
				deviceName,
				[SingleTable, UniqueWhere, "insert into {0} values (1, 1), (1, 2), (1, 3), (2, 4)"],
				"1 3 | 1 50 | 2 4"
			);
		}

		private static void AssertRowsAfterChange(TestServerInstance instance, string libraryName, string deviceName, string[] statements, string expectedRows)
		{
			WithTable
			(
				instance,
				libraryName,
				deviceName,
				statements,
				() =>
				{
					Assert.That(Reconcile(instance, libraryName, deviceName, TableName), Is.Empty, "Reconcile reported errors.");
					string name = FindTableVar(instance, TableName).Name;
					instance.ExecuteScript(String.Format("update {0} set {{ v := 50 }} where v = 2; delete {0} where v = 1;", name));
					Assert.That(DeviceNilKeyProbe.Rows(instance, name), Is.EqualTo(expectedRows), "a change to one row did not leave the others as they were");
				}
			);
		}

		/// <summary>
		/// A table that also has a column the device reads deferred can be given no key of all its columns instead. It is refused,
		/// and the error names the index and the column, which are the two things a deployment can change.
		/// </summary>
		public static void AssertATableWithNoOtherKeyIsRefused(TestServerInstance instance, string libraryName, string deviceName, bool nullsAreDistinct)
		{
			WithTable
			(
				instance,
				libraryName,
				deviceName,
				["create table {0} (a integer not null, b integer null, note text null)", nullsAreDistinct ? UniquePair : UniquePairWithNoNull],
				() =>
				{
					string errors = String.Join(" | ", Reconcile(instance, libraryName, deviceName, TableName));
					Assert.That(errors, Does.Contain(nullsAreDistinct ? TableName + "_x (b)" : TableName + "_x (does not cover every row)"), "the error does not name the index.");
					Assert.That(errors, Does.Contain("column read deferred: note"), "the error does not name the column.");
					Assert.That(FindTableVar(instance, TableName), Is.Null, "the table was adopted.");
				}
			);
		}

		/// <summary>The keys, orders and excluded indexes of an adopted table.</summary>
		public static string Describe(Schema.BaseTableVar tableVar)
		{
			var parts = new List<string>();
			foreach (Schema.Key key in tableVar.Keys)
				parts.Add
				(
					(key.IsSparse ? "sparse " : "") +
						(D4.MetaData.GetTag(key.MetaData, "Storage.IsImposedKey", "false") == "true" ? "imposed " : "") +
						"key { " + String.Join(", ", key.Columns.ColumnNames) + " }"
				);
			foreach (Schema.Order order in tableVar.Orders)
				parts.Add(order.Name);
			string excluded = D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedKeys", null);
			if (excluded != null)
				parts.Add("excluded " + excluded);
			parts.Sort(StringComparer.Ordinal);
			return String.Join("; ", parts);
		}

		private static void ExecuteOnServer(TestServerInstance instance, string libraryName, string deviceName, string statement)
		{
			instance.ExecuteScript
			(
				String.Format
				(
					"SQLDevice.SQLExecute('{0}.{1}', '{2}');",
					libraryName,
					deviceName,
					TestEnvironment.D4StringLiteral(String.Format(statement, TableName))
				)
			);
		}

		private static void WithTable(TestServerInstance instance, string libraryName, string deviceName, string[] statements, Action body)
		{
			try
			{
				foreach (string statement in statements)
					ExecuteOnServer(instance, libraryName, deviceName, statement);
				body();
			}
			finally
			{
				Drop(instance, libraryName, deviceName, TableName);
			}
		}

		/// <summary>
		/// Reconciles the one table of the given native name, and returns the errors Reconcile reported - one per object it
		/// could not reconcile. The two-argument form of the operator, which narrows the device's catalog query to that one
		/// table.
		/// </summary>
		/// <remarks>
		/// No transaction of this pass's own, which is how a deployment reconciles and what MSSQLVersionMatrixTest does: the
		/// whole reconciliation runs while the cursor is opened, so it is the open call's own implicit transaction that
		/// carries the table variable into the catalog. Reconcile returns its failures rather than raising them, so a pass
		/// that only executed it would report a silent partial reconciliation as a success.
		/// </remarks>
		public static List<string> Reconcile(TestServerInstance instance, string libraryName, string deviceName, string nativeTableName)
		{
			List<string> errors = new List<string>();
			IServerSession session = instance.Server.Connect(new SessionInfo("Admin", String.Empty, libraryName));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor =
						process.OpenCursor
						(
							String.Format("Reconcile('{0}.{1}', '{2}')", libraryName, deviceName, nativeTableName),
							null
						);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								errors.Add(Convert.ToString(row["Error"]));
					}
					finally
					{
						process.CloseCursor(cursor);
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
			return errors;
		}

		/// <summary>
		/// Takes a case's table away again, because the fixtures empty their database at the start of a run and not at the end. The
		/// D4 table variable where the reconciliation made one, which takes the server's table with it because the device's
		/// reconciliation mode includes command; the server's table directly where it did not, so that a reconciliation that
		/// failed does not leave the table behind for the next run to adopt.
		/// </summary>
		/// <remarks>
		/// The native name is quoted in the drop statement: unquoted, PostgreSQL folds it, and a drop of a table whose name
		/// has a capital letter in it would silently drop nothing and leave the table for the next run to adopt.
		/// </remarks>
		public static void Drop(TestServerInstance instance, string libraryName, string deviceName, string nativeTableName)
		{
			Schema.BaseTableVar tableVar = FindTableVar(instance, nativeTableName);
			instance.ExecuteScript
			(
				tableVar == null
					? String.Format("SQLDevice.SQLExecute('{0}.{1}', 'drop table if exists \"{2}\"');", libraryName, deviceName, nativeTableName)
					: String.Format("SetLibrary('{0}'); drop table {1};", libraryName, tableVar.Name)
			);
		}

		/// <summary>The table variable in the catalog whose Storage.Name tag is the given native table name, or null.</summary>
		public static Schema.BaseTableVar FindTableVar(TestServerInstance instance, string nativeTableName)
		{
			foreach (Schema.Object objectValue in instance.Server.Catalog)
				if (objectValue is Schema.BaseTableVar && D4.MetaData.GetTag(objectValue.MetaData, "Storage.Name", null) == nativeTableName)
					return (Schema.BaseTableVar)objectValue;
			return null;
		}
	}
}
