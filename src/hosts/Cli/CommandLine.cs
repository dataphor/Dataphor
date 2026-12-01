/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.CommandLine;

namespace Alphora.Dataphor.Cli
{
	/// <summary>The command tree the dataphor program parses with.</summary>
	/// <remarks>
	/// Built here rather than in Program so that a test can parse a command line without starting a process, and so
	/// that each later WS10 command group (library, docs) is one line added below.
	/// </remarks>
	public static class CommandLine
	{
		/// <summary>The whole command tree, newly built.</summary>
		/// <remarks>
		/// A new tree each call: a System.CommandLine option or argument object belongs to the command it was added to,
		/// so handing out one shared tree would make two callers share parse state.
		/// </remarks>
		public static RootCommand NewRootCommand()
		{
			RootCommand result =
				new RootCommand
				(
					"Dataphor command-line tool. Hosts and manages server instances, runs D4, rebuilds, exports and checks an instance's catalog, and lists, registers, validates and tests the libraries an application ships in - against a server that is already running or against an engine started inside this process."
				);
			result.Subcommands.Add(D4Commands.NewCommand());
			result.Subcommands.Add(CatalogCommands.NewCommand());
			result.Subcommands.Add(LibraryCommands.NewCommand());

			// Behind the analyzer's platform guard rather than annotated: ServerCommands registers and inspects a
			// Windows service, so it is [SupportedOSPlatform("windows")], and this project targets plain net10.0. The
			// guard is what keeps that annotation off this method, Program and the fixtures that drive them, and
			// CA1416 is never suppressed. The product is Windows-only, so the branch is always taken in a deployment.
			if (OperatingSystem.IsWindows())
				result.Subcommands.Add(ServerCommands.NewCommand());

			return result;
		}
	}
}
