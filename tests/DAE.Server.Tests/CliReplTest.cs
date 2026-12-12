/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// <c>dataphor d4 repl</c> in its three parts: the rule that decides when what has been typed is a whole
	/// submission, the line reader a person types at, and the prompt itself against an engine in this process.
	/// </summary>
	/// <remarks>
	/// The first two groups need neither a server nor a console: the rule is a function over a string, and the reader
	/// takes its key presses from a seam. The third drives the program's own entry point with a script in front of
	/// standard input, which is the fallback a session with no console uses, because a test host has no keyboard to
	/// type at.
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: the end-to-end cases start engines in this process and the fixture redirects both the
	// static instance directory and the console's standard input for the whole of its run.
	public class CliReplTest
	{
		/// <summary>This run's own instance list, which the in-process cases read in place of the machine's.</summary>
		private string _instanceListDirectory;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			_instanceListDirectory = TestEnvironment.NewDirectory("CliReplInstanceList");
			InstanceManager.InstanceDirectory = _instanceListDirectory;
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			// Cleared rather than put back: the property resolves the whole order rather than reporting what was set,
			// so there is no prior value to save.
			InstanceManager.InstanceDirectory = null;
			if (_instanceListDirectory != null)
			{
				TestEnvironment.TryDeleteDirectory(_instanceListDirectory);
				_instanceListDirectory = null;
			}
		}

		// The completeness rule: the branching logic this command adds, over strings alone.

		[Test]
		public void ASubmissionEndsAtASemicolonThatIsNotInAStringOrAComment()
		{
			// The plain cases.
			Assert.That(D4Submission.IsComplete("select 1;"), Is.True);
			Assert.That(D4Submission.IsComplete("select 1"), Is.False);
			Assert.That(D4Submission.IsComplete("select 1; select 2"), Is.False);

			// The two cases the rule exists for: a semicolon inside a string constant and one inside a comment are not
			// terminators, and a semicolon that follows them is.
			Assert.That(D4Submission.IsComplete("select 'a;b'"), Is.False);
			Assert.That(D4Submission.IsComplete("select 'a;b';"), Is.True);
			Assert.That(D4Submission.IsComplete("/* ; "), Is.False);
			Assert.That(D4Submission.IsComplete("/* ; */ select 1;"), Is.True);
			Assert.That(D4Submission.IsComplete("// ;"), Is.True, "a line comment - D4 spells one //, not -- - holds no token, so there is nothing to wait for");

			// Mid-token: the two lexer errors that mean more text is coming.
			Assert.That(D4Submission.IsComplete("select 'abc"), Is.False);

			// Any other lexer error is a real one, and the submission goes to the compiler, which reports it with a
			// line and a position.
			Assert.That(D4Submission.IsComplete("select #1"), Is.True);
		}

		[Test]
		public void AnEmptyOrCommentOnlySubmissionRunsNothing()
		{
			Assert.That(D4Submission.HasNothingToRun(String.Empty), Is.True);
			Assert.That(D4Submission.HasNothingToRun("   \r\n\t"), Is.True);
			Assert.That(D4Submission.HasNothingToRun("// a line comment"), Is.True);
			Assert.That(D4Submission.HasNothingToRun("/* a block comment */"), Is.True);
			Assert.That(D4Submission.HasNothingToRun("select 1;"), Is.False);
		}

		// The line reader, over an injected sequence of key presses.

		[Test]
		public void TheReaderEditsTheLineAndRecallsASubmittedOne()
		{
			StringWriter drawing = new StringWriter();
			Keys keys = new Keys();
			LineReader reader = new LineReader(keys, drawing);

			keys.Type("abc");
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadLine("> ").Text, Is.EqualTo("abc"));
			reader.Remember("abc" + Environment.NewLine);

			// Type xyz, move back two, insert Q, delete what the cursor is on: x Q z.
			keys.Type("xyz");
			keys.Press(ConsoleKey.LeftArrow);
			keys.Press(ConsoleKey.LeftArrow);
			keys.Type("Q");
			keys.Press(ConsoleKey.Delete);
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadLine("> ").Text, Is.EqualTo("xQz"));

			// Up recalls the submitted buffer as a line to edit - of one line, which is what most submissions are -
			// and Home and Backspace and End leave it as it is, and Enter returns it.
			keys.Press(ConsoleKey.UpArrow);
			keys.Press(ConsoleKey.Home);
			keys.Press(ConsoleKey.Backspace);
			keys.Press(ConsoleKey.End);
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadLine("> ").Text, Is.EqualTo("abc"));

			// Escape clears what has been typed rather than returning it.
			keys.Type("to be forgotten");
			keys.Press(ConsoleKey.Escape);
			keys.Type("kept");
			keys.Press(ConsoleKey.Enter);
			Assert.That(reader.ReadLine("> ").Text, Is.EqualTo("kept"));
		}

		[Test]
		public void RecallOfASubmissionOfSeveralLinesComesBackAsTheBufferRatherThanALineToEdit()
		{
			StringWriter drawing = new StringWriter();
			Keys keys = new Keys();
			LineReader reader = new LineReader(keys, drawing);

			string submitted = "create table T" + Environment.NewLine + "{ I : Integer, key { I } };" + Environment.NewLine;
			reader.Remember(submitted);

			keys.Press(ConsoleKey.UpArrow);
			Line recalled = reader.ReadLine("> ");

			// Returned without waiting for Enter, and as the buffer being built: several lines cannot be edited as one
			// console line, so the prompt loads them and the operator submits or discards them from there.
			Assert.That(recalled.Kind, Is.EqualTo(LineKind.Recalled));
			Assert.That(recalled.Text, Is.EqualTo(submitted.TrimEnd('\r', '\n')));
			Assert.That(drawing.ToString(), Does.Contain("create table T"), "the recalled buffer was not shown, so the operator cannot see what they are about to run");
		}

		[Test]
		public void CtrlCAbandonsTheLineAndCtrlZEndsTheInput()
		{
			StringWriter drawing = new StringWriter();
			Keys keys = new Keys();
			LineReader reader = new LineReader(keys, drawing);

			keys.Type("half a statement");
			keys.Control(ConsoleKey.C);
			Line abandoned = reader.ReadLine("> ");
			Assert.That(abandoned.Kind, Is.EqualTo(LineKind.Abandoned));
			Assert.That(abandoned.Text, Is.Empty);

			keys.Control(ConsoleKey.Z);
			Assert.That(reader.ReadLine("> ").Kind, Is.EqualTo(LineKind.EndOfInput));
		}

		// The prompt itself, against an engine in this process, with a script in front of standard input.

		[Test]
		public void APipedSessionRunsEachSubmissionAndEndsAtTheEndOfTheInput()
		{
			string directory = NewInProcessDirectory("CliReplPiped");
			try
			{
				Invocation ran =
					Invoke
					(
						directory,
						"CliReplPiped",
						"create table ReplTable { ID : Integer, key { ID } };",
						"insert row { 7 ID } into ReplTable;",
						"select ReplTable;",
						// A script's last statement needs no terminator, as it needs none given to d4 run: the end of
						// the input runs what is left rather than dropping it.
						"select 6 * 7"
					);

				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), ran.Diagnosis);
				// One session and one process for the whole prompt is what makes this work: the table created by the
				// first submission is there for the third.
				Assert.That(ran.Output, Does.Contain("ID"), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("7"), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("42"), "the statement the script ended on without a terminator did not run: " + ran.Diagnosis);
				// No prompt and no banner where there is nobody to read them: what a piped session writes is read by
				// another program.
				Assert.That(ran.Output, Does.Not.Contain("dataphor ("), ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void AD4ErrorDoesNotEndTheSession()
		{
			// The behaviour that distinguishes a prompt from a script runner, and the one most easily lost by reusing
			// d4 run's error path, which exits.
			string directory = NewInProcessDirectory("CliReplError");
			try
			{
				Invocation ran =
					Invoke
					(
						directory,
						"CliReplError",
						"select NoSuchThing;",
						"create table ReplAfterError { ID : Integer, key { ID } };",
						"select 6 * 7;"
					);

				Assert.That(ran.Error, Does.Contain("NoSuchThing"), ran.Diagnosis);
				Assert.That(ran.Output, Does.Contain("42"), "the submissions after the error did not run, so the error ended the session: " + ran.Diagnosis);
				Assert.That(ran.ExitCode, Is.EqualTo(ExitCode.Success), "a prompt that ended normally succeeds whatever a submission did: " + ran.Diagnosis);
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		[Test]
		public void LeavingWithATransactionOpenRollsItBack()
		{
			string directory = NewInProcessDirectory("CliReplTransaction");
			try
			{
				// BeginTransaction() alone does not leave a transaction open across submissions: the engine wraps each
				// statement in an implicit transaction and EndTransactionalCall commits back down to the depth the
				// statement started at, so a standalone BeginTransaction() is committed the moment its own statement
				// ends. SetUseImplicitTransactions(false) is what stops that, each submission then being a statement
				// the engine opens no transaction of its own for, so the next BeginTransaction() is the prompt's to end.
				Invocation left =
					Invoke
					(
						directory,
						"CliReplTransaction",
						"SetUseImplicitTransactions(false);",
						"BeginTransaction();",
						"create table ReplInTransaction { ID : Integer, key { ID } };",
						"\\q"
					);

				Assert.That(left.ExitCode, Is.EqualTo(ExitCode.Success), left.Diagnosis);
				Assert.That(left.Error, Does.Contain("rolls it back"), "leaving said nothing about the open transaction: " + left.Diagnosis);

				// A fresh connection to the same instance: the table created inside the uncommitted transaction is not
				// there, so stopping the process rolled the transaction back rather than committing it.
				Invocation read =
					Invoke
					(
						directory,
						"CliReplTransaction",
						"select ReplInTransaction;"
					);

				Assert.That(read.Error, Does.Contain("ReplInTransaction"), "the table outlived the transaction it was created in: " + read.Diagnosis);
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

		/// <summary>What one run of the prompt produced.</summary>
		private sealed class Invocation
		{
			public int ExitCode;
			public string Output;
			public string Error;
			public string Script;

			/// <summary>What to put in a failing assertion: what was typed, and both streams.</summary>
			public string Diagnosis
			{
				get { return String.Format("typed:\r\n{0}\r\nexit code {1}\r\nstandard output:\r\n{2}\r\nstandard error:\r\n{3}", Script, ExitCode, Output, Error); }
			}
		}

		/// <summary>
		/// Runs <c>dataphor d4 repl</c> against an engine over <paramref name="directory"/>, with
		/// <paramref name="typed"/> in front of standard input, one line each.
		/// </summary>
		private static Invocation Invoke(string directory, string instanceName, params string[] typed)
		{
			Assert.That
			(
				Console.IsInputRedirected,
				Is.True,
				"the prompt reads keys from the console where standard input is not redirected, and there is no keyboard"
					+ " to type at here; run this fixture under a host whose standard input is a pipe"
			);

			List<string> args = new List<string>(new string[] { "d4", "repl" });
			args.Add("--in-process");
			args.Add("--instance");
			args.Add(instanceName);
			args.Add("--library-directory");
			args.Add(Path.Combine(directory, TestServerInstance.LibrariesFolderName));
			args.Add("--instance-directory");
			args.Add(Path.Combine(directory, TestServerInstance.InstanceFolderName));

			string script = String.Join(Environment.NewLine, typed) + Environment.NewLine;

			StringWriter output = new StringWriter();
			StringWriter error = new StringWriter();
			InvocationConfiguration configuration = new InvocationConfiguration();
			configuration.Output = output;
			configuration.Error = error;

			Invocation result = new Invocation();
			result.Script = script;
			TextReader saved = Console.In;
			try
			{
				Console.SetIn(new StringReader(script));
				result.ExitCode = Program.Run(args.ToArray(), configuration);
			}
			finally
			{
				Console.SetIn(saved);
			}
			result.Output = output.ToString();
			result.Error = error.ToString();
			return result;
		}

		/// <summary>A sequence of key presses for <see cref="LineReader"/> to read, in the order they were added.</summary>
		private sealed class Keys : IKeySource
		{
			private readonly Queue<ConsoleKeyInfo> _keys = new Queue<ConsoleKeyInfo>();

			public void Type(string text)
			{
				foreach (char character in text)
					_keys.Enqueue(new ConsoleKeyInfo(character, ConsoleKey.NoName, false, false, false));
			}

			public void Press(ConsoleKey key)
			{
				_keys.Enqueue(new ConsoleKeyInfo('\0', key, false, false, false));
			}

			public void Control(ConsoleKey key)
			{
				_keys.Enqueue(new ConsoleKeyInfo('\0', key, false, false, true));
			}

			public ConsoleKeyInfo ReadKey()
			{
				// A reader that asks for a key the case did not supply is a bug in the reader, not an end of input:
				// reported here rather than left to hang or to return a key nobody pressed.
				if (_keys.Count == 0)
					throw new InvalidOperationException("the reader asked for a key press the case did not supply");
				return _keys.Dequeue();
			}
		}
	}
}
