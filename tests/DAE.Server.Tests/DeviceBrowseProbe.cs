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
	/// sequence whichever way it is read and wherever the reading starts.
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
			("a join", "{0}.SequenceText join {0}.OuterText", "S"),
			("a range", "{0}.SequenceText where S >= {0}.OuterText['Banana'].S", "S"),
			("a view", "{0}.SequenceView", "S")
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
		/// a walk that did not keep to its sequence. Everything created is dropped on every path.
		/// </summary>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName)
		{
			var disagreements = new List<string>();
			instance.ExecuteScript(DeviceSequenceProbe.Creation(libraryName, deviceName));
			try
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}'); create view SequenceView SequenceText where SequenceUnmapped(V); " + NilCreation, libraryName, deviceName));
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
				}
				finally
				{
					instance.ExecuteScript(String.Format("SetLibrary('{0}'); drop view SequenceView; drop table SequenceNil;", libraryName));
				}
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(DeviceSequenceProbe.Removal(libraryName, deviceName));
			}
		}

		private static void Ask(TestServerInstance instance, List<string> broken, string expression, string clause, string omitted)
		{
			IServerSession session = instance.Connect();
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					IServerCursor cursor = process.OpenCursor(String.Format("select ({0}) {1} {2}", expression, clause, Capabilities), null);
					try
					{
						Walk(cursor, Convert.ToInt32(instance.Evaluate(String.Format("Count(({0}) where not ({1}))", expression, omitted))), broken);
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
			catch (Exception exception)
			{
				broken.Add(String.Format("Raised \"{0}\".", FrontendFixture.FlattenMessages(exception)));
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
