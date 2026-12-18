/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text;
using System.Collections.Generic;

using Alphora.Dataphor.DAE.Contracts;

namespace Alphora.Dataphor.DAE.Listener
{
	public static class ListenerFactory
	{
		/// <param name="listenerSecurityMode">What the listener connection's setting asked for; a caller with no such setting of its own passes <see cref="ConnectionSecurityMode.Default"/>.</param>
		/// <param name="serverCertificateName">The name on the listener's certificate, or empty where the host dialled is that name.</param>
		public static string[] EnumerateInstances(string hostName, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName)
		{
			using (ListenerClient client = new ListenerClient(hostName, overrideListenerPortNumber, listenerSecurityMode, serverCertificateName))
			{
				return client.EnumerateInstances();
			}
		}
		
		public static string GetInstanceURI(string hostName, int overrideListenerPortNumber, string instanceName, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName)
		{
			return GetInstanceURI(hostName, overrideListenerPortNumber, instanceName, false, listenerSecurityMode, serverCertificateName);
		}
		
		public static string GetInstanceURI(string hostName, int overrideListenerPortNumber, string instanceName, bool useNative, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName)
		{
			using (ListenerClient client = new ListenerClient(hostName, overrideListenerPortNumber, listenerSecurityMode, serverCertificateName))
			{
				if (useNative)
					return client.GetNativeInstanceURI(instanceName);
				else
					return client.GetInstanceURI(instanceName);
			}
		}
	}
}
