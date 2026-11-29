/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Runtime.InteropServices;

namespace Alphora.Dataphor.DAE.Client
{
	public static class TerminalServiceUtility
	{
		/// <summary>Whether this process is running in a remote (Terminal Services or Remote Desktop) session.</summary>
		/// <remarks>
		/// SM_REMOTESESSION through user32, which is how System.Windows.Forms.SystemInformation.TerminalServerSession
		/// implements the same property; read directly so that this library needs no Windows Forms reference
		/// (ui-client-layering). Off Windows there is no such thing as a remote session, and ClientName below already
		/// falls back to the machine name, which is what it reports for a local session too.
		/// </remarks>
		public static bool InTerminalSession
		{
			get { return OperatingSystem.IsWindows() && (GetSystemMetrics(SM_REMOTESESSION) != 0); }
		}
		
		public static string ClientName 
		{ 
			get 
			{ 
				if (InTerminalSession)
				{
					IntPtr buffer;
					uint size;
					if (!WTSQuerySessionInformation(IntPtr.Zero, WTS_CURRENT_SESSION, WTS_INFO_CLASS.WTSClientName, out buffer, out size))
						return System.Environment.MachineName;
					else
						try
						{
							return Marshal.PtrToStringAnsi(buffer);
						}
						finally
						{
							WTSFreeMemory(buffer);
						}
				}
				else
					return System.Environment.MachineName;
			}
		}

		public const int WTS_CURRENT_SERVER_HANDLE = -1;
		public const int WTS_CURRENT_SESSION = -1;

		private enum WTS_INFO_CLASS
		{
			WTSInitialProgram,
			WTSApplicationName,
			WTSWorkingDirectory,
			WTSOEMId,
			WTSSessionId,
			WTSUserName,
			WTSWinStationName,
			WTSDomainName,
			WTSConnectState,
			WTSClientBuildNumber,
			WTSClientName,
			WTSClientDirectory,
			WTSClientProductId,
			WTSClientHardwareId,
			WTSClientAddress,
			WTSClientDisplay,
			WTSClientProtocolType
		}

		/// <summary>SM_REMOTESESSION, the system metric that is non-zero in a remote session.</summary>
		private const int SM_REMOTESESSION = 0x1000;

		[DllImport("user32.dll")]
		private static extern int GetSystemMetrics(int index);

		[DllImport("Wtsapi32.dll")]
		private static extern bool WTSQuerySessionInformation(System.IntPtr hServer, int sessionId, WTS_INFO_CLASS wtsInfoClass, out System.IntPtr ppBuffer, out uint pBytesReturned);

		[DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = false)]
		private static extern void WTSFreeMemory(IntPtr memory);
	}
}
