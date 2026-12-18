/*
	Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.ServiceModel.Channels;

using Alphora.Dataphor.DAE.Contracts;

namespace Alphora.Dataphor.DAE.Listener
{
	public class ListenerClient : DataphorServiceClient<IClientListenerService>
	{
		/// <param name="securityMode">What the listener connection's setting asked for; the instance connection has its own.</param>
		/// <param name="serverCertificateName">The name on the listener's certificate, or empty where the host dialled is that name.</param>
		public ListenerClient(string hostName, int overridePortNumber, ConnectionSecurityMode securityMode, string serverCertificateName) : base(new Uri(DataphorServiceUtility.BuildListenerURI(hostName, overridePortNumber)), securityMode, serverCertificateName) 
		{ 
			_hostName = hostName;
		}

		private string _hostName;
		public string HostName { get { return _hostName; } }

		/// <summary>The listener's own setting, which is what asked for this connection to be protected.</summary>
		protected override string SecurityModeSettingName
		{
			get { return "ListenerSecurityMode"; }
		}

		public string[] EnumerateInstances()
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginEnumerateInstances(null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndEnumerateInstances(result);
			}
			catch (FaultException<ListenerFault> exception)
			{
				throw ListenerFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public string GetInstanceURI(string instanceName)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginGetInstanceURI(_hostName, instanceName, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndGetInstanceURI(result);
			}
			catch (FaultException<ListenerFault> exception)
			{
				throw ListenerFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public string GetNativeInstanceURI(string instanceName)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginGetNativeInstanceURI(_hostName, instanceName, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndGetNativeInstanceURI(result);
			}
			catch (FaultException<ListenerFault> exception)
			{
				throw ListenerFaultUtility.FaultToException(exception.Detail);
			}
		}
	}
}
