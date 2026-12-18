/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using NUnit.Framework;

using Alphora.Dataphor.Cli;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>A compile error deep inside a long expression is reported as that error, not as the death of the process (#108).</summary>
	/// <remarks>
	/// <para>
	/// The failure this pins is a stack overflow, which no handler can catch: in this process it would end the test run
	/// rather than fail a case. So the expression is compiled by the built program in a child process -
	/// <c>dataphor d4 eval --in-process</c>, the program and the engine a user runs - and the case reads its exit code.
	/// </para>
	/// <para>
	/// Measured 2026-12-18 on this program's main thread, Release: before the fix an unknown identifier at the head of
	/// <c>NoSuchThing + 1 + ... + 1</c> was reported at 175 terms and overflowed the stack at 200, while the same
	/// expression without the error compiled at 1,500 terms. After it, both report at 1,500 and both overflow at 2,000,
	/// so the error costs no more stack than the expression does. A Debug build has larger frames: after the fix both
	/// paths compile at 700 terms and overflow at 1,000, and before it the error overflowed at 400.
	/// </para>
	/// </remarks>
	// [Parallelizable]: the case starts no engine in this process and shares nothing with another fixture - the program
	// it drives is a child process with a run folder of its own.
	[Parallelizable(ParallelScope.Self)]
	[TestFixture]
	public class DeepExpressionCompileErrorTest
	{
		/// <summary>Twice the depth that overflowed before the fix in Release, and about half the depth the expression itself compiles at in Debug.</summary>
		private const int Terms = 400;

		private const string ProgramFileName = "dataphor.exe";

		/// <summary>How long the program is given to start an engine, compile the expression and go.</summary>
		private const int ExitTimeoutMilliseconds = 120000;

		[Test]
		public void AnUnknownIdentifierAtTheHeadOfALongExpressionIsReportedAsItself()
		{
			string expression = "NoSuchThing + " + String.Join(" + ", Enumerable.Repeat("1", Terms - 1));

			string output;
			string error;
			int exitCode = Evaluate(expression, out output, out error);

			string diagnosis = String.Format("exit code {0}\nstandard output:\n{1}\nstandard error:\n{2}", exitCode, output, Head(error));
			Assert.That(error, Does.Not.Contain("Stack overflow"), diagnosis);
			Assert.That(exitCode, Is.EqualTo(ExitCode.Failure), diagnosis);
			Assert.That(error, Does.Contain("Unknown identifier \"NoSuchThing\""), diagnosis);
		}

		/// <summary>Evaluates <paramref name="expression"/> through the built program over an engine of its own, under a run folder of this case's own.</summary>
		private static int Evaluate(string expression, out string output, out string error)
		{
			string directory = TestEnvironment.NewDirectory("DeepExpressionCompileError");
			try
			{
				// The engine requires a library directory and writes into it, so it gets an empty one of its own: System is built in.
				string libraries = Path.Combine(directory, TestInstanceLayout.LibrariesFolderName);
				TestEnvironment.CopyLibraries(libraries, new string[0]);

				ProcessStartInfo startInfo = new ProcessStartInfo(Path.Combine(TestFixtureEnvironment.BinDirectory, ProgramFileName));
				foreach (string argument in new string[] { "d4", "eval", expression, "--in-process", "--instance", "DeepExpressionCompileError", "--library-directory", libraries, "--instance-directory", Path.Combine(directory, TestInstanceLayout.InstanceFolderName) })
					startInfo.ArgumentList.Add(argument);
				// --in-process reads the instance list to find its instance; pointed under the run folder so that nothing of
				// this machine's is read or written.
				startInfo.Environment["DATAPHOR_INSTANCE_DIRECTORY"] = Path.Combine(directory, "InstanceList");
				startInfo.UseShellExecute = false;
				startInfo.CreateNoWindow = true;
				startInfo.RedirectStandardOutput = true;
				startInfo.RedirectStandardError = true;

				using (Process program = Process.Start(startInfo))
				{
					// Both streams at once, because a child that fills the pipe nobody is reading stops there.
					Task<string> errorText = program.StandardError.ReadToEndAsync();
					Task<string> outputText = program.StandardOutput.ReadToEndAsync();
					if (!program.WaitForExit(ExitTimeoutMilliseconds))
					{
						program.Kill(true);
						Assert.Fail(String.Format("{0} did not finish within {1} ms", ProgramFileName, ExitTimeoutMilliseconds));
					}
					program.WaitForExit();
					output = outputText.Result;
					error = errorText.Result;
					return program.ExitCode;
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>The head of a stream, because a stack overflow writes one trace line per frame.</summary>
		private static string Head(string text)
		{
			return (text.Length <= 2000) ? text : text.Substring(0, 2000) + "...";
		}
	}
}
