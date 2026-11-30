/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.Cli;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the dataphor program's command line refuses and what it accepts, parsed with no server and no engine: the
	/// switch combinations that must not be executed, and the ones that must be.
	/// </summary>
	/// <remarks>
	/// The trap these exist for is that System.CommandLine binds an unrecognized option to a free positional argument
	/// and then runs the command (measured 2026-11-30), so without a validator on each positional
	/// "dataphor d4 run --quiett" would be compiled as D4 and exit 0 - a typo executed in silence. The rest refuse a
	/// combination that cannot mean what it says, which would otherwise be ignored: an operator who believes they ran
	/// against the server when they ran against an empty local engine has no way to tell from the output.
	/// </remarks>
	[TestFixture]
	public class CliCommandLineTest
	{
		private sealed class Refused
		{
			public Refused(string[] args, string messageFragment)
			{
				Args = args;
				MessageFragment = messageFragment;
			}

			public readonly string[] Args;

			/// <summary>Part of the diagnosis the caller must be given, so that a refusal says what to do instead.</summary>
			public readonly string MessageFragment;

			public override string ToString()
			{
				return Args.Length == 0 ? "(no arguments)" : String.Join(" ", Args);
			}
		}

		private static readonly Refused[] _refused =
			new Refused[]
			{
				// No command at all: help, and the usage code rather than success.
				new Refused(new string[0], "Required command was not provided"),

				// An unrecognized option in a positional's place, on each of the two commands.
				new Refused(new string[] { "d4", "run", "--nope" }, "looks like an option"),
				new Refused(new string[] { "d4", "eval", "--nope" }, "looks like an option"),

				// A legacy switch spelling, which an operator used to D4Runner would otherwise have run as D4.
				new Refused(new string[] { "d4", "run", "/File:script.d4" }, "looks like an option"),

				// One dash and a name: still an option rather than a file, which is the other side of the boundary the
				// accepted "-1" below sits on.
				new Refused(new string[] { "d4", "run", "-quiett" }, "looks like an option"),

				// NOTE: "--" does not escape the validator above and cannot - the DoubleDash token is visible only on
				// ParseResult.Tokens, not from an argument's own result (measured 2026-11-30). Pinned so that a later
				// version of the library changing that is noticed rather than silently relied on.
				new Refused(new string[] { "d4", "run", "--", "--nope" }, "looks like an option"),

				// The script given no way, and more than one way.
				new Refused(new string[] { "d4", "run" }, "exactly one way"),
				new Refused(new string[] { "d4", "run", "script.d4", "--script", "select 1" }, "exactly one way"),
				new Refused(new string[] { "d4", "run", "-", "--script", "select 1" }, "exactly one way"),

				// The two forms of the same password: which one is given decides which field of SessionInfo is written.
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--password", "a", "--encrypted-password", "b" }, "give one of them"),

				// An engine in this process, with options that only make sense against one somewhere else.
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--in-process", "--host", "elsewhere" }, "--host"),
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--in-process", "--port", "8061" }, "--port"),
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--in-process", "--alias", "saved" }, "--alias"),
				new Refused(new string[] { "d4", "eval", "1 + 1", "--in-process", "--host", "elsewhere" }, "--host"),

				// And the reverse: configuring an engine that is not going to be started here.
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--library-directory", "libraries" }, "--library-directory"),
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--instance-directory", "instance" }, "--instance-directory"),

				// A port outside the range, which the code that builds the alias would otherwise ignore: only a positive
				// number reaches it, so "--port 0" would silently mean "ask the listener", which is what no --port means.
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--port", "0" }, "1 to 65535"),

				// An output format that does not exist, rather than falling back to one that does.
				new Refused(new string[] { "d4", "run", "--script", "select 1", "--output", "xml" }, "text")
			};

		[Test]
		public void EveryRefusedCombinationExitsWithTheUsageCodeAndSaysWhy()
		{
			Assert.Multiple
			(
				() =>
				{
					foreach (Refused refused in _refused)
					{
						StringWriter output = new StringWriter();
						StringWriter error = new StringWriter();
						int exitCode = Program.Run(refused.Args, NewConfiguration(output, error));

						Assert.That(exitCode, Is.EqualTo(ExitCode.UsageError), String.Format("\"{0}\" was not refused with the usage exit code", refused));

						// Both streams: System.CommandLine splits its own usage diagnostics across them, and this suite
						// deliberately does not fight that (the exit code is the contract).
						Assert.That
						(
							output.ToString() + error.ToString(),
							Does.Contain(refused.MessageFragment),
							String.Format("\"{0}\" was refused without saying what is wrong", refused)
						);
					}
				}
			);
		}

		private static readonly string[][] _accepted =
			new string[][]
			{
				// Each of the three ways of giving the script, on its own.
				new string[] { "d4", "run", "script.d4" },
				new string[] { "d4", "run", "--script", "select 1" },
				new string[] { "d4", "run", "-" },

				// An expression, which is the whole of the eval command line.
				new string[] { "d4", "eval", "1 + 1" },

				// An expression that begins with a minus sign: an option's name begins with a letter, so this is not one
				// and must reach the engine rather than being refused as a misspelled switch.
				new string[] { "d4", "eval", "-1" },

				// An alias beside the host options is not an error: the alias wins, as D4Runner's /AliasName does, and
				// the help text for --alias says so.
				new string[] { "d4", "run", "--script", "select 1", "--alias", "saved", "--host", "elsewhere", "--port", "8061" },

				// The library and instance directories, with the option they configure.
				new string[] { "d4", "run", "--script", "select 1", "--in-process", "--library-directory", "one", "--library-directory", "two", "--instance-directory", "instance" },

				// Both output formats, and the credentials one at a time.
				new string[] { "d4", "run", "--script", "select 1", "--output", "json" },
				new string[] { "d4", "run", "--script", "select 1", "--output", "text" },
				new string[] { "d4", "run", "--script", "select 1", "--user", "Someone", "--password", "secret" },
				new string[] { "d4", "run", "--script", "select 1", "--user", "Someone", "--encrypted-password", "secret" }
			};

		[Test]
		public void EveryAcceptedCombinationParsesWithNoError()
		{
			// Parsed and not invoked: invoking one of these would open a connection, and what the parser makes of the
			// command line is the whole question here.
			Assert.Multiple
			(
				() =>
				{
					foreach (string[] args in _accepted)
					{
						ParseResult parseResult = CommandLine.NewRootCommand().Parse(args);
						Assert.That
						(
							parseResult.Errors,
							Is.Empty,
							String.Format("\"{0}\" was refused: {1}", String.Join(" ", args), Diagnosis(parseResult))
						);
					}
				}
			);
		}

		[Test]
		public void HelpAndVersionSucceedAndWriteToStandardOutput()
		{
			Assert.Multiple
			(
				() =>
				{
					foreach (string[] args in new string[][] { new string[] { "--help" }, new string[] { "--version" }, new string[] { "d4", "run", "--help" } })
					{
						StringWriter output = new StringWriter();
						StringWriter error = new StringWriter();
						int exitCode = Program.Run(args, NewConfiguration(output, error));

						Assert.That(exitCode, Is.EqualTo(ExitCode.Success), String.Format("\"{0}\" did not succeed", String.Join(" ", args)));
						Assert.That(output.ToString(), Is.Not.Empty, String.Format("\"{0}\" wrote nothing to standard output", String.Join(" ", args)));
						Assert.That(error.ToString(), Is.Empty, String.Format("\"{0}\" wrote to standard error", String.Join(" ", args)));
					}
				}
			);
		}

		private static InvocationConfiguration NewConfiguration(TextWriter output, TextWriter error)
		{
			InvocationConfiguration result = new InvocationConfiguration();
			result.Output = output;
			result.Error = error;
			return result;
		}

		private static string Diagnosis(ParseResult parseResult)
		{
			string[] messages = new string[parseResult.Errors.Count];
			for (int index = 0; index < messages.Length; index++)
				messages[index] = parseResult.Errors[index].Message;
			return String.Join("; ", messages);
		}
	}
}
