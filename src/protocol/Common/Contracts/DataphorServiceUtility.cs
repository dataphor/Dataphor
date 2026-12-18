//#define USENAMEDPIPES

/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.ServiceModel.Channels;
using System.ServiceModel;
using System.ServiceModel.Description;

namespace Alphora.Dataphor.DAE.Contracts
{
	public enum ConnectionSecurityMode { Default, None, Transport };

	public static class DataphorServiceUtility
	{
		public const int DefaultListenerPortNumber = 8060;

		/// <summary>The listener port a client looks on when it is given no override; <see cref="DefaultListenerPortNumber"/> unless a host application sets it.</summary>
		/// <remarks>
		/// <para>
		/// Process-wide and read at every connection, not a per-connection setting: a caller that wants one connection to
		/// look elsewhere passes an override port instead (ClientServer's overrideListenerPortNumber, the server link tag
		/// OverrideListenerPortNumber). Set it from the host application's own start-up code before anything connects, as
		/// with the hooks on this class.
		/// </para>
		/// <para>
		/// The client half of the protocol only, deliberately. A server's own listener port is already settable per
		/// instance through ServerConfiguration.OverrideListenerPortNumber, which is the configured route and the one a
		/// host takes, and ListenerServiceHost resolves a concrete port from it before it calls
		/// <see cref="BuildListenerURI"/> - so this member reaches no host and there is nothing to keep in step.
		/// </para>
		/// <para>
		/// Not put back by <see cref="RevertHooksToDefault"/>, which exists to restore the binding and endpoint hooks and
		/// clears the bindings they built: a port is not a hook, and folding it in would make a call about bindings change
		/// where clients look for a listener. A caller that sets this restores it itself.
		/// </para>
		/// <para>
		/// The default is unchanged, so a deployment that sets nothing behaves exactly as before. tests/DAE.Server.Tests
		/// sets it for the one case that needs a client to find a listener on a dynamically chosen port - the second
		/// Dataphor server the ServerLink coverage script links to.
		/// </para>
		/// </remarks>
		public static int ListenerPortNumber { get; set; } = DefaultListenerPortNumber;

		private static object _syncHandle = new Object();

		// The two keys the binding table has. Default and None share the unsecured one deliberately: both describe the
		// same channel, and a second object describing it would split the cache of open channel factories in
		// Alphora.Common.WCF.ServiceClient<T>, which is keyed on a comparison that compares bindings by object identity
		// (Alphora.Common.WCF.EndpointDescriptor.Equals). Both classes say so in their own remarks.
		private const int UnsecuredBindingKey = 0;
		private const int SecuredBindingKey = 1;

		/// <summary>One binding per security configuration, indexed by <see cref="BindingKey"/>; see <see cref="GetBinding"/>.</summary>
		private static readonly Binding[] _bindings = new Binding[2];
		
		private static string GetScheme()
		{
			#if USENAMEDPIPES
			return Uri.UriSchemeNetPipe;
			#else
			return Uri.UriSchemeNetTcp;
			#endif
		}
		
		public static string BuildInstanceURI(string hostName, int portNumber, string instanceName)
		{
			#if USENAMEDPIPES
			return String.Format("{0}://{1}/{2}/service", GetScheme(), hostName, instanceName);
			#else
			return String.Format("{0}://{1}:{2}/{3}/service", GetScheme(), hostName, portNumber, instanceName);
			#endif
		}
		
		public static string BuildNativeInstanceURI(string hostName, int portNumber, string instanceName)
		{
			#if USENAMEDPIPES
			return String.Format("{0}://{1}/{2}/service/native", GetScheme(), hostName, instanceName);
			#else
			return String.Format("{0}://{1}:{2}/{3}/service/native", GetScheme(), hostName, portNumber, instanceName);
			#endif
		}

		public static string BuildListenerURI(string hostName, int overridePortNumber)
		{
			#if USENAMEDPIPES
			return String.Format("{0}://{1}/listener/service", GetScheme(), hostName);
			#else
			return String.Format("{0}://{1}:{2}/listener/service", GetScheme(), hostName, overridePortNumber == 0 ? ListenerPortNumber : overridePortNumber);
			#endif
		} 		
	
		public const int MaxMessageLength = 2147483647;

		// The default is declared before the field that starts out holding it, because C# runs static field initialisers
		// in textual order and the other order would leave BuildBindingCall null. It is one delegate instance so that
		// HasCustomBinding can compare by reference; naming the method again would build a second delegate and make "is
		// this still ours" a question about delegate equality rather than identity. The host half of the binding,
		// DataphorServiceHostHooks in the hosting assembly, is built the same way for the same reason.
		private static readonly Func<ConnectionSecurityMode, Binding> _defaultBuildBindingCall = DefaultBuildBinding;

		/// <summary>Builds the binding a client connects with, for the security configuration it is asked to build for.</summary>
		/// <remarks>
		/// Called once per key - <see cref="ConnectionSecurityMode.Transport"/> for a secured connection,
		/// <see cref="ConnectionSecurityMode.Default"/> for an unsecured one - and the result held for the life of the
		/// process; see <see cref="GetBinding"/>. A hook that ignores the argument connects both kinds of caller with one
		/// binding, which is exactly what a hook taking no argument did.
		/// </remarks>
		public static Func<ConnectionSecurityMode, Binding> BuildBindingCall = _defaultBuildBindingCall;

		/// <summary>Builds the identity a client checks the server against, from the name on the server's certificate.</summary>
		/// <remarks>
		/// Read once per connection rather than once per process, because the name is a per-connection fact: see
		/// <see cref="DefaultBuildEndpointIdentity"/>. The empty name - no name configured - is the common case and must
		/// produce no identity at all.
		/// </remarks>
		public static Func<string, EndpointIdentity> BuildEndpointIdentityCall = DefaultBuildEndpointIdentity;

		public static Action<ServiceEndpoint> ServiceEndpointHook = DefaultServiceEndpointHook;

		private static void DefaultServiceEndpointHook(ServiceEndpoint endpoint)
		{
			// - Does nothing
		}

		/// <summary>The identity a client checks the server against: none unless a certificate name was given.</summary>
		/// <param name="serverCertificateName">The name on the server's certificate, or empty where the address dialled is that name.</param>
		/// <remarks>
		/// <para>
		/// A secured connection checks the name on the server's certificate against the address it dialled on every
		/// connection, even where checking the certificate itself is off - measured, and recorded in the design this work
		/// is built from. So the name cannot be a process-wide answer: a client that discovers through one host and
		/// connects to another needs a different one per connection, which is why this hook takes it.
		/// </para>
		/// <para>
		/// An empty name produces no identity rather than an identity on the empty string, which would fail every check.
		/// </para>
		/// </remarks>
		private static EndpointIdentity DefaultBuildEndpointIdentity(string serverCertificateName)
		{
			if (String.IsNullOrEmpty(serverCertificateName))
				return null;
			// Constructed rather than built through EndpointIdentity.CreateDnsIdentity, which no longer exists on this
			// platform; the concrete identity types do.
			return new DnsEndpointIdentity(serverCertificateName);
		}

		public static void RevertHooksToDefault()
		{
			lock(_syncHandle)
			{
				BuildBindingCall = _defaultBuildBindingCall;
				BuildEndpointIdentityCall = DefaultBuildEndpointIdentity;
				ServiceEndpointHook = DefaultServiceEndpointHook;
				// Every memoized binding goes with the hook that built it, not just the one a connection has used. Left
				// behind, a site's own binding outlives the revert and every client built afterwards still connects with it,
				// which is the one thing a caller asking for the product's hooks back is asking not to happen.
				Array.Clear(_bindings, 0, _bindings.Length);
			}
		}

		/// <summary>False while the binding is the product's own; how a caller tells whether a site has replaced it.</summary>
		/// <remarks>
		/// What this is for: <see cref="CheckSecurityMode"/> must not refuse a secured connection at a site whose own
		/// binding may well secure the transport. It asks about the binding alone, and deliberately: transport security
		/// lives in a binding element, so <see cref="ServiceEndpointHook"/> on its own - an endpoint behaviour over the
		/// product's unsecured binding - secures nothing and is not a reason to stay quiet. The host half of the protocol
		/// carries the same member on DataphorServiceHostHooks, in the hosting assembly.
		/// </remarks>
		public static bool HasCustomBinding
		{
			get { return !ReferenceEquals(BuildBindingCall, _defaultBuildBindingCall); }
		}

		/// <summary>Refuses a connection setting that asks for transport security, which nothing in this version reaches.</summary>
		/// <param name="mode">What a connection setting asked for; only <see cref="ConnectionSecurityMode.Transport"/> is refused.</param>
		/// <param name="settingName">The setting as the person who set it sees it; the message names it.</param>
		/// <remarks>
		/// <para>
		/// None of the product's secured-connection settings reaches a binding yet. <see cref="DefaultBuildBinding"/> can
		/// build a secured one, but nothing asks it for one, because this check refuses
		/// <see cref="ConnectionSecurityMode.Transport"/> at every client surface before a connection is made;
		/// security-transport-client is the ticket that lifts the refusal and makes that binding reachable. Until then,
		/// connecting unsecured anyway would defeat exactly what the setting asked for, and on the client the person who set
		/// it is the person connecting, so the request is refused instead of being ignored. Default and None are not
		/// refused: both mean an unsecured connection, which is what they get.
		/// </para>
		/// <para>
		/// Nothing is refused once <see cref="HasCustomBinding"/> holds. A site that supplies its own binding owns that
		/// channel's security - supplying one is the only route there has ever been to a secured Dataphor connection - and
		/// the product must not second-guess a channel it did not build.
		/// </para>
		/// <para>
		/// NotSupportedException rather than a new error code, following the precedent of the ClientConfigurationName
		/// refusal in ClientServer.Open: this assembly has no reference to the engine assembly where ServerException lives,
		/// and this is the same category of failure, a setting this version cannot honour.
		/// </para>
		/// </remarks>
		public static void CheckSecurityMode(ConnectionSecurityMode mode, string settingName)
		{
			if ((mode == ConnectionSecurityMode.Transport) && !HasCustomBinding)
				throw new NotSupportedException
				(
					String.Format
					(
						"The connection setting {0} is set to \"{1}\", but the connection this version of Dataphor builds carries no transport security, so the request cannot be honoured and no unsecured connection is made in its place. Either set it to \"{2}\" or \"{3}\", both of which connect unsecured, or supply a binding that secures the transport by setting DataphorServiceUtility.BuildBindingCall from the host application's own start-up code before connecting.",
						settingName,
						ConnectionSecurityMode.Transport,
						ConnectionSecurityMode.Default,
						ConnectionSecurityMode.None
					)
				);
		}

		/// <summary>The product's own binding for one security configuration; the default of <see cref="BuildBindingCall"/>.</summary>
		private static Binding DefaultBuildBinding(ConnectionSecurityMode mode)
		{
			var messageEncodingElement = new BinaryMessageEncodingBindingElement();
			messageEncodingElement.ReaderQuotas.MaxArrayLength = MaxMessageLength;
			messageEncodingElement.ReaderQuotas.MaxStringContentLength = MaxMessageLength;

			#if USENAMEDPIPES
			// NOTE: this branch does not compile on this platform at all - NamedPipeTransportBindingElement is not in the
			// .NET WCF client packages (measured 2026-12-18 by building this project with the define set, which failed on
			// exactly this line). So the define is dead rather than merely off, and the secured branch below, which refuses
			// under it, is verified by reading rather than by compiling. Nothing to do while nothing builds it: the failure
			// is a compile error, so no deployment can meet it by accident. If named pipes are ever wanted back, the work is
			// a transport this platform has, not a repair of this line.
			NamedPipeTransportBindingElement transportElement = new NamedPipeTransportBindingElement();
			#else
			TcpTransportBindingElement transportElement = new TcpTransportBindingElement();
			#endif

			transportElement.MaxBufferSize = MaxMessageLength;
			transportElement.MaxReceivedMessageSize = MaxMessageLength;

			CustomBinding binding;
			if (mode == ConnectionSecurityMode.Transport)
			{
				#if USENAMEDPIPES
				// The named-pipe transport has no equivalent of the stream security below, so under USENAMEDPIPES there is
				// nothing to build a secured binding out of. Refused rather than answered with the unsecured binding, which
				// every caller would then take for a secured one.
				throw new NotSupportedException("A secured connection cannot be built while this assembly is compiled with USENAMEDPIPES: the named-pipe transport carries no transport security. Compile without that define, or supply a binding that secures the transport by setting DataphorServiceUtility.BuildBindingCall.");
				#else
				// One element, between the encoding and the transport, which is where a stream upgrade sits; the host half
				// adds the matching element on its side.
				// NOTE: nothing in the product reaches this branch yet. CheckSecurityMode refuses Transport at every client
				// surface before a connection is built, and security-transport-client is the ticket that lifts that refusal;
				// until it lands, this binding is reached only by the tests that assert what is in it. It is built here so
				// that the table's two keys mean something and can be tested - not left half done.
				binding = new CustomBinding(messageEncodingElement, new SslStreamSecurityBindingElement(), transportElement);
				#endif
			}
			else
				binding = new CustomBinding(messageEncodingElement, transportElement);

			// NOTE: accepted tradeoff - the send and receive time-outs are infinite, and stay so. A D4 script may
			// legitimately run for hours, so a time-out short enough to cut off a client call that has wedged would also
			// cut off correct work, which is the worse defect of the two. What made an infinite time-out dangerous was a
			// client call that by construction could never be answered: the development environment held one
			// (.System.Debug.WaitForPause()) open for the whole of a debugging session, and
			// bug-attaching-a-session-can-wedge-the-development-environment replaced it with a bounded poll. Revisit if
			// another call of that kind appears - not because a call is merely slow. The host half of the binding carries
			// the same note, at DataphorServiceHostBinding.Build.
			binding.SendTimeout = TimeSpan.MaxValue;
			binding.ReceiveTimeout = TimeSpan.MaxValue;
			return binding;
		}

		/// <summary>The key <paramref name="mode"/> takes in the binding table: secured, or unsecured.</summary>
		private static int BindingKey(ConnectionSecurityMode mode)
		{
			return mode == ConnectionSecurityMode.Transport ? SecuredBindingKey : UnsecuredBindingKey;
		}

		/// <summary>The mode a key's binding is built for, which is the key's own mode and not the caller's.</summary>
		/// <remarks>
		/// A hook is asked to build for Transport or for Default, never for None: None shares the unsecured key, so a hook
		/// that answered it differently would hand back a binding every later Default caller would be given as well.
		/// </remarks>
		private static ConnectionSecurityMode BindingMode(int key)
		{
			return key == SecuredBindingKey ? ConnectionSecurityMode.Transport : ConnectionSecurityMode.Default;
		}

		/// <summary>The binding a connection of the given security mode is made with; one per key, held for the life of the process.</summary>
		/// <param name="mode">What the connection's setting asked for; Default and None share one binding, Transport has its own.</param>
		/// <remarks>
		/// <para>
		/// Two keys, so at most two live bindings, each stable for as long as the hooks are. That is a requirement rather
		/// than an optimization: ServiceClient&lt;T&gt;'s cache of open channel factories is keyed on EndpointDescriptor,
		/// which compares bindings by object identity, so a binding built per connection would silently turn that cache
		/// off - a channel factory built and opened per client and per instance-discovery call, nothing failing, just that
		/// work done again every time. The address is not part of the binding for the same reason reversed: it is already
		/// part of that cache's key.
		/// </para>
		/// <para>
		/// NOTE: a key's binding is built by the first connection of that key made anywhere in the process, so a hook
		/// installed after that reaches no channel of that key - and HasCustomBinding reports it as installed, so
		/// CheckSecurityMode stays quiet too: the connection is unsecured and says nothing. With two keys that is per key,
		/// so a hook installed after an unsecured connection but before any secured one reaches the secured key only.
		/// Install the hook from start-up code, as its own documentation says.
		/// </para>
		/// </remarks>
		public static Binding GetBinding(ConnectionSecurityMode mode)
		{
			int key = BindingKey(mode);
			Binding binding = _bindings[key];
			if (binding == null)
			{
				lock (_syncHandle)
				{
					// Double-checked per key rather than for the table as a whole, so that two threads asking for different
					// keys at once each get their own entry and neither loses it.
					binding = _bindings[key];
					if (binding == null)
					{
						binding = BuildBindingCall(BindingMode(key));
						// Refused here rather than inside the channel stack, which would fail deep in a connection with nothing
						// in the message to say that a hook produced the null. The host half refuses the same way, at
						// DataphorServiceHostHooks.BuildBinding.
						if (binding == null)
							throw new InvalidOperationException("DataphorServiceUtility.BuildBindingCall returned no binding. A hook installed in place of the default must return one.");
						_bindings[key] = binding;
					}
				}
			}

			return binding;
		}
	}
}
