/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Security.Principal;

namespace Alphora.Dataphor.DAE.Service.ConfigurationUtility
{
	/// <summary>Whether this process may do the things the configuration utility needs administrative rights for.</summary>
	public static class Elevation
	{
		/// <summary>Whether this process is running with administrative rights.</summary>
		/// <remarks>
		/// <para>
		/// False for a member of the local Administrators group who did not elevate: User Account Control hands such a
		/// session a filtered token whose group list does not carry the Administrators group. That is exactly the
		/// question worth asking here - what this process may do, not who is logged on - because every operation this
		/// program gates on the answer fails with ERROR_ACCESS_DENIED under a filtered token.
		/// </para>
		/// <para>
		/// The answer cannot change inside a process, so a caller that asks repeatedly should cache it.
		/// </para>
		/// <para>
		/// The engine's <c>Server</c> has a private copy of this test for its own event-log registration; the two are
		/// in different assemblies and neither references the other.
		/// </para>
		/// </remarks>
		public static bool IsAdministrator()
		{
			using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
				return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
		}
	}
}
