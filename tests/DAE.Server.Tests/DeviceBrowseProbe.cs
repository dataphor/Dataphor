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
	/// The live device fixtures' check that a cursor over rows a database sorted, and the engine then worked on, keeps one
	/// sequence whichever way it is read and wherever the reading starts, and that a list over a view or a projection shows
	/// the sequence the same rows have without one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A cursor that moves both ways is served by several statements, each reading forward or backward from some row. Where
	/// one of them read in the database's sequence and another compared or sorted by the engine's rules, paging back and
	/// forth skipped rows, repeated them and reordered them (K72 in docs/modernization-plan/known-defects.md).
	/// </para>
	/// <para>
	/// No expected order is written here, because whose order a list shows is not the question: what Next returns from the
	/// start is the sequence, and every other walk has to agree with it. The tables are <see cref="DeviceSequenceProbe"/>'s.
	/// </para>
	/// </remarks>
	public static class DeviceBrowseProbe
	{
		private const string Capabilities = "capabilities { navigable, backwardsnavigable, bookmarkable, searchable } type dynamic";

		/// <summary>
		/// Each question's expression, with {0} where the library name goes, and the columns it is browsed by - or none, where
		/// the capabilities the cursor asks for are left to bring the browse about.
		/// </summary>
		private static readonly (string What, string Expression, string BrowseBy)[] Questions =
		[
			("a restriction, by capability", "{0}.SequenceText where {0}.SequenceUnmapped(V)", null),
			("a restriction", "{0}.SequenceText where {0}.SequenceUnmapped(V)", "S"),
			("a restriction, descending", "{0}.SequenceText where {0}.SequenceUnmapped(V)", "S desc"),
			("a restriction, by a column it is not ordered by", "{0}.SequenceText where {0}.SequenceUnmapped(V)", "V"),
			("a restriction on two columns", "{0}.SequenceGroup where {0}.SequenceUnmapped(V)", "S, ID"),
			("a restriction on a Guid", "{0}.SequenceGuid where {0}.SequenceUnmapped(V)", "G"),
			("a restriction on an Integer", "{0}.SequenceInteger where {0}.SequenceUnmapped(V)", "I"),
			("add", "{0}.SequenceText add {{ {0}.SequenceUnmapped(V) B }}", "S"),
			("add, by the column it adds", "{0}.SequenceText add {{ {0}.SequenceUnmapped(V) B }}", "B, S"),
			("adorn", "({0}.SequenceText where {0}.SequenceUnmapped(V)) adorn {{ V tags {{ Frontend.Title = 'V' }} }}", "S"),
			("rename", "({0}.SequenceText where {0}.SequenceUnmapped(V)) rename Main", "Main.S"),
			("rename that keeps a name", "({0}.SequenceText where {0}.SequenceUnmapped(V)) rename {{ S S, V W }}", "S"),
			("rename that exchanges two names", "({0}.SequenceGroup where {0}.SequenceUnmapped(V)) rename {{ ID V, V ID }}", "S, V"),
			("a left join", "{0}.SequenceText left join {0}.OuterText", "S"),
			("a left join, filtered and renamed", "(({0}.SequenceText where {0}.SequenceUnmapped(V)) left join {0}.OuterText) rename Main", "Main.S"),
			("over", "({0}.SequenceGroup where {0}.SequenceUnmapped(V)) over {{ S, ID }}", "S, ID"),
			("remove", "({0}.SequenceGroup where {0}.SequenceUnmapped(V)) remove {{ V }}", "S, ID"),
			("a join", "{0}.SequenceText join {0}.OuterText", "S"),
			("a range", "{0}.SequenceText where S >= {0}.OuterText['Banana'].S", "S"),
			("a view", "{0}.SequenceView", "S"),
			("a view of a view", "{0}.SequenceOuterView", "S")
		];

		/// <summary>Rows the engine filters out of a table the device sorted, with the filter written in the list's own expression.</summary>
		private const string WrittenInPlace = "{0}.SequenceText where {0}.SequenceUnmapped(V)";

		/// <summary>The same rows read another way. A list over any of these has to show the sequence <see cref="WrittenInPlace"/> has.</summary>
		/// <remarks>
		/// This tells a list the device filters and sorts, which opens at once, from one that is read whole into a copy when it
		/// is opened. The walks cannot, because each of the two keeps one sequence: the database's, and D4's.
		/// </remarks>
		private static readonly string[] SameRows =
		[
			"{0}.SequenceView",
			"{0}.SequenceOuterView",
			"(" + WrittenInPlace + ") over {{ S }}",
			"(" + WrittenInPlace + ") remove {{ V }}"
		];

		/// <summary>
		/// The same, over a column that can be nil, with the whole of the clause that orders the cursor. A browse an application
		/// wrote leaves out its nil rows unless its order includes them; an order by leaves out none.
		/// </summary>
		private static readonly (string What, string Expression, string Clause, string Omitted)[] NilQuestions =
		[
			("a restriction on a nilable column", "{0}.SequenceNil where {0}.SequenceUnmapped(V)", "browse by {{ G, S }}", "IsNil(S)"),
			("a restriction on a nilable column, nils included", "{0}.SequenceNil where {0}.SequenceUnmapped(V)", "browse by {{ G, S asc include nil }}", "false"),
			("over, on a nilable column", "({0}.SequenceNil where {0}.SequenceUnmapped(V)) over {{ G, S }}", "browse by {{ G, S }}", "IsNil(S)"),
			("over, on a nilable column, nils included", "({0}.SequenceNil where {0}.SequenceUnmapped(V)) over {{ G, S }}", "browse by {{ G, S asc include nil }}", "false"),
			("order by, on a nilable column", "{0}.SequenceNil", "order by {{ S }}", "false"),
			("order by, completed with a nilable key column", "{0}.SequenceNil", "order by {{ G }}", "false"),
			("order by, over an outer join", "{0}.SequenceInteger left join ({0}.SequenceNil {{ G I, S }})", "order by {{ V }}", "false")
		];

		private const string NilCreation =
			"create table SequenceNil in {1} {{ G : Integer, S : String {{ nil }}, V : Integer, key {{ G, S }} }}; " +
			"insert table {{ row {{ 1 G, 'apple' S, 1 V }}, row {{ 1 G, 'Banana' S, 2 V }}, row {{ 1 G, nil as String S, 3 V }}, " +
			"row {{ 2 G, nil as String S, 4 V }}, row {{ 2 G, 'cherry' S, 5 V }}, row {{ 2 G, 'Date' S, 6 V }} }} into SequenceNil;";

		/// <summary>
		/// Creates the tables, walks a cursor over every question in every direction, and answers a line for each question with
		/// a walk that did not keep to its sequence, for each list whose sequence is not that of the same rows written in place,
		/// and for each right that was not checked as it should be. Everything created is dropped on every path.
		/// </summary>
		/// <param name="deviceUser">Answers the D4 that gives a user, by its ID, the login the device connects with.</param>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName, Func<string, string> deviceUser)
		{
			var disagreements = new List<string>();
			instance.ExecuteScript(DeviceSequenceProbe.Creation(libraryName, deviceName));
			try
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}'); create view SequenceView SequenceText where SequenceUnmapped(V); create view SequenceOuterView SequenceView add {{ V * 2 W }}; " + NilCreation, libraryName, deviceName));
				try
				{
					foreach (var question in Questions.Select(q => (q.What, q.Expression, Clause: q.BrowseBy == null ? "" : "browse by {{ " + q.BrowseBy + " }}", Omitted: "false")).Concat(NilQuestions))
					{
						var broken = new List<string>();
						Ask(instance, broken, String.Format(question.Expression, libraryName), String.Format(question.Clause), question.Omitted);
						if (broken.Count > 0)
						{
							disagreements.Add(String.Format("{0}: {1}", question.What, String.Join(" ", broken)));
							// Written out as well, because the failed assertion shows only the first ten.
							TestContext.Out.WriteLine(disagreements[disagreements.Count - 1]);
						}
					}
					CompareSequences(instance, libraryName, disagreements);
					CheckRights(instance, libraryName, deviceName, deviceUser, disagreements);
				}
				finally
				{
					instance.ExecuteScript(String.Format("SetLibrary('{0}'); drop view SequenceOuterView; drop view SequenceView; drop table SequenceNil;", libraryName));
				}
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(DeviceSequenceProbe.Removal(libraryName, deviceName));
			}
		}

		private static void CompareSequences(TestServerInstance instance, string libraryName, List<string> disagreements)
		{
			string expected = Sequence(instance, Engine.AdminUserID, String.Format(WrittenInPlace, libraryName));
			foreach (string sameRows in SameRows)
			{
				string expression = String.Format(sameRows, libraryName);
				string actual = Sequence(instance, Engine.AdminUserID, expression);
				if (actual != expected)
					disagreements.Add(String.Format("A list over {0} shows [{1}] where the same rows written in place show [{2}].", expression, actual, expected));
			}
		}

		/// <summary>
		/// Opens the list over the view, which others have compiled by then, as a user who may read the view and not the table, and
		/// as one who may not read the view.
		/// </summary>
		/// <remarks>The second run by the first user is the one that can take the plan that user's own first run left behind.</remarks>
		private static void CheckRights(TestServerInstance instance, string libraryName, string deviceName, Func<string, string> deviceUser, List<string> disagreements)
		{
			const string reader = "SequenceReader";
			const string stranger = "SequenceStranger";
			string view = String.Format("{0}.SequenceView", libraryName);

			void ExpectRefused(string userID, string expression, string right)
			{
				string answer = Sequence(instance, userID, expression);
				if (!answer.Contains(right))
					disagreements.Add(String.Format("{0} opened a list over {1} and got [{2}] where a refusal naming {3} is expected.", userID, expression, answer, right));
			}

			foreach (string userID in new[] { reader, stranger })
				instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}'); CreateUser('{1}', '{1}', ''); grant {{ Read }} on {2} to user \"{1}\"; {3}",
						libraryName,
						userID,
						deviceName,
						deviceUser(userID)
					)
				);
			try
			{
				instance.ExecuteScript(String.Format("grant {{ Select }} on {0} to user \"{1}\";", view, reader));

				string expected = Sequence(instance, Engine.AdminUserID, view);
				for (int run = 1; run <= 2; run++)
				{
					string actual = Sequence(instance, reader, view);
					if (actual != expected)
						disagreements.Add(String.Format("{0} opened a list over {1} and got [{2}] in run {3}, where [{4}] is expected.", reader, view, actual, run, expected));
				}
				ExpectRefused(stranger, view, "SequenceViewSelect");
				ExpectRefused(reader, String.Format(WrittenInPlace, libraryName), "SequenceTextSelect");
			}
			finally
			{
				foreach (string userID in new[] { reader, stranger })
					instance.ExecuteScript(String.Format("DropUser('{0}');", userID));
			}
		}

		/// <summary>The text column of every row of a list ordered by it, in the order the user sees them, or the error that opening the list raised.</summary>
		private static string Sequence(TestServerInstance instance, string userID, string expression)
		{
			var rows = new List<string>();
			try
			{
				UseCursor
				(
					instance,
					userID,
					expression,
					"browse by { S }",
					cursor =>
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								rows.Add((string)row["S"]);
					}
				);
			}
			catch (Exception exception)
			{
				return FrontendFixture.FlattenMessages(exception);
			}
			return String.Join(" | ", rows);
		}

		private static void Ask(TestServerInstance instance, List<string> broken, string expression, string clause, string omitted)
		{
			try
			{
				UseCursor
				(
					instance,
					Engine.AdminUserID,
					expression,
					clause,
					cursor => Walk(cursor, Convert.ToInt32(instance.Evaluate(String.Format("Count(({0}) where not ({1}))", expression, omitted))), broken)
				);
			}
			catch (Exception exception)
			{
				broken.Add(String.Format("Raised \"{0}\".", FrontendFixture.FlattenMessages(exception)));
			}
		}

		/// <summary>Opens a cursor that moves both ways and searches, on a session of the user's own.</summary>
		private static void UseCursor(TestServerInstance instance, string userID, string expression, string clause, Action<IServerCursor> use)
		{
			IServerSession session = instance.Server.Connect(new SessionInfo(userID, ""));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor = process.OpenCursor(String.Format("select ({0}) {1} {2}", expression, clause, Capabilities), null);
					try
					{
						use(cursor);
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
		}

		private static void Walk(IServerCursor cursor, int rowCount, List<string> broken)
		{
			void Expect(string walk, IEnumerable<string> expected, IEnumerable<string> actual)
			{
				string expectedText = String.Join(" | ", expected);
				string actualText = String.Join(" | ", actual);
				if (expectedText != actualText)
					broken.Add(String.Format("{0} gave [{1}] where [{2}] is expected.", walk, actualText, expectedText));
			}

			// Searches by the first of the order's columns alone, as the incremental search of a grid does.
			void ExpectNearest(IRow key, int value, string expected)
			{
				var rowType = new Schema.RowType();
				rowType.Columns.Add(key.DataType.Columns[0].Copy());
				using (var partialKey = new Row(key.Manager, rowType))
				{
					partialKey[0] = value;
					cursor.FindNearest(partialKey);
				}
				Expect("FindNearest " + value, new[] { expected }, new[] { cursor.EOF() ? "the end" : Current(cursor) });
			}

			var keys = new List<IRow>();
			try
			{
				var sequence = new List<string>();
				while (cursor.Next())
				{
					sequence.Add(Current(cursor));
					keys.Add(cursor.GetKey());
				}
				if ((sequence.Count != rowCount) || (sequence.Distinct().Count() != rowCount))
					broken.Add(String.Format("Next from the start gave [{0}] where {1} different rows are expected.", String.Join(" | ", sequence), rowCount));

				var reversed = Enumerable.Reverse(sequence).ToList();
				Expect("Prior after Next had passed the last row", reversed, Rest(cursor, cursor.Prior));
				cursor.Last();
				Expect("Prior after Last", reversed, Rest(cursor, cursor.Prior));

				for (int index = 0; index < keys.Count; index++)
				{
					string row = String.Format("the row [{0}]", sequence[index]);
					if (keys[index][0] is int)
						ExpectNearest(keys[index], (int)keys[index][0], sequence[keys.FindIndex(k => Equals(k[0], keys[index][0]))]);
					foreach (bool forward in new[] { true, false })
						if (!cursor.FindKey(keys[index]))
							broken.Add(String.Format("FindKey did not find {0}.", row));
						else
						{
							Expect("FindKey", new[] { sequence[index] }, new[] { Current(cursor) });
							if (forward)
								Expect("Next from " + row, sequence.Skip(index + 1), Rest(cursor, cursor.Next));
							else
								Expect("Prior from " + row, reversed.Skip(keys.Count - index), Rest(cursor, cursor.Prior));
						}
				}

				// The engine and the database agree about an Integer, so where such a search has to land can be stated.
				if ((keys.Count > 0) && (keys[keys.Count - 1][0] is int))
					ExpectNearest(keys[keys.Count - 1], (int)keys[keys.Count - 1][0] + 1, "the end");
			}
			finally
			{
				foreach (IRow key in keys)
					key.Dispose();
			}
		}

		private static List<string> Rest(IServerCursor cursor, Func<bool> move)
		{
			var rows = new List<string>();
			while (move())
				rows.Add(Current(cursor));
			return rows;
		}

		private static string Current(IServerCursor cursor)
		{
			using (IRow row = cursor.Select())
				return String.Join(" ", Enumerable.Range(0, row.DataType.Columns.Count).Select(index => row.HasValue(index) ? row[index].ToString() : "nil"));
		}
	}
}
