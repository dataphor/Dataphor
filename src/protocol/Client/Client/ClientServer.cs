/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;

using Alphora.Common.WCF;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Contracts;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Listener;

namespace Alphora.Dataphor.DAE.Client
{
	public class ClientServer : ClientObject, IRemoteServer
	{
		public ClientServer() { }
		public ClientServer(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode)
			: this(hostName, instanceName, overridePortNumber, securityMode, overrideListenerPortNumber, listenerSecurityMode, String.Empty) { }

		/// <param name="serverCertificateName">The name on the far server's certificate, or empty where the address dialled is that name.</param>
		public ClientServer(string hostName, string instanceName, int overridePortNumber, ConnectionSecurityMode securityMode, int overrideListenerPortNumber, ConnectionSecurityMode listenerSecurityMode, string serverCertificateName)
		{
			_hostName = hostName;
			_instanceName = instanceName;
			_overridePortNumber = overridePortNumber;
			_securityMode = securityMode;
			_overrideListenerPortNumber = overrideListenerPortNumber;
			_listenerSecurityMode = listenerSecurityMode;
			_serverCertificateName = serverCertificateName == null ? String.Empty : serverCertificateName;

			Open();
		}

		public ClientServer(string hostName, string clientConfigurationName)
		{
			_hostName = hostName;
			_clientConfigurationName = clientConfigurationName;

			Open();
		}

		private string _clientConfigurationName;
		public string ClientConfigurationName
		{
			get { return _clientConfigurationName; }
			set
			{
				CheckInactive();
				_clientConfigurationName = value;
			}
		}
		
		private string _hostName;
		public string HostName
		{
			get	{ return _hostName; }
			set 
			{
				CheckInactive();
				_hostName = value;
			}
		}
		
		private string _instanceName;
		public string InstanceName
		{
			get { return _instanceName; }
			set
			{
				CheckInactive();
				_instanceName = value;
			}
		}
		
		private int _overridePortNumber;
		public int OverridePortNumber
		{
			get { return _overridePortNumber; }
			set
			{
				CheckInactive();
				_overridePortNumber = value; 
			}
		}
		
		private ConnectionSecurityMode _securityMode;
		public ConnectionSecurityMode SecurityMode
		{
			get { return _securityMode; }
			set
			{
				CheckInactive();
				_securityMode = value;
			}
		}
		
		private int _overrideListenerPortNumber;
		public int OverrideListenerPortNumber
		{
			get { return _overrideListenerPortNumber; }
			set
			{
				CheckInactive();
				_overrideListenerPortNumber = value; 
			}
		}
		
		private ConnectionSecurityMode _listenerSecurityMode;
		public ConnectionSecurityMode ListenerSecurityMode
		{
			get { return _listenerSecurityMode; }
			set
			{
				CheckInactive();
				_listenerSecurityMode = value;
			}
		}
		
		/// <summary>The connection's own security-mode setting as the alias editor labels it, for the failure below.</summary>
		/// <remarks>
		/// An alias is where almost every one of these is set, and the person reading the failure is the person who has to
		/// act on it, so the message names the field rather than the property. The listener's own setting is named by
		/// ListenerClient, which is where a listener connection fails.
		/// </remarks>
		private const string SecurityModeSettingName = "SecurityMode (\"Security Mode\" in the alias editor)";

		private string _serverCertificateName = String.Empty;
		/// <summary>The name on the far server's certificate, which a protected connection checks the server against.</summary>
		/// <remarks>
		/// Empty where the address dialled is itself that name, which is the ordinary case; an empty name produces no
		/// endpoint identity at all rather than an identity on the empty string. Carried to both the listener connection
		/// and the instance connection, which is why a connection alias has one of these and not two: the name is a fact
		/// about the far computer's certificate, and both services on it are served with the same certificate.
		/// </remarks>
		public string ServerCertificateName
		{
			get { return _serverCertificateName; }
			set
			{
				CheckInactive();
				_serverCertificateName = value == null ? String.Empty : value;
			}
		}

		private ChannelFactory<IClientDataphorService> _channelFactory;
		
		public bool IsActive { get { return _channelFactory != null; } }
		
		private void CheckInactive()
		{
			if (IsActive)
				throw new ServerException(ServerException.Codes.ServerActive);
		}
		
		/// <summary>Builds the channel factory and the holder that hands out channels on it.</summary>
		/// <remarks>
		/// Both are settled in locals and the factory field is assigned last, so that IsActive is true only once there is
		/// a holder to answer with. A hook or a constructor that throws part way through then leaves the client inactive
		/// and openable again, rather than active and unable to supply a channel - which is a state GetServiceInterface
		/// could only answer with ServerInactive, for the life of an object whose IsActive said otherwise.
		/// </remarks>
		public void Open()
		{
			if (!IsActive)
			{
				ChannelFactory<IClientDataphorService> channelFactory;
				if (!String.IsNullOrEmpty(_clientConfigurationName))
				{
					// The .NET WCF client cannot read endpoints from an application configuration file.
					throw new NotSupportedException
					(
						String.Format
						(
							"The connection setting ClientConfigurationName (\"Config Name\" in the alias editor) is set to \"{0}\", but endpoint configuration names (WCF endpoints read from an application configuration file) are not supported on this version of Dataphor. Clear the setting and connect with the host name, instance name and port settings instead.",
							_clientConfigurationName
						)
					);
				}
				else
				{
					Uri uri;
					if (_overridePortNumber == 0)
					{
						// The listener's mode reaches a connection only here, on the path that actually uses the listener;
						// an alias given an override port does not consult that setting at all.
						uri = new Uri(ListenerFactory.GetInstanceURI(_hostName, _overrideListenerPortNumber, _instanceName, _listenerSecurityMode, _serverCertificateName));
					}
					else
						uri = new Uri(DataphorServiceUtility.BuildInstanceURI(_hostName, _overridePortNumber, _instanceName));

					// One construction for both routes: only where the address came from differs, and the binding and the
					// identity are the connection's own either way. Written twice, the two would drift the moment one of them
					// gained a certificate name and the other did not.
					channelFactory =
						new ChannelFactory<IClientDataphorService>
						(
							DataphorServiceUtility.GetBinding(_securityMode), 
							new EndpointAddress(uri, DataphorServiceUtility.BuildEndpointIdentityCall(_serverCertificateName))
						);
				}

				DataphorServiceUtility.ServiceEndpointHook(channelFactory.Endpoint);

				// The local is what the holder captures, so it creates channels on this factory whatever Close does to the
				// field afterwards; the field is assigned last, for the reason in the remarks above.
				_channelHolder = new ChannelHolder<IClientDataphorService>(() => channelFactory.CreateChannel());
				_channelFactory = channelFactory;
			}
		}
		
		/// <summary>Releases the holder and then the factory its channels were made on. Does nothing if not open.</summary>
		/// <remarks>
		/// The holder goes first: disposing it closes the channel it holds and refuses any further one, so no channel can
		/// be created on a factory this method has already closed. Each field is tested in its own right rather than
		/// behind IsActive, so a client left half open by an Open that threw is still cleaned up.
		/// </remarks>
		public void Close()
		{
			if (_channelHolder != null)
			{
				_channelHolder.Dispose();
				_channelHolder = null;
			}
			if (_channelFactory != null)
			{
				CloseChannelFactory();
				_channelFactory = null;
			}
		}

		protected override void InternalDispose()
		{
			Close();
		}
		
		private ChannelHolder<IClientDataphorService> _channelHolder;
		
		private void CloseChannelFactory()
		{
			try
			{
				if (_channelFactory.State == CommunicationState.Opened)
					_channelFactory.Close();
				else
					_channelFactory.Abort();
			}
			catch
			{
				// Ignore exceptions here, there's nothing we can do about it anyway.
			}
		}
		
		/// <summary>Returns a channel on which to call the far server, creating one if the held channel is unusable.</summary>
		/// <remarks>
		/// The holder field is read once into a local rather than tested for activity and then dereferenced: the keep-alive
		/// pings from a thread of its own, so a Close can land between the two, and what that used to raise was a
		/// NullReferenceException from the middle of a ping. A thread that took the local just before the Close now gets
		/// ObjectDisposedException from the holder, which SendKeepAlive already swallows. The error raised when the client
		/// was never opened, or was closed before the local was taken, is ServerInactive, as it was.
		/// </remarks>
		public IClientDataphorService GetServiceInterface()
		{
			ChannelHolder<IClientDataphorService> channelHolder = _channelHolder;
			if (channelHolder == null)
				throw new ServerException(ServerException.Codes.ServerInactive);
			return channelHolder.GetChannel();
		}

		/// <summary>The error a failed call becomes, saying what a connection that asked to be protected owes the person who asked.</summary>
		/// <param name="exception">What the channel raised; it is kept as the inner exception either way.</param>
		/// <remarks>
		/// <para>
		/// Measured: a client that asks for a protected channel cannot reach a server that is not serving one, and the
		/// other way about, and in both directions the failure arrives as a bare communication failure with nothing in it
		/// to say that the protection was the problem. So a connection that asked for one says so, naming the setting
		/// that asked.
		/// </para>
		/// <para>
		/// Here rather than at every layer: this class builds its own channel factory and does not go through
		/// ServiceClient&lt;T&gt;, which is where the same thing is said for every other client the product ships - the
		/// listener client and the native CLI client. A hint added at both would arrive twice on one failure.
		/// </para>
		/// </remarks>
		private ServerException CommunicationFailure(CommunicationException exception)
		{
			if (_securityMode != ConnectionSecurityMode.Transport)
				return new ServerException(ServerException.Codes.CommunicationFailure, ErrorSeverity.Environment, exception);

			return new ServerException(ServerException.Codes.SecuredCommunicationFailure, ErrorSeverity.Environment, exception, SecurityModeSettingName, ConnectionSecurityMode.Transport.ToString());
		}

		public void ReportCommunicationError()
		{
			// NOTE: accepted tradeoff - a communication failure does not reset the channel here, and the caller is left to
			// its own retry. Closing the channel was tried and declined: the communication object is supposed to be
			// reporting Faulted, but in some cases it still reports Opened even though any call on it raises
			// CommunicationException, and when the server is gone closing it attempts to reconnect and times out every
			// time, so unwinding takes ten times as long. What the channel holder's state test now covers instead is a
			// channel reporting Faulted, Closing or Closed: the next call replaces it. The case still left to the caller
			// is the one this method was written for - a channel reporting Opened on which every call fails. Revisit if a
			// bounded time-out is ever set on the client binding, which would cap the cost of a close against a server
			// that has gone.
		}

		#region IRemoteServer Members

		public IRemoteServerConnection Establish(string connectionName, string hostName)
		{
			try
			{
				var channel = GetServiceInterface();
				IAsyncResult result = channel.BeginOpenConnection(connectionName, hostName, null, null);
				result.AsyncWaitHandle.WaitOne();
				return new ClientConnection(this, connectionName, hostName, channel.EndOpenConnection(result));
			}
			catch (FaultException<DataphorFault> fault)
			{
				throw DataphorFaultUtility.FaultToException(fault.Detail);
			}
			catch (CommunicationException ce)
			{
				ReportCommunicationError();
				throw CommunicationFailure(ce);
			}
		}

		public void Relinquish(IRemoteServerConnection connection)
		{
			try
			{
				var channel = GetServiceInterface();
				IAsyncResult result = channel.BeginCloseConnection(((ClientConnection)connection).ConnectionHandle, null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndCloseConnection(result);
			}
			catch (FaultException<DataphorFault> fault)
			{
				throw DataphorFaultUtility.FaultToException(fault.Detail);
			}
			catch (CommunicationException ce)
			{
				ReportCommunicationError();
				throw CommunicationFailure(ce);
			}
		}

		#endregion

		#region IServerBase Members

		public string Name
		{
			get 
			{ 
				try
				{
					var channel = GetServiceInterface();
					IAsyncResult result = channel.BeginGetServerName(null, null);
					result.AsyncWaitHandle.WaitOne();
					return channel.EndGetServerName(result);
				}
				catch (FaultException<DataphorFault> fault)
				{
					throw DataphorFaultUtility.FaultToException(fault.Detail);
				}
				catch (CommunicationException ce)
				{
					ReportCommunicationError();
					throw CommunicationFailure(ce);
				}
			}
		}

		public void Start()
		{
			try
			{
				var channel = GetServiceInterface();
				IAsyncResult result = channel.BeginStart(null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndStart(result);
			}
			// FaultException<DataphorFault> derives from CommunicationException, so the typed catch must stay first.
			catch (FaultException<DataphorFault> fault)
			{
				throw DataphorFaultUtility.FaultToException(fault.Detail);
			}
			catch (CommunicationException ce)
			{
				ReportCommunicationError();
				throw CommunicationFailure(ce);
			}
		}

		public void Stop()
		{
			try
			{
				var channel = GetServiceInterface();
				IAsyncResult result = channel.BeginStop(null, null);
				result.AsyncWaitHandle.WaitOne();
				channel.EndStop(result);
			}
			catch (FaultException<DataphorFault> fault)
			{
				throw DataphorFaultUtility.FaultToException(fault.Detail);
			}
			catch (CommunicationException ce)
			{
				ReportCommunicationError();
				throw CommunicationFailure(ce);
			}
		}

		public ServerState State
		{
			get 
			{ 
				try
				{
					var channel = GetServiceInterface();
					IAsyncResult result = channel.BeginGetState(null, null);
					result.AsyncWaitHandle.WaitOne();
					return channel.EndGetState(result);
				}
				catch (FaultException<DataphorFault> fault)
				{
					throw DataphorFaultUtility.FaultToException(fault.Detail);
				}
				catch (CommunicationException ce)
				{
					ReportCommunicationError();
					throw CommunicationFailure(ce);
				}
			}
		}

		public long CacheTimeStamp
		{
			get 
			{ 
				try
				{
					var channel = GetServiceInterface();
					IAsyncResult result = channel.BeginGetCacheTimeStamp(null, null);
					result.AsyncWaitHandle.WaitOne();
					return channel.EndGetCacheTimeStamp(result);
				}
				catch (FaultException<DataphorFault> fault)
				{
					throw DataphorFaultUtility.FaultToException(fault.Detail);
				}
				catch (CommunicationException ce)
				{
					ReportCommunicationError();
					throw CommunicationFailure(ce);
				}
			}
		}

		public long DerivationTimeStamp
		{
			get 
			{ 
				try
				{
					var channel = GetServiceInterface();
					IAsyncResult result = channel.BeginGetDerivationTimeStamp(null, null);
					result.AsyncWaitHandle.WaitOne();
					return channel.EndGetDerivationTimeStamp(result);
				}
				catch (FaultException<DataphorFault> fault)
				{
					throw DataphorFaultUtility.FaultToException(fault.Detail);
				}
				catch (CommunicationException ce)
				{
					ReportCommunicationError();
					throw CommunicationFailure(ce);
				}
			}
		}

		#endregion
	}
}
