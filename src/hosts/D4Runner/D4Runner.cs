/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt

	TODO: Localize D4Runner
*/

using System;
using System.IO;

using Alphora.Dataphor;
using Alphora.Dataphor.BOP;
using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Debug;

namespace D4Runner
{
	class D4Runner
	{
		public static int Run(D4RunnerSettings settings)
		{
			bool hasErrors = true;
			try
			{
				using (DataSession dataphorConnection = new DataSession())
				{
					if (settings.File != null)
						using (StreamReader file = new StreamReader(settings.File))
						{
							settings.Script = file.ReadToEnd();
						}
					if (settings.Script == null)  // Script was not in the commandline or specified in a file
					{
						Console.WriteLine("\r\nMissing D4 script; include on command line or use /File: switch.\r\n");
						Console.WriteLine(D4RunnerCommandLine.Usage);
						return 1;
					}
					if (settings.AliasName == String.Empty)
					{
						ConnectionAlias alias = new ConnectionAlias();
						alias.HostName = settings.Host;
						alias.InstanceName = settings.Instance;
						if (settings.Port > 0)
							alias.OverridePortNumber = settings.Port;
						dataphorConnection.Alias = alias;
					}
					else
						dataphorConnection.AliasName = settings.AliasName;

					if (settings.User != null)
						dataphorConnection.SessionInfo.UserID = settings.User;

					if (settings.Password != null) 
					{
						if (settings.PasswordEncrypted == true)
							dataphorConnection.SessionInfo.UnstructuredData = settings.Password;
						else 
							dataphorConnection.SessionInfo.Password = settings.Password;
					}
					
					dataphorConnection.Open();

					if (!settings.Quiet)
						Console.WriteLine("Executing D4 Script:\r\n{0}\r\n", settings.Script);

					ErrorList errors;
					TimeSpan timeSpan;
					ScriptExecutionUtility.ExecuteScript
					(
						dataphorConnection.ServerSession, 
						settings.Script, 
						settings.Options, 
						out errors, 
						out timeSpan,
						delegate(PlanStatistics AStatistics, string AResults)
						{
							Console.WriteLine(AResults);
						},
						settings.File == null ? null : new DebugLocator("file:" + Path.GetFullPath(settings.File), 1, 1)
					);
					foreach(Exception exception in errors)
						Console.WriteLine(exception.Message);
				
					hasErrors = ScriptExecutionUtility.ContainsError(errors);
					if (!settings.Quiet)
						Console.WriteLine("Status: {0}  Total Time: {1}", (hasErrors ? "Failed" : "Succeeded"), timeSpan);
				}
				if (settings.Prompt)
				{
					if (!settings.Quiet)
						Console.Write("Press any key to continue.");
					Console.Read();
				}
			} 
			catch (Exception exception)
			{
				Console.WriteLine(exception.Message);
			}
			if (hasErrors)
				return 1;
			return 0;
		}

		// Kept although a console program does not need it: removing it would change how this program's thread is
		// initialized, which nothing asked for.
		[STAThread]
		static int Main(string[] args)
		{
			D4RunnerSettings settings = new D4RunnerSettings();
			// Errors go to standard error and the usage text to standard output, in that order, as this program has
			// always printed them; /? takes the same route with nothing written to standard error.
			if (D4RunnerCommandLine.TryParse(args, settings, Console.Error))
				return Run(settings);
			Console.Write(D4RunnerCommandLine.Usage);
			return 1;
		}
	}
}
