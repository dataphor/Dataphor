/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Runtime;
using D4 = Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The live device fixtures' check that an expression the engine evaluates over a value the device has not fetched yet has
	/// the answer the text in the database gives, and that reading rows leaves no stream behind.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A device puts a handle in the row in place of the value of a column tagged Storage.Deferred, which adopting a table does
	/// to every text column. An operator the engine implements was given the handle and failed with an invalid cast, and each
	/// handle stayed registered until the process that read the row ended (K84 and K85 in docs/modernization-plan/known-defects.md).
	/// </para>
	/// <para>
	/// The rows are written by the server, from the text this class works its own answers out from: a long one that is not
	/// ASCII, an empty one and a null. Each question is asked of a row a loop has already read, so the engine has to answer it.
	/// </para>
	/// </remarks>
	public static class DeviceDeferredReadProbe
	{
		private const string TextTableName = "deferredreadtest";
		private const string BinaryTableName = "LargeBinary";

		/// <summary>What the long text repeats, and how often: 100,000 characters.</summary>
		private const string Repeated = "caf\u00e9 \u20ac\u017e.";
		private const int Repetitions = 12500;

		/// <summary>Each question as D4 over the text, which {0} names and is a String or nil, and its answer for a text that is there.</summary>
		private static readonly (string Question, Func<string, string> Answer)[] Questions =
		[
			("{0}.Value", text => text),
			("{0}.Value + '!'", text => text + "!"),
			("Upper({0}.Value)", text => text.ToUpper()),
			("ToString(Length({0}))", text => text.Length.ToString()),
			("SubString({0}, 0, 4)", text => text.Substring(0, Math.Min(4, text.Length))),
			("ToString({0}.Value = '')", text => text == "" ? "true" : "false"),
			("GenericToString({0})", text => text)
		];

		/// <summary>
		/// Each way the text of a row already read is given back to the database, over the table {0}, its columns {1} and {2}, the
		/// device {3} and the table's name in the database {4}. Each leaves the long text as its answer.
		/// </summary>
		private static readonly string[] GivenToTheDevice =
		[
			"var LRow := {0}[1 by {{ {1} }}]; insert row {{ 11 {1}, LRow.{2} {2} }} into {0}; AAnswer := {0}[11 by {{ {1} }}].{2}.Value; delete {0} where {1} = 11;",
			"var LRow := {0}[1 by {{ {1} }}]; insert row {{ 12 {1} }} into {0}; update {0} set {{ {2} := LRow.{2} }} where {1} = 12; AAnswer := {0}[12 by {{ {1} }}].{2}.Value; delete {0} where {1} = 12;",
			"var LRow := {0}[1 by {{ {1} }}]; AAnswer := {0}[1 by {{ {1} }}].{2}.Value; if not exists({0} where {1} < Length(LRow.{2})) then AAnswer := 'no row was found';",
			"var LRow := {0}[1 by {{ {1} }}]; insert row {{ 13 {1} }} into {0}; SQLDevice.SQLExecute(Name('{3}'), 'update {4} set note = @ANote where id = 13', row {{ LRow.{2} ANote }}); AAnswer := {0}[13 by {{ {1} }}].{2}.Value; delete {0} where {1} = 13;"
		];

		/// <summary>
		/// Asks every question of an adopted table, and answers a line for each whose answer was wrong or that left a stream behind.
		/// </summary>
		/// <param name="executeOnTheServer">Runs a statement on the device's database without going through the device.</param>
		/// <param name="textType">The database's type for a large text.</param>
		/// <param name="repeatedText">The database's expression for a text, {0}, repeated {1} times.</param>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName, Action<string> executeOnTheServer, string textType, string repeatedText)
		{
			string longText = String.Concat(Enumerable.Repeat(Repeated, Repetitions));
			string[] texts = [longText, "", null];
			executeOnTheServer(String.Format("create table {0} (id integer not null primary key, note {1} null)", TextTableName, textType));
			try
			{
				executeOnTheServer(String.Format("insert into {0} values (1, {1})", TextTableName, String.Format(repeatedText, Repeated, Repetitions)));
				executeOnTheServer(String.Format("insert into {0} values (2, '')", TextTableName));
				executeOnTheServer(String.Format("insert into {0} values (3, null)", TextTableName));
				instance.ExecuteScript(String.Format("SetLibrary('{0}'); Reconcile('{0}.{1}', '{2}');", libraryName, deviceName, TextTableName));

				Schema.BaseTableVar table = instance.Server.Catalog.OfType<Schema.BaseTableVar>().Single(tableVar => StorageName(tableVar) == TextTableName);
				Schema.TableVarColumn id = table.Columns.Cast<Schema.TableVarColumn>().Single(column => StorageName(column) == "id");
				Schema.TableVarColumn note = table.Columns.Cast<Schema.TableVarColumn>().Single(column => StorageName(column) == "note");
				Assert.That(D4.MetaData.GetTag(note.MetaData, "Storage.Deferred", "false"), Is.EqualTo("true"), "the device did not adopt the text column as one it reads deferred, so nothing here tests that.");

				var disagreements = new List<string>();
				foreach (var (question, answer) in Questions)
				{
					string expression = String.Format(question, "LRow." + note.Name);
					string expected = String.Concat(texts.Select(text => (text == null ? "<nil>" : answer(text)) + "|"));
					Ask
					(
						instance,
						libraryName,
						question,
						String.Format
						(
							"begin foreach var LRow in cursor({0} order by {{ {1} }}) do AAnswer := AAnswer + IfNil({2}, '<nil>') + '|'; end;",
							table.Name, id.Name, expression
						),
						expected,
						disagreements
					);
				}

				// The device reads the value too, where the row it came from gives it one to send to the database
				foreach (string script in GivenToTheDevice)
					Ask
					(
						instance,
						libraryName,
						script,
						"begin " + String.Format(script, table.Name, id.Name, note.Name, libraryName + "." + deviceName, TextTableName) + " end;",
						longText,
						disagreements
					);
				return disagreements;
			}
			finally
			{
				Schema.BaseTableVar table = instance.Server.Catalog.OfType<Schema.BaseTableVar>().SingleOrDefault(tableVar => StorageName(tableVar) == TextTableName);
				if (table != null)
					instance.ExecuteScript(String.Format("SetLibrary('{0}'); drop table {1};", libraryName, table.Name));
				else
					executeOnTheServer("drop table " + TextTableName);
			}
		}

		/// <summary>
		/// Reads a Binary the device fetches with its row but hands the engine as a stream, because it is long, by each way the
		/// device fills a row, and gives it back to the device as a parameter, and answers a line for each that failed or left a
		/// stream behind.
		/// </summary>
		public static List<string> LargeBinaryDisagreements(TestServerInstance instance, string libraryName, string deviceName)
		{
			const int length = 40000;
			instance.ExecuteScript
			(
				String.Format
				(
					"SetLibrary('{0}'); create table {1} in {2} {{ ID : Integer, B : Binary, key {{ ID }} }}; insert table {{ row {{ 1 ID, Binary('{3}') B }}, row {{ 2 ID, Binary('{3}') B }} }} into {1};",
					libraryName, BinaryTableName, deviceName, Convert.ToBase64String(new byte[length])
				)
			);
			try
			{
				var disagreements = new List<string>();
				foreach (string script in new[]
				{
					"foreach var LRow in cursor({0}) do AAnswer := AAnswer + ToString(Length(LRow.B)) + '|';",
					"var LRow := {0}[1 by {{ ID }}]; AAnswer := ToString(Length(LRow.B)) + '|'; LRow := {0}[2 by {{ ID }}]; AAnswer := AAnswer + ToString(Length(LRow.B)) + '|';",
					"foreach var LRow in cursor(SQLDevice.SQLQuery(Name('{1}'), 'select * from \"{0}\"')) do AAnswer := AAnswer + ToString(Length(LRow.B)) + '|';",
					"foreach var LRow in cursor({0}) do begin update {0} set {{ B := LRow.B }} where ID = LRow.ID; AAnswer := AAnswer + ToString(Length(LRow.B)) + '|'; end;"
				})
					Ask(instance, libraryName, script, "begin " + String.Format(script, BinaryTableName, libraryName + "." + deviceName) + " end;", length + "|" + length + "|", disagreements);
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}'); drop table {1};", libraryName, BinaryTableName));
			}
		}

		/// <summary>Runs one script that leaves its answer in AAnswer, and adds a line for an answer, an error or a stream it should not have left.</summary>
		private static void Ask(TestServerInstance instance, string libraryName, string question, string script, string expected, List<string> disagreements)
		{
			IServerSession session = instance.Connect();
			try
			{
				var process = (ServerProcess)session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					process.ExecuteScript(String.Format("SetLibrary('{0}');", libraryName));
					var answer = new DataParam("AAnswer", process.DataTypes.SystemString, Modifier.Var, "");
					int before = StreamCount(process);
					string found;
					try
					{
						process.Execute(script, new DataParams { answer });
						found = (string)answer.Value;
					}
					catch (Exception exception)
					{
						found = String.Format("raised \"{0}\"", FrontendFixture.FlattenMessages(exception));
					}
					int left = StreamCount(process) - before;

					if (found != expected)
						disagreements.Add(String.Format("{0}: the engine gave [{1}] where the text in the database gives [{2}].", question, Shortened(found), Shortened(expected)));
					if (left != 0)
						disagreements.Add(String.Format("{0}: left {1} streams behind.", question, left));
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

		private static int StreamCount(IServerProcess process)
		{
			return (int)process.Evaluate("StreamCount()", null).AsNative;
		}

		private static string StorageName(Schema.Object objectValue)
		{
			return D4.MetaData.GetTag(objectValue.MetaData, "Storage.Name", objectValue.Name);
		}

		private static string Shortened(string text)
		{
			return text.Length <= 200 ? text : String.Format("{0}... ({1} characters) ...{2}", text.Substring(0, 40), text.Length, text.Substring(text.Length - 40));
		}
	}
}
