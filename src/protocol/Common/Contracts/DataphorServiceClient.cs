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
		}

		public DataphorServiceClient(String endpointConfigurationName) : base(endpointConfigurationName) { }
	}
}
