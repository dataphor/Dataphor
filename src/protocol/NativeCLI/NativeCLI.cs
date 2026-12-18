/*
	Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.ServiceModel.Channels;

using Alphora.Dataphor.DAE.Listener;
using Alphora.Dataphor.DAE.Contracts;

namespace Alphora.Dataphor.DAE.NativeCLI
{
	public abstract class NativeCLIClient : DataphorServiceClient<IClientNativeCLIService>
	{
		public const string DefaultInstanceName = "Dataphor";
		
		public NativeCLIClient(string hostName) : this(hostName, DefaultInstanceName, 0, ConnectionSecurityMode.Default, 0, ConnectionSecurityMode.Default) { }
		public NativeCLIClient(string hostName, string instanceName) : this(hostName, instanceName, 0, ConnectionSecurityMode.Default, 0, ConnectionSecurityMode.Default) { }
		// securityMode is the connection's, not the listener's: this overload passed it into the listener's slot and left
		// the connection's at Default. Invisible while no mode was honoured anywhere; now it is the difference between a
		// protected connection and an unprotected one.
		public NativeCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode) : this(hostName, instanceName, overridePortNumber, securityMode, 0, ConnectionSecurityMode.Default) { }
		public NativeCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode) : this(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode, String.Empty) { }
		/// <param name="serverCertificateName">The name on the server's certificate, or empty where the address dialled is that name.</param>
		public NativeCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName) : base(new Uri(GetNativeServerURI(hostName, instanceName, overridePortNumber, overrideListenerPortNumber, listenerSecurityMode, serverCertificateName)), securityMode, serverCertificateName)
		{
			_hostName = hostName;
			_instanceName = instanceName;
			_overridePortNumber = overridePortNumber;
			_securityMode = securityMode;
			_overrideListenerPortNumber = overrideListenerPortNumber;
			_listenerSecurityMode = listenerSecurityMode;
			_serverCertificateName = serverCertificateName == null ? String.Empty : serverCertificateName;
		}

		public NativeCLIClient(string hostName, string instanceName, string endpointConfigurationName) : base(endpointConfigurationName)
		{
			_hostName = hostName;
			_instanceName = instanceName;
		}
		
		private string _hostName;
		public string HostName { get { return _hostName; } }
		
		private string _instanceName;
		public string InstanceName { get { return _instanceName; } }

		private int _overridePortNumber;
		public int OverridePortNumber { get { return _overridePortNumber; } }
		
		private ConnectionSecurityMode _securityMode;
		public ConnectionSecurityMode SecurityMode { get { return _securityMode; } }
		
		private int _overrideListenerPortNumber;
		public int OverrideListenerPortNumber { get { return _overrideListenerPortNumber; } }
		
		private ConnectionSecurityMode _listenerSecurityMode;
		public ConnectionSecurityMode ListenerSecurityMode { get { return _listenerSecurityMode; } }
		
		private string _serverCertificateName = String.Empty;
		/// <summary>The name on the far server's certificate, which a protected connection checks the server against.</summary>
		/// <remarks>Empty where the address dialled is itself that name, which is the ordinary case.</remarks>
		public string ServerCertificateName { get { return _serverCertificateName; } }

		/// <param name="listenerSecurityMode">What the listener connection's setting asked for; reaches a connection only where the listener is used.</param>
		public static string GetNativeServerURI(string hostName, string instanceName, int overridePortNumber, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode)
		{
			return GetNativeServerURI(hostName, instanceName, overridePortNumber, overrideListenerPortNumber, listenerSecurityMode, String.Empty);
		}

		/// <param name="listenerSecurityMode">What the listener connection's setting asked for; reaches a connection only where the listener is used.</param>
		/// <param name="serverCertificateName">The name on the listener's certificate, or empty where the host dialled is that name.</param>
		public static string GetNativeServerURI(string hostName, string instanceName, int overridePortNumber, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName)
		{
			if (overridePortNumber > 0)
				return DataphorServiceUtility.BuildNativeInstanceURI(hostName, overridePortNumber, instanceName);
			else
				return ListenerFactory.GetInstanceURI(hostName, overrideListenerPortNumber, instanceName, true, listenerSecurityMode, serverCertificateName);
		}
	}
	
	public class NativeSessionCLIClient : NativeCLIClient
	{
		public NativeSessionCLIClient(string hostName) : base(hostName) { }
		public NativeSessionCLIClient(string hostName, string instanceName) : base(hostName, instanceName) { }
		public NativeSessionCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode) : base(hostName, instanceName, overridePortNumber, securityMode) { }
		public NativeSessionCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode) : base(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode) { }
		public NativeSessionCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName) : base(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode, serverCertificateName) { }

		public NativeSessionHandle StartSession(NativeSessionInfo sessionInfo)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginStartSession(sessionInfo, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndStartSession(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public void StopSession(NativeSessionHandle sessionHandle)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginStopSession(sessionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndStopSession(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public void BeginTransaction(NativeSessionHandle sessionHandle, NativeIsolationLevel isolationLevel)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginBeginTransaction(sessionHandle, isolationLevel, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndBeginTransaction(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public void PrepareTransaction(NativeSessionHandle sessionHandle)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginPrepareTransaction(sessionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndPrepareTransaction(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public void CommitTransaction(NativeSessionHandle sessionHandle)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginCommitTransaction(sessionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndCommitTransaction(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public void RollbackTransaction(NativeSessionHandle sessionHandle)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginRollbackTransaction(sessionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndRollbackTransaction(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public int GetTransactionCount(NativeSessionHandle sessionHandle)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginGetTransactionCount(sessionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndGetTransactionCount(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public NativeResult Execute(NativeSessionHandle sessionHandle, string statement, NativeParam[] paramsValue, NativeExecutionOptions options)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginSessionExecuteStatement(sessionHandle, statement, paramsValue, options, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndSessionExecuteStatement(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}

		public NativeResult[] Execute(NativeSessionHandle sessionHandle, NativeExecuteOperation[] operations)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginSessionExecuteStatements(sessionHandle, operations, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndSessionExecuteStatements(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
	}
	
	public class NativeStatelessCLIClient : NativeCLIClient
	{
		public NativeStatelessCLIClient(string hostName) : base(hostName) { }
		public NativeStatelessCLIClient(string hostName, string instanceName) : base(hostName, instanceName) { }
		public NativeStatelessCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode) : base(hostName, instanceName, overridePortNumber, securityMode) { }
		public NativeStatelessCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode) : base(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode) { }
		public NativeStatelessCLIClient(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName) : base(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode, serverCertificateName) { }

		public NativeResult Execute(NativeSessionInfo sessionInfo, string statement, NativeParam[] paramsValue, NativeExecutionOptions options)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginExecuteStatement(sessionInfo, statement, paramsValue, options, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndExecuteStatement(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
		
		public NativeResult[] Execute(NativeSessionInfo sessionInfo, NativeExecuteOperation[] operations)
		{
			try
			{
				var channel = GetInterface();
				IAsyncResult result = channel.BeginExecuteStatements(sessionInfo, operations, null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndExecuteStatements(result);
			}
			catch (FaultException<NativeCLIFault> exception)
			{
				throw NativeCLIFaultUtility.FaultToException(exception.Detail);
			}
		}
	}
}
