/*
	Dataphor
	© Copyright 2000-2012 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.ServiceModel;
using System.ServiceModel.Channels;

using Alphora.Common.WCF;

namespace Alphora.Dataphor.DAE.Contracts
{
	public class DataphorServiceClient<T> : ServiceClient<T> where T : class
	{
		public DataphorServiceClient(Binding binding, EndpointAddress address) : base(binding, address) { }

		/// <summary>A client on the product's own channel, for the connection the arguments describe.</summary>
		/// <param name="endpointURI">The address to connect to.</param>
		/// <param name="securityMode">What this connection's setting asked for; it selects the binding.</param>
		/// <param name="serverCertificateName">The name on the server's certificate, or empty where the address dialled is that name.</param>
		/// <remarks>
		/// Both are the connection's own rather than the process's: the binding is shared by every connection of the same
		/// mode (DataphorServiceUtility.GetBinding), and the certificate name goes on the address, which is per connection
		/// already. There is deliberately no overload without them - a caller that wants an unsecured connection passes
		/// <see cref="ConnectionSecurityMode.Default"/> and says so, rather than getting one by saying nothing.
		/// </remarks>
		public DataphorServiceClient(Uri endpointURI, ConnectionSecurityMode securityMode, string serverCertificateName) 
			: this
			(
				DataphorServiceUtility.GetBinding(securityMode), 
				new EndpointAddress(endpointURI, DataphorServiceUtility.BuildEndpointIdentityCall(serverCertificateName))
			)
		{
			_endpointURI = endpointURI;
			_securityMode = securityMode;
		}

		public DataphorServiceClient(String endpointConfigurationName) : base(endpointConfigurationName) { }

		/// <summary>The address this client was built for; null for a client built from a binding and an address outright.</summary>
		private readonly Uri _endpointURI;

		/// <summary>What this connection's setting asked for; <see cref="ConnectionSecurityMode.Default"/> where nothing said.</summary>
		private readonly ConnectionSecurityMode _securityMode;

		/// <summary>The connection setting that asked for a protected connection, as the person who set it sees it.</summary>
		/// <remarks>
		/// Named in the failure below, because a client reaches a server by two connections with a setting each - the
		/// instance's and the listener's - and an operator told only that "a protected connection failed" cannot tell
		/// which of the two to look at. ListenerClient overrides it with the listener's.
		/// </remarks>
		protected virtual string SecurityModeSettingName
		{
			get { return "SecurityMode"; }
		}

		/// <summary>Says that the server may not be serving a protected connection, for a connection that asked for one.</summary>
		/// <remarks>
		/// Composed here rather than held in a field so that <see cref="SecurityModeSettingName"/> is read from a
		/// constructed object rather than from one still running its base constructor. It is read once per channel, when
		/// that channel is connected, so composing it costs nothing worth saving.
		/// </remarks>
		protected override string ConnectionFailureHint
		{
			get
			{
				if (_securityMode != ConnectionSecurityMode.Transport)
					return null;

				return
					String.Format
					(
						"The connection setting {0} is set to \"{1}\", so this connection to {2} had to be protected (encrypted). A server that is not serving a protected connection cannot be reached by a client that asks for one: check that the instance's configuration sets securetransport, and that ServerCertificateName names what the server's certificate says where that is not the address dialled.",
						SecurityModeSettingName,
						ConnectionSecurityMode.Transport,
						_endpointURI
					);
			}
		}
	}
}
