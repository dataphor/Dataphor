/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The live device fixtures' check that an algorithm the engine runs over rows a database sorted answers what the same
	/// algorithm answers over rows the engine sorted.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A database sorts by its own rules. SQL Server's usual collation and PostgreSQL's usual locale both put 'apple'
	/// before 'Banana' where the engine puts every capital first, a case-insensitive collation calls 'a' and 'A' one
	/// value, and SQL Server compares a uniqueidentifier from its last six bytes. An engine algorithm that steps through
	/// such rows deciding with the engine's comparison - a merge join, a search for a key several rows share, the removal of
	/// duplicates, a quota, a range scan - loses rows or repeats them (K69 and K76 in docs/modernization-plan/known-defects.md).
	/// </para>
	/// <para>
	/// Each row of <see cref="Questions"/> is one expression asked twice: over a table on the device, and over an
	/// in-memory copy of that table. No expected count is written here, for the reason <see cref="DeviceMapComparison"/>
	/// gives. Which of the questions failed before the fix differs between the two servers - PostgreSQL tells 'a' from
	/// 'A' and sorts a uuid as the engine does - and the ones that already agreed are kept.
	/// </para>
	/// <para>
	/// Every question keeps the device from answering the whole of it: the outer side of a join is an in-memory table, and
	/// the restrictions either call an operator the device has no map for or compare with a value read out of an in-memory
	/// table.
	/// </para>
	/// </remarks>
	public static class DeviceSequenceProbe
	{
		/// <summary>The tables on the device: name, columns and key, and rows.</summary>
		private static readonly (string Name, string Definition, string Rows)[] DeviceTables =
		[
			(
				"SequenceText",
				"S : String, V : Integer, key { S }",
				"row { 'apple' S, 1 V }, row { 'Banana' S, 2 V }, row { 'cherry' S, 3 V }, row { 'Date' S, 4 V }"
			),
			(
				"SequenceGuid",
				"G : Guid, V : Integer, key { G }",
				"row { Guid('1d00f663-1111-2222-3333-444455556666') G, 1 V }, row { Guid('38166b83-1111-2222-3333-444455556665') G, 2 V }, " +
					"row { Guid('68def521-1111-2222-3333-444455556663') G, 3 V }, row { Guid('d5fca099-1111-2222-3333-444455556664') G, 4 V }"
			),
			(
				"SequenceInteger",
				"I : Integer, V : Integer, key { I }",
				"row { 1 I, 1 V }, row { 2 I, 2 V }, row { 3 I, 3 V }, row { 4 I, 4 V }"
			),
			(
				"SequenceGroup",
				"S : String, ID : Integer, V : Integer, key { S, ID }",
				"row { 'a' S, 1 ID, 1 V }, row { 'A' S, 2 ID, 2 V }, row { 'a' S, 3 ID, 3 V }, row { 'A' S, 4 ID, 4 V }, row { 'b' S, 1 ID, 5 V }"
			),
			(
				"SequenceUnindexed",
				"S : String, ID : Integer, V : Integer, key { ID }",
				"row { 'a' S, 1 ID, 1 V }, row { 'A' S, 2 ID, 2 V }, row { 'a' S, 3 ID, 3 V }, row { 'A' S, 4 ID, 4 V }, row { 'b' S, 5 ID, 5 V }"
			),
			(
				"SequenceReversed",
				"K : SequenceReverse, V : Integer, key { K }",
				"row { SequenceReverse(1) K, 1 V }, row { SequenceReverse(2) K, 2 V }, row { SequenceReverse(3) K, 3 V }"
			),
			(
				"SequenceNilKey",
				"I : Integer, N : Integer { nil }, V : Integer, key { I, N }",
				"row { 1 I, 1 N, 1 V }, row { 1 I, nil as Integer N, 2 V }, row { 2 I, nil as Integer N, 3 V }, row { 4 I, 4 N, 4 V }"
			),
			(
				"SequenceNilOrder",
				"I : Integer { nil }, N : Integer { nil }, V : Integer, key { V }, order { I, N }",
				"row { 1 I, 1 N, 1 V }, row { nil as Integer I, 1 N, 2 V }, row { 2 I, nil as Integer N, 3 V }, row { 4 I, 4 N, 4 V }"
			)
		];

		/// <summary>The suffix of the in-memory copy of a device table.</summary>
		private const string CopySuffix = "Copy";

		/// <summary>
		/// Each question's expression, with {0} where the library name goes and {1} where the suffix goes that turns a
		/// device table's name into its copy's.
		/// </summary>
		private static readonly (string What, string Expression)[] Questions =
		[
			("a left join on text", "(({0}.OuterText left join {0}.SequenceText{1}) where IsNotNil(V)) over {{ W }}"),
			("a right join on text", "(({0}.SequenceText{1} right join {0}.OuterText) where IsNotNil(V)) over {{ W }}"),
			("a left join on Guid", "(({0}.OuterGuid left join {0}.SequenceGuid{1}) where IsNotNil(V)) over {{ W }}"),
			("a right join on Guid", "(({0}.SequenceGuid{1} right join {0}.OuterGuid) where IsNotNil(V)) over {{ W }}"),
			("a left join on Integer", "(({0}.OuterInteger left join {0}.SequenceInteger{1}) where IsNotNil(V)) over {{ W }}"),
			("a left join on a type with its own default sort", "(({0}.OuterReversed left join {0}.SequenceReversed{1}) where IsNotNil(V)) over {{ W }}"),
			("a left join on text to several rows each", "(({0}.OuterGroup left join {0}.SequenceGroup{1}) where IsNotNil(V)) over {{ W, ID }}"),
			("a right join on text to several rows each", "(({0}.SequenceGroup{1} right join {0}.OuterGroup) where IsNotNil(V)) over {{ W, ID }}"),
			("a join on text several rows share", "({0}.OuterMany join {0}.SequenceGroup{1}) over {{ W, V }}"),
			("a left join on text several rows share", "(({0}.OuterMany left join {0}.SequenceGroup{1}) where IsNotNil(V)) over {{ W, ID }}"),
			("a right join on text several rows share", "(({0}.SequenceGroup{1} right join {0}.OuterMany) where IsNotNil(V)) over {{ W, ID }}"),
			("a left join, the rows with no match or no key", "(({0}.OuterMany left join {0}.SequenceGroup{1}) where IsNil(V)) over {{ W }}"),
			("a left join of many rows on text with no index", "(({0}.OuterLong left join {0}.SequenceUnindexed{1}) where IsNotNil(V)) over {{ W, ID }}"),
			("a right join of many rows on text with no index", "(({0}.SequenceUnindexed{1} right join {0}.OuterLong) where IsNotNil(V)) over {{ W, ID }}"),
			("over", "({0}.SequenceGroup{1} where {0}.SequenceUnmapped(V)) over {{ S }}"),
			("group by", "({0}.SequenceGroup{1} where {0}.SequenceUnmapped(V)) group by {{ S }} add {{ Count() C }}"),
			("return 1", "({0}.SequenceGroup{1} where {0}.SequenceUnmapped(V)) return 1 by {{ S }}"),
			("return 2", "({0}.SequenceGroup{1} where {0}.SequenceUnmapped(V)) return 2 by {{ S }}"),
			("a range from a value up", "{0}.SequenceText{1} where S >= {0}.OuterText['Banana'].S"),
			("a range above a value", "{0}.SequenceText{1} where S > {0}.OuterText['Banana'].S"),
			("a range below a value", "{0}.SequenceText{1} where S < {0}.OuterText['Date'].S"),
			("a range up to a value", "{0}.SequenceText{1} where S <= {0}.OuterText['cherry'].S"),
			("one value of several rows", "{0}.SequenceGroup{1} where S = {0}.OuterGroup['a'].S"),
			("a join on the first column of a key that is nil in its second", "(({0}.OuterInteger {{ W, W div 2 + 1 I }}) join {0}.SequenceNilKey{1}) over {{ W, V }}"),
			("a range above a value, in an order that is nil in its second column", "({0}.SequenceNilOrder{1} where I > {0}.OuterInteger[1].I) over {{ V }}"),
			("a range below a value, over a column that is nil in some rows", "({0}.SequenceNilOrder{1} where I < {0}.OuterInteger[4].I) over {{ V }}"),
			("a range below a value, of another such range", "(({0}.SequenceNilOrder{1} where I <= {0}.OuterInteger[4].I) where I < {0}.OuterInteger[4].I) over {{ V }}")
		];

		/// <summary>
		/// Creates the tables, asks every question of the device and of the engine, and answers the lines on which the two
		/// disagreed. Everything created is dropped on every path.
		/// </summary>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName)
		{
			var disagreements = new List<string>();
			instance.ExecuteScript(Creation(libraryName, deviceName));
			try
			{
				foreach (var question in Questions)
					DeviceMapComparison.CompareWithTheEngine
					(
						instance,
						disagreements,
						question.What,
						String.Format("Count({0})", String.Format(question.Expression, libraryName, "")),
						String.Format("Count({0})", String.Format(question.Expression, libraryName, CopySuffix))
					);

				// The device sorts an Integer as the engine does, so the cheaper algorithm has to survive there.
				Check(instance, disagreements, String.Format("GetJoinAlgorithm('{0}.OuterInteger left join {0}.SequenceInteger')", libraryName), "MergeLeftJoinTable");
				// A merge would find the same rows, because it steps by the type's unique sort, which is the database's order too.
				// What needs the device to say that its order is not the engine's is a quota or a distinct in the default sort.
				Check(instance, disagreements, String.Format("GetJoinAlgorithm('{0}.OuterReversed left join {0}.SequenceReversed')", libraryName), "RightUniqueSearchedLeftJoinTable");
				Check(instance, disagreements, String.Format("GetRestrictionAlgorithm('{0}.SequenceInteger where I >= {0}.OuterInteger[2].I')", libraryName), "ScanTable");
				foreach (var join in new[] { (Outer: "OuterMany", AsksForRuns: true), (Outer: "OuterGroup {{ S T, W V }}", AsksForRuns: false) })
				{
					string expression = String.Format("{0}." + join.Outer + " join {0}.SequenceGroup", libraryName);
					Check(instance, disagreements, String.Format("GetJoinAlgorithm('{0}')", expression), "NonUniqueRightSearchedJoinTable");
					Check(instance, disagreements, String.Format("Pos('RunColumnCount', ShowPlan('select {0}')) >= 0", expression), join.AsksForRuns);
				}
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(Removal(libraryName, deviceName));
			}
		}

		private static void Check(TestServerInstance instance, List<string> disagreements, string expression, object expected)
		{
			object answer = instance.Evaluate(expression);
			if (!Equals(answer, expected))
				disagreements.Add(String.Format("{0} answered \"{1}\" where \"{2}\" is expected.", expression, answer, expected));
		}

		internal static string Creation(string libraryName, string deviceName)
		{
			var script = new List<string> { String.Format("SetLibrary('{0}');", libraryName) };
			script.Add("create type SequenceReverse like Integer;");
			script.Add("create sort SequenceReverse using right.value ?= left.value;");
			foreach (var table in DeviceTables)
				foreach (var target in new[] { (Name: table.Name, Device: deviceName), (Name: table.Name + CopySuffix, Device: "System.Temp") })
				{
					script.Add(String.Format("create table {0} in {1} {{ {2} }};", target.Name, target.Device, table.Definition));
					script.Add(String.Format("insert table {{ {0} }} into {1};", table.Rows, target.Name));
				}

			// The outer side of each join, in memory and keyed on the join column, which is what makes a merge eligible.
			script.Add("create table OuterText in System.Temp { S : String, W : Integer, key { S } };");
			script.Add("insert SequenceTextCopy { S, V W } into OuterText;");
			script.Add("create table OuterGuid in System.Temp { G : Guid, W : Integer, key { G } };");
			script.Add("insert SequenceGuidCopy { G, V W } into OuterGuid;");
			script.Add("create table OuterInteger in System.Temp { I : Integer, W : Integer, key { I } };");
			script.Add("insert SequenceIntegerCopy { I, V W } into OuterInteger;");
			script.Add("create table OuterReversed in System.Temp { K : SequenceReverse, W : Integer, key { K } };");
			script.Add("insert (SequenceReversedCopy where V > 1) { K, V W } into OuterReversed;");
			script.Add("create table OuterGroup in System.Temp { S : String, W : Integer, key { S } };");
			script.Add("insert table { row { 'a' S, 1 W }, row { 'A' S, 2 W }, row { 'b' S, 3 W } } into OuterGroup;");
			// Keyed on something else, so the join has to search and cannot merge.
			script.Add("create table OuterMany in System.Temp { S : String { nil }, W : Integer, key { W } };");
			script.Add("insert table { row { 'a' S, 1 W }, row { 'A' S, 2 W }, row { 'b' S, 3 W }, row { nil as String S, 4 W }, row { 'Date' S, 5 W } } into OuterMany;");
			// In the engine's order 'A' is the first row, 'a' the 101st and 'b' the 102nd, so that the last search answered by a
			// query, the one that reads the whole table instead (BrowseNode.RunSearchLimit) and one after it each have a match to find.
			script.Add("create table OuterLong in System.Temp { S : String, W : Integer, key { S } };");
			script.Add("insert table { row { 'A' S, 1 W }, row { 'a' S, 101 W }, row { 'b' S, 102 W }, row { 'c' S, 103 W } } into OuterLong;");
			script.Add("for var LIndex : Integer := 2 to 100 do insert row { 'K' + LIndex.ToString() S, LIndex W } into OuterLong;");
			script.Add("create operator SequenceUnmapped(const AValue : Integer) : Boolean begin result := true; end;");
			return String.Join("\r\n", script);
		}

		internal static string Removal(string libraryName, string deviceName)
		{
			var script = new List<string> { String.Format("SetLibrary('{0}');", libraryName), "drop operator SequenceUnmapped(Integer);" };
			foreach (string name in new[] { "OuterText", "OuterGuid", "OuterInteger", "OuterReversed", "OuterGroup", "OuterMany", "OuterLong" })
				script.Add(String.Format("drop table {0};", name));
			foreach (var table in DeviceTables)
			{
				script.Add(String.Format("drop table {0};", table.Name));
				script.Add(String.Format("drop table {0}{1};", table.Name, CopySuffix));
			}
			script.Add("drop sort SequenceReverse;");
			script.Add(String.Format("alter device {0} {{ drop type SequenceReverse }};", deviceName));
			script.Add("drop type SequenceReverse;");
			return String.Join("\r\n", script);
		}
	}
}
