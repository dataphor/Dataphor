/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Text;
using System.Text.Json;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// <c>dataphor d4 run</c> and <c>dataphor d4 eval</c> doing their job: over both connection shapes - a server that
	/// is already running, and an engine started inside the process - in both output formats, and over the result
	/// shapes that are boundaries in the code the commands call.
	/// </summary>
	/// <remarks>
	/// The commands are driven through the program's own entry point with the parser's output streams supplied, so that
	/// the exit code under test is the one an operator's script sees. The server the remote cases reach is hosted in
	/// this process on a reserved loopback port, so no case opens a port another machine can reach; the in-process
	/// cases each get a library and instance directory of their own under the run folder, because a running server
	/// writes into its library directory.
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: the in-process cases start engines in this process beside the hosted one (see the note on
	// TestServerInstance), and the fixture redirects the static instance directory for the whole of its run.
	public class CliD4CommandTest
	{
		private const string InstanceName = "CliD4Command";

		private HostedInstance _instance;

		/// <summary>This run's own instance list, which the in-process cases read in place of the machine's.</summary>
		private string _instanceListDirectory;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			// No listener: the command line below is handed the port outright, and a listener would take the machine-wide
			// listener port, which belongs to this machine's real instances.
			_instance = new HostedInstance(InstanceName, false, 0);
			try
			{
				// --in-process reads the instance list to find its instance; pointed at a folder of this run's own so
				// that no case here reads or writes %ProgramData%.
				_instanceListDirectory = TestEnvironment.NewDirectory("CliInstanceList");
				InstanceManager.InstanceDirectory = _instanceListDirectory;
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server is
				// already up by here.
				TearDownFixture();
				throw;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				// Cleared rather than put back: the property resolves the whole order rather than reporting what was
				// set, so there is no prior value to save.
				InstanceManager.InstanceDirectory = null;
				if (_instanceListDirectory != null)
				{
					TestEnvironment.TryDeleteDirectory(_instanceListDirectory);
					_instanceListDirectory = null;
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

		[Test]
		public void ARemoteRunExecutesAStatementAndAnExpressionReadsItBack()
		{
			Invocation created = Invoke(Remote("d4", "run", "--script", "create table CliRun { ID : Integer, Name : String { nil }, key { ID } }; insert row { 1 ID, 'John' Name } into CliRun; insert row { 2 ID } into CliRun;"));
			Assert.That(created.ExitCode, Is.EqualTo(ExitCode.Success), created.Diagnosis);

			Invocation read = Invoke(Remote("d4", "eval", "CliRun"));
			Assert.That(read.ExitCode, Is.EqualTo(ExitCode.Success), read.Diagnosis);

			// The padded-column shape ScriptExecutionUtility produces, which is what a person comparing this with
			// Dataphoria's results pane sees.
			Assert.That(read.Output, Does.Contain("ID"), read.Diagnosis);
			Assert.That(read.Output, Does.Contain("Name"), read.Diagnosis);
			Assert.That(read.Output, Does.Contain("John"), read.Diagnosis);
			Assert.That(read.Output, Does.Contain("---"), read.Diagnosis);
		}

		[Test]
		public void ARemoteEvalWritesTheValueAndNothingElse()
		{
			Invocation evaluated = Invoke(Remote("d4", "eval", "6 * 7"));

			Assert.That(evaluated.ExitCode, Is.EqualTo(ExitCode.Success), evaluated.Diagnosis);
			// eval supplies the select that makes a batch an expression, and asks for no status line, so the value is
			// the whole of standard output.
			Assert.That(evaluated.Output.Trim(), Is.EqualTo("42"), evaluated.Diagnosis);
			Assert.That(evaluated.Error, Is.Empty, evaluated.Diagnosis);
		}

		[Test]
		public void AnExpressionNamingAnObjectWhoseNameBeginsWithSelectIsEvaluated()
		{
			// An underscore continues a D4 identifier, so Select_Items begins with the keyword's six letters without
			// being the keyword, and eval has to supply the select for it as it does for any other expression. Without
			// that the batch is a statement whose value is discarded: nothing printed, a warning, and an exit code of 0
			// that says it worked. The kind the JSON format reports is the distinction itself.
			Invocation created = Invoke(Remote("d4", "run", "--script", "create table Select_Items { ID : Integer, key { ID } }; insert row { 7 ID } into Select_Items;"));
			Assert.That(created.ExitCode, Is.EqualTo(ExitCode.Success), created.Diagnosis);

			Invocation read = Invoke(Remote("d4", "eval", "Select_Items", "--output", "json"));

			Assert.That(read.ExitCode, Is.EqualTo(ExitCode.Success), read.Diagnosis);
			using (JsonDocument document = Parse(read))
			{
				JsonElement batch = document.RootElement.GetProperty("batches")[0];
				Assert.That(batch.GetProperty("kind").GetString(), Is.EqualTo("expression"), read.Diagnosis);
				Assert.That(ColumnNames(batch), Is.EqualTo(new string[] { "ID" }));
				Assert.That(batch.GetProperty("rowCount").GetInt32(), Is.EqualTo(1), read.Diagnosis);
			}
		}

		[Test]
		public void BothOutputFormatsStopAFailingScriptAtTheSameBatch()
		{
			// The two formats run the script through different code - the text one through ScriptExecutionUtility, the
			// JSON one through a batch walk of its own - and the one contract that has to hold across both is where a
			// failing script stops. The middle batch raises a run-time error, so the third must not run in either
			// format; nothing else in the suite would notice the two drifting apart.
			string[] script = new string[] { "d4", "run", "--script", "select 1; select 1 div 0; select 2;" };

			Invocation asJson = Invoke(Remote(Append(script, "--output", "json")));
			Assert.That(asJson.ExitCode, Is.EqualTo(ExitCode.Failure), asJson.Diagnosis);
			using (JsonDocument document = Parse(asJson))
			{
				JsonElement batches = document.RootElement.GetProperty("batches");
				Assert.That(batches.GetArrayLength(), Is.EqualTo(2), asJson.Diagnosis);
				Assert.That(batches[0].GetProperty("value").GetString(), Is.EqualTo("1"), asJson.Diagnosis);

				// The batch that failed is in the list with its index and nothing it produced.
				Assert.That(batches[1].TryGetProperty("value", out _), Is.False, asJson.Diagnosis);
				Assert.That(document.RootElement.GetProperty("errors")[0].GetProperty("batch").GetInt32(), Is.EqualTo(1), asJson.Diagnosis);
			}

			Invocation asText = Invoke(Remote(script));
			Assert.That(asText.ExitCode, Is.EqualTo(ExitCode.Failure), asText.Diagnosis);
			Assert.That(asText.Output, Does.Contain("1"), asText.Diagnosis);
			Assert.That(asText.Output, Does.Not.Contain("2"), "the third batch ran in the text format and not in the JSON one");
		}

		[Test]
		public void JsonOutputCarriesTheColumnsAndRowsOfATableResult()
		{
			Invocation created = Invoke(Remote("d4", "run", "--script", "create table CliJson { ID : Integer, Name : String { nil }, key { ID } }; insert row { 1 ID, 'John' Name } into CliJson; insert row { 2 ID } into CliJson;"));
			Assert.That(created.ExitCode, Is.EqualTo(ExitCode.Success), created.Diagnosis);

			Invocation read = Invoke(Remote("d4", "eval", "CliJson", "--output", "json"));
			Assert.That(read.ExitCode, Is.EqualTo(ExitCode.Success), read.Diagnosis);

			using (JsonDocument document = Parse(read))
			{
				JsonElement root = document.RootElement;
				Assert.That(root.GetProperty("succeeded").GetBoolean(), Is.True, read.Diagnosis);
				Assert.That(root.GetProperty("errors").GetArrayLength(), Is.EqualTo(0), read.Diagnosis);

				JsonElement batches = root.GetProperty("batches");
				Assert.That(batches.GetArrayLength(), Is.EqualTo(1), read.Diagnosis);
				JsonElement batch = batches[0];
				Assert.That(batch.GetProperty("kind").GetString(), Is.EqualTo("expression"));
				Assert.That(ColumnNames(batch), Is.EqualTo(new string[] { "ID", "Name" }));
				Assert.That(batch.GetProperty("rowCount").GetInt32(), Is.EqualTo(2));

				JsonElement rows = batch.GetProperty("rows");
				Assert.That(rows.GetArrayLength(), Is.EqualTo(2));
				Assert.That(rows[0][0].GetString(), Is.EqualTo("1"));
				Assert.That(rows[0][1].GetString(), Is.EqualTo("John"));

				// A column with no value is JSON null rather than the words the text format puts in its place.
				Assert.That(rows[1][1].ValueKind, Is.EqualTo(JsonValueKind.Null), read.Diagnosis);
			}
		}

		[Test]
		public void JsonOutputWritesAnEmptyColumnArrayForAResultThatHasNoColumns()
		{
			// ScriptExecutionUtility's own result builder indexes the first column's first row to make the header, so a
			// result with no columns is a boundary in the code these commands call. Both of D4's degenerate tables are
			// asked for: the one with a row and no columns, and the one with neither.
			Invocation withARow = Invoke(Remote("d4", "eval", "Libraries over { }", "--output", "json"));
			Assert.That(withARow.ExitCode, Is.EqualTo(ExitCode.Success), withARow.Diagnosis);
			using (JsonDocument document = Parse(withARow))
			{
				JsonElement batch = document.RootElement.GetProperty("batches")[0];
				Assert.That(batch.GetProperty("columns").GetArrayLength(), Is.EqualTo(0), withARow.Diagnosis);
				Assert.That(batch.GetProperty("rowCount").GetInt32(), Is.EqualTo(1), withARow.Diagnosis);
			}

			Invocation withNone = Invoke(Remote("d4", "eval", "table { }", "--output", "json"));
			Assert.That(withNone.ExitCode, Is.EqualTo(ExitCode.Success), withNone.Diagnosis);
			using (JsonDocument document = Parse(withNone))
			{
				JsonElement batch = document.RootElement.GetProperty("batches")[0];
				Assert.That(batch.GetProperty("columns").GetArrayLength(), Is.EqualTo(0), withNone.Diagnosis);
				Assert.That(batch.GetProperty("rows").GetArrayLength(), Is.EqualTo(0), withNone.Diagnosis);
			}
		}

		[Test]
		public void JsonOutputWritesAnEmptyRowArrayForAResultThatHasNoRows()
		{
			Invocation evaluated = Invoke(Remote("d4", "eval", "Libraries where false over { Name }", "--output", "json"));

			Assert.That(evaluated.ExitCode, Is.EqualTo(ExitCode.Success), evaluated.Diagnosis);
			using (JsonDocument document = Parse(evaluated))
			{
				JsonElement batch = document.RootElement.GetProperty("batches")[0];
				Assert.That(ColumnNames(batch), Is.EqualTo(new string[] { "Name" }));
				Assert.That(batch.GetProperty("rows").GetArrayLength(), Is.EqualTo(0), evaluated.Diagnosis);
				Assert.That(batch.GetProperty("rowCount").GetInt32(), Is.EqualTo(0), evaluated.Diagnosis);
			}
		}

		[Test]
		public void AScriptThatFailsExitsOneAndPutsTheErrorOnStandardError()
		{
			Invocation ran = Invoke(Remote("d4", "run", "--script", "select NoSuchThing;", "--output", "json"));

			Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Failure), ran.Diagnosis);
			Assert.That(ran.Error, Does.Contain("NoSuchThing"), ran.Diagnosis);
			using (JsonDocument document = Parse(ran))
			{
				JsonElement root = document.RootElement;
				Assert.That(root.GetProperty("succeeded").GetBoolean(), Is.False, ran.Diagnosis);
				JsonElement errors = root.GetProperty("errors");
				Assert.That(errors.GetArrayLength(), Is.EqualTo(1), ran.Diagnosis);
				Assert.That(errors[0].GetProperty("severity").GetString(), Is.EqualTo("error"));
				Assert.That(errors[0].GetProperty("batch").GetInt32(), Is.EqualTo(0));
				Assert.That(errors[0].GetProperty("message").GetString(), Does.Contain("NoSuchThing"));
			}
		}

		[Test]
		public void AScriptThatOnlyWarnsSucceeds()
		{
			// The one piece of branching logic in the exit-code decision: ScriptExecutionUtility.ContainsError is false
			// for a list holding only compiler warnings, so a script that warns and does what it was asked exits 0. A
			// bare expression as a statement is the warning the engine raises most readily.
			Invocation ran = Invoke(Remote("d4", "run", "--script", "1 + 1;", "--output", "json"));

			Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
			Assert.That(ran.Error, Is.Not.Empty, "the warning did not reach standard error");
			using (JsonDocument document = Parse(ran))
			{
				JsonElement root = document.RootElement;
				Assert.That(root.GetProperty("succeeded").GetBoolean(), Is.True, ran.Diagnosis);
				JsonElement errors = root.GetProperty("errors");
				Assert.That(errors.GetArrayLength(), Is.EqualTo(1), ran.Diagnosis);
				Assert.That(errors[0].GetProperty("severity").GetString(), Is.EqualTo("warning"), ran.Diagnosis);
			}
		}

		[Test]
		public void AScriptReadFromStandardInputRuns()
		{
			TextReader saved = Console.In;
			try
			{
				Console.SetIn(new StringReader("select 6 * 7;"));
				Invocation ran = Invoke(Remote("d4", "run", "-"));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("42"), ran.Diagnosis);
			}
			finally
			{
				Console.SetIn(saved);
			}
		}

		[Test]
		public void StandardInputThatIsAlreadyAtItsEndIsAnEmptyScript()
		{
			// An empty script must neither hang waiting for input nor be reported as a failure.
			TextReader saved = Console.In;
			try
			{
				Console.SetIn(new StringReader(String.Empty));
				Invocation ran = Invoke(Remote("d4", "run", "-", "--output", "json"));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				using (JsonDocument document = Parse(ran))
					Assert.That(document.RootElement.GetProperty("errors").GetArrayLength(), Is.EqualTo(0), ran.Diagnosis);
			}
			finally
			{
				Console.SetIn(saved);
			}
		}

		[Test]
		public void AScriptFileWithAByteOrderMarkRuns()
		{
			// Read with a plain StreamReader, as D4Runner reads one, so that a file that worked with D4Runner works
			// here: it detects the mark rather than compiling it as the first character of the script.
			string directory = TestEnvironment.NewDirectory("CliScriptFile");
			try
			{
				string path = Path.Combine(directory, "marked.d4");
				File.WriteAllText(path, "select 6 * 7;\r\n", new UTF8Encoding(true));

				Invocation ran = Invoke(Remote("d4", "run", path));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("42"), ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnInProcessEvalAnswersWithNoServerRunning()
		{
			string directory = NewInProcessDirectory("CliInProcessEval");
			try
			{
				Invocation evaluated = Invoke(InProcess(directory, "CliInProcessEval", "d4", "eval", "1 + 1"));

				Assert.That(evaluated.ExitCode, Is.EqualTo(ExitCode.Success), evaluated.Diagnosis);
				Assert.That(evaluated.Output.Trim(), Is.EqualTo("2"), evaluated.Diagnosis);
				Assert.That(Directory.Exists(Path.Combine(directory, TestServerInstance.InstanceFolderName)), Is.True, "the engine did not write its instance folder, so it was not configured from the command line");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AnInProcessEngineIsStoppedAfterAScriptThatFails()
		{
			// A server left running holds its catalog store file open, and the next run then fails to start, so the
			// error path has to stop it as surely as the success path does. Deleting the instance folder is what proves
			// the file was released; on Windows an open file cannot be deleted.
			string directory = NewInProcessDirectory("CliInProcessError");
			try
			{
				Invocation ran = Invoke(InProcess(directory, "CliInProcessError", "d4", "run", "--script", "select NoSuchThing;"));

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Failure), ran.Diagnosis);
				Assert.That(ran.Error, Does.Contain("NoSuchThing"), ran.Diagnosis);

				string instanceDirectory = Path.Combine(directory, TestServerInstance.InstanceFolderName);
				Assert.That(Directory.Exists(instanceDirectory), Is.True, "the engine never started, so this case proves nothing about stopping it");
				Assert.DoesNotThrow(() => Directory.Delete(instanceDirectory, true), "the catalog store is still open, so the engine was left running");
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>A run folder with the empty library directory an in-process engine needs.</summary>
		/// <remarks>
		/// The engine requires a library directory and writes into it - it creates General there - so it is never
		/// pointed at the runtime layout or the repository. No library is copied: System is built in.
		/// </remarks>
		private static string NewInProcessDirectory(string name)
		{
			string result = TestEnvironment.NewDirectory(name);
			TestEnvironment.CopyLibraries(Path.Combine(result, TestServerInstance.LibrariesFolderName), new string[0]);
			return result;
		}

		/// <summary><paramref name="args"/> with <paramref name="more"/> after it.</summary>
		private static string[] Append(string[] args, params string[] more)
		{
			List<string> result = new List<string>(args);
			result.AddRange(more);
			return result.ToArray();
		}

		/// <summary>The given command line with the switches that reach the hosted server appended.</summary>
		private string[] Remote(params string[] args)
		{
			List<string> result = new List<string>(args);
			result.Add("--host");
			result.Add(HostedInstance.LoopbackAddress);
			result.Add("--instance");
			result.Add(_instance.InstanceName);
			// Given, so that the client builds the service URI from it rather than asking a listener where the instance
			// is; this instance serves no listener.
			result.Add("--port");
			result.Add(_instance.PortNumber.ToString());
			return result.ToArray();
		}

		/// <summary>The given command line with the switches that start an engine over <paramref name="directory"/> appended.</summary>
		private static string[] InProcess(string directory, string instanceName, params string[] args)
		{
			List<string> result = new List<string>(args);
			result.Add("--in-process");
			result.Add("--instance");
			result.Add(instanceName);
			result.Add("--library-directory");
			result.Add(Path.Combine(directory, TestServerInstance.LibrariesFolderName));
			result.Add("--instance-directory");
			result.Add(Path.Combine(directory, TestServerInstance.InstanceFolderName));
			return result.ToArray();
		}

		/// <summary>What one run of the program produced.</summary>
		private sealed class Invocation
		{
			public int ExitCode;
			public string Output;
			public string Error;
			public string CommandLine;

			/// <summary>What to put in a failing assertion: the command line, and both streams.</summary>
			public string Diagnosis
			{
				get { return String.Format("dataphor {0}\r\nexit code {1}\r\nstandard output:\r\n{2}\r\nstandard error:\r\n{3}", CommandLine, ExitCode, Output, Error); }
			}
		}

		/// <summary>
		/// Runs the program's entry point with the parser's output streams supplied, so that the exit code under test is
		/// the one an operator's script sees and nothing has to redirect the console.
		/// </summary>
		private static Invocation Invoke(string[] args)
		{
			StringWriter output = new StringWriter();
			StringWriter error = new StringWriter();
			InvocationConfiguration configuration = new InvocationConfiguration();
			configuration.Output = output;
			configuration.Error = error;

			Invocation result = new Invocation();
			result.CommandLine = String.Join(" ", args);
			result.ExitCode = Program.Run(args, configuration);
			result.Output = output.ToString();
			result.Error = error.ToString();
			return result;
		}

		private static JsonDocument Parse(Invocation invocation)
		{
			// Standard output carries the one object and nothing else, which is the whole point of the format.
			return JsonDocument.Parse(invocation.Output);
		}

		private static string[] ColumnNames(JsonElement batch)
		{
			JsonElement columns = batch.GetProperty("columns");
			string[] result = new string[columns.GetArrayLength()];
			for (int index = 0; index < result.Length; index++)
				result[index] = columns[index].GetString();
			return result;
		}
	}
}
