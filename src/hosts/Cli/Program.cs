/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Text;

namespace Alphora.Dataphor.Cli
{
	/// <summary>The entry point of the dataphor program.</summary>
	public static class Program
	{
		public static int Main(string[] args)
		{
			return Run(args, new System.CommandLine.InvocationConfiguration());
		}

		/// <summary>
		/// <see cref="Main"/> with the parser's own output streams supplied, which is how a test drives the whole
		/// command line without redirecting the console.
		/// </summary>
		/// <remarks>
		/// The command line is parsed before it is invoked because the two outcomes have to be told apart and the
		/// library does not tell them apart: Invoke returns 1 both for a usage error of its own and for a command that
		/// ran and failed. A parse result that carries errors is invoked all the same, which is what makes
		/// System.CommandLine print its own diagnostics and the help block; only the exit code is this program's.
		/// --help and --version produce no errors, so they still return 0.
		/// </remarks>
		public static int Run(string[] args, System.CommandLine.InvocationConfiguration configuration)
		{
			System.CommandLine.ParseResult parseResult = CommandLine.NewRootCommand().Parse(args);
			if (parseResult.Errors.Count > 0)
			{
				parseResult.Invoke(configuration);
				return ExitCode.UsageError;
			}
			return parseResult.Invoke(configuration);
		}
	}

	/// <summary>What the program exits with; documented in docs/users-guide/command-line-tools.md.</summary>
	/// <remarks>
	/// A caller decides whether a command worked from the exit code and not from the streams: System.CommandLine splits
	/// its own usage diagnostics across both (measured 2026-11-30 - the "was not matched / did you mean" line and the
	/// help block go to standard output, the "Unrecognized command or argument" line to standard error), and that is
	/// left as the library has it rather than fought.
	/// </remarks>
	public static class ExitCode
	{
		/// <summary>The command ran and succeeded.</summary>
		public const int Success = 0;

		/// <summary>The command ran and failed: a D4 error, a connection that could not be opened, a file that could not be read.</summary>
		public const int Failure = 1;

		/// <summary>The command line could not be understood.</summary>
		public const int UsageError = 2;
	}

	/// <summary>How the program reports a failure: the message chain, never a stack trace.</summary>
	internal static class Failure
	{
		/// <summary>Writes <paramref name="exception"/> to <paramref name="error"/> and returns the exit code to leave with.</summary>
		public static int Report(TextWriter error, Exception exception)
		{
			error.WriteLine(Describe(exception));
			return ExitCode.Failure;
		}

		/// <summary>
		/// The exception's message followed by each cause under it, one per line. An operator needs the diagnosis and
		/// not the stack: a connection that was refused, a file that is not there, a catalog store another process has
		/// open all say what went wrong in their message.
		/// </summary>
		/// <remarks>
		/// A cause whose message repeats the one above it is left out. The engine's exceptions often wrap a framework
		/// exception and carry its message outright - a division by zero reaches here as two exceptions reading
		/// "Attempted to divide by zero" - and printing that twice says nothing and reads as a fault in the tool.
		/// </remarks>
		public static string Describe(Exception exception)
		{
			StringBuilder result = new StringBuilder(exception.Message);
			string written = exception.Message;
			for (Exception cause = exception.InnerException; cause != null; cause = cause.InnerException)
			{
				if (cause.Message == written)
					continue;
				result.AppendLine();
				result.Append("  caused by: ");
				result.Append(cause.Message);
				written = cause.Message;
			}
			return result.ToString();
		}
	}
}
