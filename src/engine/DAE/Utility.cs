/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;

namespace Alphora.Dataphor.DAE
{
	/// <nodoc/>
	/// <summary> Various DAE static utilitary functions. </summary>
	public sealed class DAEUtility 
	{
		/// <summary> Executes a D4 script. </summary>
		public static void ExecuteScript(string script, IServer server, SessionInfo sessionInfo) 
		{
			// An engine's log receives a cleanup failure that follows the script's error; any other server keeps only the attachment.
			Action<Exception> reportCleanupFailure = server is Server.Engine engine ? engine.LogError : (Action<Exception>)null;
			IServerSession session = server.Connect(sessionInfo);
			ExceptionUtility.RunThenCleanup
			(
				() =>
				{
					IServerProcess process = session.StartProcess(new ProcessInfo(sessionInfo));
					ExceptionUtility.RunThenCleanup
					(
						() =>
						{
							IServerScript localScript = process.PrepareScript(script);
							ExceptionUtility.RunThenCleanup
							(
								() => localScript.Execute(null),
								() => process.UnprepareScript(localScript),
								reportCleanupFailure
							);
						},
						() => session.StopProcess(process),
						reportCleanupFailure
					);
				},
				() => server.Disconnect(session),
				reportCleanupFailure
			);
		}
	}

}
