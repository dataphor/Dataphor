/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography.X509Certificates;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using CoreWCF.Configuration;

namespace Alphora.Dataphor.DAE.Service
{
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Contracts;
	using Alphora.Dataphor.DAE.NativeCLI;

	/// <summary>
	/// Starts an instance of the Dataphor server and serves it on the network: the main service and the native CLI
	/// service on the instance's port, and, when the instance should listen, the listener service on the shared
	/// listener port.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The two services of the instance share one .NET Generic Host, of the shape in <see cref="NetTcpServiceHost"/>.
	/// The listener has a second host of its own inside <see cref="ListenerServiceHost"/>, because its port is shared
	/// with every other instance on the machine and a failure to take it must not stop this server; see the remarks on
	/// that class.
	/// </para>
	/// <para>
	/// The host is kept inside this class rather than handed in, so that the console host, the Windows service and
	/// DAE.Client's non-embedded in-process alias keep working unchanged. host-generic-host reshapes those next, and
	/// owns routing this server's log and the Windows event log through Microsoft.Extensions.Logging, which both
	/// hosts here discard.
	/// </para>
	/// <para>
	/// DAE.Client no longer references this assembly: it holds its host as <see cref="IDataphorServiceHost"/> (declared
	/// in the server assembly) and builds it through <see cref="DataphorServiceHostFactory"/>, which a host application
	/// installs with one line. The four members of that interface are implemented here already, so it costs this class
	/// nothing but the declaration; see the remarks on the factory for why the seam exists.
	/// </para>
	/// </remarks>
	public class DataphorServiceHost : IDataphorServiceHost
	{
		private Server _server;
		/// <summary>
		/// Provides in-process access to the hosted server
		/// </summary>
		public IServer Server { get { return _server; } }

		/// <summary>Provides in-process access to the native CLI server, whose sessions carry that interface's liveness clock.</summary>
		/// <remarks>
		/// Beside <see cref="Server"/> and for the same kind of reason, but with one of its own: the test that watches a
		/// native client's keep-alive move its session's clock (<c>NativeServer.GetSessionIdleSeconds</c>) is outside the
		/// server assembly, and the repository has no InternalsVisibleTo convention to use instead - the precedent is
		/// <c>DataphorHost.BuildHost</c>. Null before <c>Start</c> and after <c>Stop</c>, as <see cref="Server"/> is.
		/// </remarks>
		public NativeServer NativeServer { get { return _nativeServer; } }

		private RemoteServer _remoteServer;
		private DataphorService _service;
		private NativeServer _nativeServer;
		private NativeCLIService _nativeService;
		private NativeSessionManager _nativeSessionManager;
		private IHost _host;
		private ListenerServiceHost _listenerServiceHost;
		private bool _secureTransport;

		// NOTE: never disposed, and must not be. It is handed to both of this process's hosts, and CoreWCF holds it for as
		// long as either is serving or tearing down; disposing it on the way out of Stop would be a race against an
		// in-flight handshake for no gain, the certificate's handle being released by the finalizer of the safe handle
		// behind it. Dropping the reference in Stop is all this class does with it.
		private X509Certificate2 _serverCertificate;

		public bool IsActive { get { return _server != null; } }

		/// <summary>Whether this host is serving the listener service.</summary>
		/// <remarks>
		/// False when the instance is configured not to listen, and false when its listener port was already taken, which
		/// is the normal case for the second and later server processes on one machine. Start writes the second case to the
		/// server's log; this is how a caller (or a test) reads it without the log.
		/// </remarks>
		public bool IsListening { get { return _listenerServiceHost != null && _listenerServiceHost.IsStarted; } }

		private string _unsetAdministratorPasswordWarning;
		/// <summary>The warning <see cref="Start()"/> wrote because this instance's administrator account has no password, or null when it wrote none.</summary>
		/// <remarks>
		/// Beside <see cref="IsListening"/> and for the same kind of reason: Start writes it to the server's log, and this is
		/// how a caller - or a test - reads it without the log. There is no log for a test to read, this suite running its
		/// servers with logging off because a logging server in an elevated process also writes the Windows event log.
		/// </remarks>
		public string UnsetAdministratorPasswordWarning { get { return _unsetAdministratorPasswordWarning; } }

		private void CheckInactive()
		{
			if (IsActive)
				throw new ServerException(ServerException.Codes.ServiceActive);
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

		private string _hostName = Environment.MachineName;
		/// <summary>The host name used in both the listening address and the endpoint addresses.</summary>
		/// <remarks>
		/// The machine name by default, which is what 3.1 published, so the addresses a 4.0 server publishes are the
		/// same byte for byte. It is also what gives both address families: for a name CoreWCF opens two listening
		/// sockets on the port, 0.0.0.0 and [::], as the old ServiceHost did, so clients reaching the server by literal
		/// address, by "localhost" and by machine name all connect at once. A literal address binds that address only, and a client
		/// whose name resolves to the other family then pays about two seconds per channel open before the stack falls
		/// back (measured; see "CoreWCF hosting" under WS5 in docs/modernization-plan.md). Set it to listen on one
		/// interface of a multi-homed machine, or on loopback, as the tests do.
		/// </remarks>
		public string HostName
		{
			get { return _hostName; }
			set
			{
				CheckInactive();
				_hostName = value;
			}
		}

		private bool _loggingEnabled = true;
		/// <summary>Whether the hosted server logs; applied to the server before it starts.</summary>
		/// <remarks>
		/// On by default, as a hosted server has always been. A logging server in an elevated process also creates and
		/// writes the Windows event-log source, which a test must not do.
		/// </remarks>
		public bool LoggingEnabled
		{
			get { return _loggingEnabled; }
			set
			{
				CheckInactive();
				_loggingEnabled = value;
			}
		}

		private int _connectionIdleTimeInSeconds = ConnectionManager.IdleTimeInSeconds;
		/// <summary>How long a client connection may go unpinged before this server reclaims it; applied to the service before it is hosted.</summary>
		/// <remarks>
		/// <para>
		/// Five minutes by default, which is what the product serves (<see cref="ConnectionManager.IdleTimeInSeconds"/>),
		/// and a host-object property for the same reason <see cref="HostName"/> and <see cref="LoggingEnabled"/> are: a
		/// <see cref="ServerConfiguration"/> is a compatibility surface read from and written to an operator's instance
		/// list, and this is a knob a host application sets for itself, not a setting an instance carries. The note on
		/// <see cref="ConnectionManager.IdleTimeInSeconds"/> records what it would take to make it an instance setting and
		/// what would have to be true first.
		/// </para>
		/// <para>
		/// The floor is the keep-alive interval of the clients that will connect - two minutes for the shipped client
		/// (<c>LocalServer.DefaultKeepAliveInterval</c>) - and it has to be exceeded by enough to survive a ping that is
		/// late or lost, or a live client is reclaimed between two of its pings. Below one second the server does not
		/// start: the value is passed through unchecked to the <see cref="ConnectionManager"/> constructor, which refuses
		/// it. What this exists for is a test that cannot wait five minutes to watch a reclamation happen.
		/// </para>
		/// </remarks>
		public int ConnectionIdleTimeInSeconds
		{
			get { return _connectionIdleTimeInSeconds; }
			set
			{
				CheckInactive();
				_connectionIdleTimeInSeconds = value;
			}
		}

		private int _nativeSessionIdleTimeInSeconds = NativeSessionManager.IdleTimeInSeconds;
		/// <summary>How long a native CLI session may go uncalled before this server stops it; applied to the watcher built when the server starts.</summary>
		/// <remarks>
		/// <para>
		/// Five minutes by default, which is what the product serves
		/// (<see cref="NativeSessionManager.IdleTimeInSeconds"/>), and a host-object property for the same reason
		/// <see cref="ConnectionIdleTimeInSeconds"/> is: a <see cref="ServerConfiguration"/> is a compatibility surface
		/// read from and written to an operator's instance list, and this is a knob a host application sets for itself,
		/// not a setting an instance carries. The note on <see cref="ConnectionManager.IdleTimeInSeconds"/> records what
		/// it would take to make either of the two thresholds an instance setting and what would have to be true first.
		/// </para>
		/// <para>
		/// The floor is the keep-alive interval of the clients that will connect - two minutes for the shipped client
		/// library (<c>NativeCLISession.DefaultKeepAliveInterval</c>) - and it has to be exceeded by enough to survive a
		/// ping that is late or lost, or a live client's session is reclaimed between two of its pings. Below one second
		/// the server does not start: the value is passed through unchecked to the
		/// <see cref="NativeSessionManager"/> constructor, which refuses it. What this exists for is a test that cannot
		/// wait five minutes to watch a reclamation happen.
		/// </para>
		/// </remarks>
		public int NativeSessionIdleTimeInSeconds
		{
			get { return _nativeSessionIdleTimeInSeconds; }
			set
			{
				CheckInactive();
				_nativeSessionIdleTimeInSeconds = value;
			}
		}

		private string _administratorPassword;
		/// <summary>
		/// Supplies the password to put on the hosted instance's built-in <c>Admin</c> account if the start that follows is
		/// the one that creates that instance's catalog; a null or empty <paramref name="password"/> supplies nothing.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Held until <see cref="Start(ServerConfiguration)"/> hands it to the server it builds, and cleared there, so the
		/// plaintext sits on this object no longer than it has to. Everything else about the value is
		/// <c>Server.SupplyAdministratorPassword</c>'s, which this only passes through: that it is applied as the catalog is
		/// created and on no later start, that a start which creates no catalog reports it through
		/// <c>Server.AdministratorPasswordNotAppliedWarning</c> rather than applying it, and that it is never readable back.
		/// </para>
		/// <para>
		/// A method rather than a property, as on the server and for the same reason, and deliberately not on
		/// <see cref="IDataphorServiceHost"/>: that interface is the seam a host application implements, and nothing in this
		/// chain needs the capability through it - <c>ServerConnection</c>, its one caller, only calls <c>Start</c>.
		/// </para>
		/// </remarks>
		// NOTE: not a ServerConfiguration setting, for the reason recorded at the other end of this chain on
		// Server.SupplyAdministratorPassword: a ServerConfiguration is serialized to the machine's instance list, a
		// world-readable file and a compatibility surface, so a password attribute there would be a worse default than the
		// blank one it replaced. It is a host-object value for the same reason ConnectionIdleTimeInSeconds above is one.
		public void SupplyAdministratorPassword(string password)
		{
			CheckInactive();
			// Normalized here rather than at every use, so "nothing supplied" has one representation; the server normalizes
			// again for the callers that reach it directly.
			_administratorPassword = String.IsNullOrEmpty(password) ? null : password;
		}

		/// <summary>Hosts the instance named by <see cref="InstanceName"/> in this machine's instance list.</summary>
		/// <remarks>Adds a default configuration to the list and saves it when the list has no such instance, as it always has.</remarks>
		public void Start()
		{
			if (!IsActive)
			{
				InstanceManager.Load();

				ServerConfiguration instance = InstanceManager.Instances[_instanceName];
				if (instance == null)
				{
					// Establish a default configuration
					instance = ServerConfiguration.DefaultInstance(_instanceName);
					InstanceManager.Instances.Add(instance);
					InstanceManager.Save();
				}

				Start(instance);
			}
		}

		/// <summary>Hosts the given configuration, without reading or writing this machine's instance list.</summary>
		public void Start(ServerConfiguration instance)
		{
			if (!IsActive)
			{
				try
				{
					_server = new Server();
					instance.ApplyTo(_server);
					_server.LoggingEnabled = _loggingEnabled;
					// Before the start, which is where a first run applies it, and let go of here: this object has no further use for
					// the plaintext, and a start that fails is retried by building a host again rather than by reusing this one.
					if (_administratorPassword != null)
					{
						_server.SupplyAdministratorPassword(_administratorPassword);
						_administratorPassword = null;
					}
					_remoteServer = new RemoteServer(_server);
					_nativeServer = new NativeServer(_server);
					_server.Start();
					try
					{
						// Whether this process's hosts protect their connections, and the certificate they protect them with,
						// are settled once here - before either host is built, so that a certificate this server cannot use
						// refuses the start before anything is listening, rather than after the instance's own endpoints are open
						// and while the listener is being built, which is where resolving per host would put it.
						_secureTransport = instance.SecureTransport && !DataphorServiceHostHooks.HasCustomBinding;
						if (_secureTransport)
							_serverCertificate = InstanceCertificate.Resolve(instance, _server.LogMessage);

						CheckSecuritySettingsCanBeHonoured(instance);
						ReportUnsetAdministratorPassword();

						_server.LogMessage("Creating WCF Service...");
						_service = new DataphorService(_remoteServer, _connectionIdleTimeInSeconds);

						_server.LogMessage("Creating Native CLI Service...");
						_nativeService = new NativeCLIService(_nativeServer);
						_nativeSessionManager = new NativeSessionManager(_nativeServer, _nativeSessionIdleTimeInSeconds);

						_server.LogMessage("Configuring Service Host...");
						_host = BuildHost(instance);

						_server.LogMessage("Opening Service Host...");
						_host.Start();

						// Start the listener
						if (instance.ShouldListen)
						{
							_server.LogMessage("Starting Listener Service...");
							// The same certificate as the instance's own host, and deliberately: one computer's listener and
							// its instances are the same computer, and one certificate names it, which is why there is no
							// second certificate setting. A client that discovers through a protected listener therefore needs
							// a protected discovery connection too, which is why the client keeps two settings.
							_listenerServiceHost = new ListenerServiceHost(_hostName, instance.OverrideListenerPortNumber, _secureTransport, _serverCertificate);
							if (!_listenerServiceHost.IsStarted)
								_server.LogMessage(LogEntryType.Warning, ListenerNotRunningWarning(instance));
						}
						else if (instance.RequireSecureListenerConnection && _secureTransport)
							_server.LogMessage(LogEntryType.Warning, NotHostingTheListenerWarning);
					}
					catch (Exception exception)
					{
						_server.LogError(exception);
						throw;
					}
				}
				// NOTE: Stop runs here with this failure in flight, and Stop rethrows a failure of its own from either
				// host, which would replace it and hide why the server did not start. No stage of Stop is known to fail
				// on this path (the instance port being taken is a test case); if one ever does, capture it instead of
				// letting it win.
				catch
				{
					Stop();
					throw;
				}
			}
		}

		/// <summary>Refuses the start when this instance asks for a secured connection and nothing is securing one.</summary>
		/// <remarks>
		/// <para>
		/// One rule covers both settings: a configuration that asks for a protected connection and cannot get one does not
		/// serve. <see cref="ServerConfiguration.SecureTransport"/> says <em>serve encrypted</em>, and
		/// <see cref="ServerConfiguration.RequireSecureConnection"/> and
		/// <see cref="ServerConfiguration.RequireSecureListenerConnection"/> say <em>do not serve at all unless the
		/// connection is encrypted</em>. Neither of those two had ever reached a binding, here or in 3.1 (decision D17 in
		/// docs/modernization-plan.md), and until the transport-security capability landed this warned and started anyway.
		/// The refusal is the owner's decision of 2026-12-17, taken without a transitional period - carrying an existing
		/// server or catalog forward is not wanted - so it lands in the same release as the warning it replaces.
		/// </para>
		/// <para>
		/// Silent when a site has supplied its own binding, and for the unchanged reason: that binding may well protect the
		/// transport, and the product must not judge a channel it did not build.
		/// </para>
		/// <para>
		/// Silent too for an instance that sets securetransport, whose connections - its own endpoints and the listener it
		/// hosts - really are protected. An instance that sets securetransport and cannot load its certificate is refused by
		/// <see cref="InstanceCertificate"/> instead, whose message is the more specific of the two; that is why the
		/// certificate is resolved before this runs rather than after it.
		/// </para>
		/// <para>
		/// This asks about the <em>configuration</em>, so it is answered before anything listens. The one carve-out - an
		/// instance that requires a secured listener connection and is not itself hosting the computer's shared listener -
		/// asks about what <em>happened</em>, so it can only be answered once the listener host has tried for its port; it
		/// is <see cref="UnseenListenerNote"/>, and it warns. Keep that sequencing.
		/// </para>
		/// </remarks>
		// NOTE: an InvalidOperationException rather than an error code of its own, as DataphorServiceHostHooks.BuildBinding
		// raises for a hook that returns no binding: this assembly has no error-code table, and the failure reaches an
		// operator as the service failing to start, with the message in the server's log from Start's own catch.
		private void CheckSecuritySettingsCanBeHonoured(ServerConfiguration instance)
		{
			if (_secureTransport || DataphorServiceHostHooks.HasCustomBinding || !(instance.RequireSecureConnection || instance.RequireSecureListenerConnection))
				return;

			// The file's own attribute spellings, which is what an operator searches the instance list for.
			string settings =
				instance.RequireSecureConnection
					? (instance.RequireSecureListenerConnection ? "requiresecureconnection and requiresecurelistenerconnection" : "requiresecureconnection")
					: "requiresecurelistenerconnection";

			// Said in the message rather than made a special case of: the setting is about the connection a client of this
			// instance makes, and a client that found this instance through the computer's listener is exactly what it is
			// about, so an instance hosting no listener of its own is refused on it just the same.
			string listenerNote =
				instance.RequireSecureListenerConnection
					? " requiresecurelistenerconnection is refused this way whether or not this instance hosts the computer's listener itself (shouldlisten), because it is the connection a client of this instance makes that the setting requires to be encrypted, and a client that discovers this instance through that listener is the case it is about."
					: String.Empty;

			// NOTE: accepted tradeoff - the file is named rather than the path it resolves to, which
			// InstanceManager.InstanceDirectory would give without creating anything (GetInstanceDirectory is the one that
			// creates). Start(ServerConfiguration) is also reached with a configuration that never came from that file - the
			// test fixtures, and any host application that builds one - where a resolved path would name a file the setting is
			// not in. Revisit if an operator is ever found hunting for the list.
			throw new InvalidOperationException
			(
				String.Format
				(
					"This instance is configured to require a secured connection ({0}, set on this instance in this computer's instance list, {1}), and nothing is securing one, so it does not serve: its connections would not be encrypted, which is what that setting exists to prevent. There are two ways out. Set securetransport on this instance and name the certificate to serve with (certificatethumbprint, or certificatesubjectname), which encrypts both this instance's own connections and the listener it hosts; or remove what is set from the instance configuration, which changes nothing else about how the instance runs.{2} A host application that supplies a binding of its own through DataphorServiceHostHooks.BuildBindingCall is left alone by this check, the product having no way to know what such a channel protects.",
					settings,
					InstanceManager.InstanceConfigurationFileName,
					listenerNote
				)
			);
		}

		/// <summary>The sentence both listener warnings carry, where the instance requires a secured listener connection.</summary>
		/// <remarks>
		/// The one place in this design where a setting named <em>require</em> does not refuse, which is why the operator's
		/// guide states it in those terms rather than leaving it to be discovered. There is one listener per computer, shared
		/// by every instance on it, so whichever server starts first decides what that listener serves, and an instance that
		/// is not the one hosting it cannot see what it serves. That state is reached two ways - another process already
		/// holds the port, or this instance asks to host no listener (shouldlisten) - and both leave this instance's own
		/// configuration consistent: the listener it would itself host would be protected. Refusing the start over a
		/// listener another process is serving would be a worse failure than the one the setting guards against.
		/// </remarks>
		// NOTE: neither warning is tested. The port-already-held one needs two hosts racing for one listener port, which
		// this suite treats as environment-dependent (the known test case is the instance port, not the listener's); the
		// shouldlisten one needs securetransport, and so a certificate the suite does not have. What the carve-out adds is
		// a sentence rather than a decision. If it ever has to become a refusal, it needs a two-host fixture first.
		private const string UnseenListenerNote =
			" This instance requires a secured listener connection (requiresecurelistenerconnection) and cannot tell whether the listener that is running provides one, it being another process's; an instance that is not itself hosting the computer's listener is the one case where that setting warns instead of refusing to serve.";

		/// <summary>The warning for an instance that hosts no listener of its own, and so is served by one it cannot see.</summary>
		/// <remarks>
		/// Its own endpoints are protected - nothing without securetransport reaches here, the check above having refused it
		/// - but a client that discovers this instance does so through another process's listener, which is the connection
		/// <see cref="ServerConfiguration.RequireSecureListenerConnection"/> is about. Said where the port-already-held case
		/// is said, and for the same reason: the two are one carve-out reached two ways, and silence in either would leave an
		/// operator believing a requirement was being kept that nothing here can keep.
		/// </remarks>
		private const string NotHostingTheListenerWarning =
			"This instance does not host the computer's listener (shouldlisten is not set), so a client discovers it through the listener another process serves this computer with." + UnseenListenerNote;

		/// <summary>The warning for a listener that could not take its port, with the sentence an instance requiring a secured listener connection adds to it.</summary>
		private string ListenerNotRunningWarning(ServerConfiguration instance)
		{
			return
				String.Format
				(
					"The listener service is not running: its port is already in use, usually by the listener of another instance on this machine. This machine's instances are then discoverable through that listener rather than through this server.{0} The error reported was: {1}",
					instance.RequireSecureListenerConnection ? UnseenListenerNote : String.Empty,
					_listenerServiceHost.StartFailureMessage
				);
		}

		/// <summary>Writes one warning to the server's log when this instance's administrator account has no password.</summary>
		/// <remarks>
		/// <para>
		/// The built-in <c>Admin</c> account is created with an empty password - <c>Engine.InternalRegisterCoreSystemObjects</c>,
		/// on the first start against a new catalog - and no right can ever be revoked from it, so an instance nobody has
		/// hardened accepts a full-rights login from anyone who can reach its port. Until now the only way to find that out
		/// was to look.
		/// </para>
		/// <para>
		/// Here rather than in the engine, because a blank administrator password is an exposure only once something is
		/// listening: the in-process test harness and every server fixture start a full server - <c>Server.IsEngine</c> is
		/// false - create a catalog and log in as <c>Admin</c> with no password, and are reachable by nobody. Warning from
		/// the engine would fire on every one of those and teach everyone to ignore the message.
		/// </para>
		/// <para>
		/// Nothing about login behaviour changes: a blank-password <c>Admin</c> login keeps working exactly as it did. Whether
		/// a new instance should be <i>required</i> to have an administrator password, and which of the ways an instance comes
		/// into existence that would cover, is a separate question for the product's owner - the WS11 work item
		/// <c>security-admin-default</c> in docs/modernization-plan.md - and this warning stays useful for the instances that
		/// already exist whichever way it is settled.
		/// </para>
		/// </remarks>
		// NOTE: unlike CheckSecuritySettingsCanBeHonoured above, this has no DataphorServiceHostHooks.HasCustomBinding escape,
		// and the asymmetry is deliberate: that check judges the channel, which a site-supplied binding may well have
		// protected, whereas a blank administrator password is weak over any channel, protected or not.
		// NOTE: written before the endpoints open, where the check above also runs, so a start that then fails to take its
		// port leaves this warning in the log for an instance that never came up. Harmless, and now the only report left
		// here, the other having become a refusal; if an operator is ever misled by it, move it after _host.Start().
		private void ReportUnsetAdministratorPassword()
		{
			// The same test Server.SaveSecurity makes to decide whether a catalog rebuild script has to carry the
			// administrator's password, and it has to stay the same test: Schema.SecurityUtility.HashPassword returns
			// String.Empty for the empty password rather than hashing it, so the empty string is the stored form of no
			// password - its own remarks say why that is load-bearing. AdminUser is the user the catalog store
			// resolved on a later start, and SetUserPassword mutates that same instance, so this is the current stored value
			// rather than first-run state.
			if (_server.AdminUser.Password != String.Empty)
				return;

			_unsetAdministratorPasswordWarning =
				"This instance's Admin account has no password, and this instance is about to be served on the network: anyone who can reach its port can then log in as Admin, from which no right can be revoked. Set a password for it - execute SetPassword('Admin', '<the password>') against this instance, or edit the Admin user in Dataphoria's Manage Users form - and this warning stops at the next start. Nothing is refused in the meantime: a login as Admin with no password keeps working exactly as it did.";

			_server.LogMessage(LogEntryType.Warning, _unsetAdministratorPasswordWarning);
		}

		/// <summary>
		/// The instance's own two endpoints on one host: the main service, and the native CLI service at a path below
		/// it. Both addresses are the ones DataphorServiceUtility builds, which is the compatibility surface.
		/// </summary>
		/// <remarks>
		/// The binding, and a last look at the builder once both endpoints are added, come from
		/// <see cref="DataphorServiceHostHooks"/>, so that a deployment can replace what this server listens with.
		/// </remarks>
		// NOTE: the instance's port number reaches Kestrel unchecked. An instance list written by hand, or carried over
		// from 3.x, can hold portnumber="0"; what Kestrel then does with it has not been established, and a server on an
		// ephemeral port would still register and be advertised as port 0, so clients could not reach it. If an upgraded
		// instance ever shows up as started but unreachable, check the port here and refuse a configuration that cannot
		// be served rather than starting on it.
		private IHost BuildHost(ServerConfiguration instance)
		{
			CoreWCF.Channels.Binding binding = DataphorServiceHostHooks.BuildBinding(_secureTransport);
			X509Certificate2 certificate = _serverCertificate;
			DataphorService service = _service;
			NativeCLIService nativeService = _nativeService;

			return
				NetTcpServiceHost.Build
				(
					_hostName,
					instance.PortNumber,
					// How "new ServiceHost(_service)" is spelled on CoreWCF: with InstanceContextMode.Single on the service
					// class, CoreWCF resolves the service type from dependency injection and makes that object the well-known
					// singleton, so every call reaches the instances built above.
					services =>
					{
						services.AddSingleton(service);
						services.AddSingleton(nativeService);
					},
					builder =>
					{
						builder.AddService<DataphorService>();
						builder.AddServiceEndpoint<DataphorService, IDataphorService>(binding, new Uri(DataphorServiceUtility.BuildInstanceURI(_hostName, instance.PortNumber, instance.Name)));
						builder.AddService<NativeCLIService>();
						builder.AddServiceEndpoint<NativeCLIService, INativeCLIService>(binding, new Uri(DataphorServiceUtility.BuildNativeInstanceURI(_hostName, instance.PortNumber, instance.Name)));
						// Before the site's hook, so that a site can still override what the product installed; nothing at all
						// when there is no certificate, which is every instance that does not set securetransport.
						InstanceCertificate.InstallInto(builder, certificate);
						DataphorServiceHostHooks.ServiceBuilderHook(builder);
					}
				);
		}

		/// <summary>
		/// Stops everything Start built, in the reverse order, and tolerates a half-built state: Start's own failure
		/// path calls this, so a stage may find a host that was built but never started, an engine server that was
		/// created but never started, or a null service.
		/// </summary>
		public void Stop()
		{
			// A failure to stop either host is captured rather than thrown from here, so that it cannot leave the engine
			// server running; the first one is rethrown once everything else is stopped.
			Exception hostError = null;

			ListenerServiceHost listenerServiceHost = _listenerServiceHost;
			_listenerServiceHost = null;
			if (listenerServiceHost != null)
			{
				try
				{
					listenerServiceHost.Dispose();
				}
				catch (Exception exception)
				{
					hostError = exception;
				}
			}

			IHost host = _host;
			_host = null;
			if (host != null)
			{
				try
				{
					// The host is stopped before the service is disposed: the other order leaves an in-flight call
					// reaching a disposed server.
					NetTcpServiceHost.Stop(host);
				}
				catch (Exception exception)
				{
					if (hostError == null)
						hostError = exception;
				}
			}

			if (_service != null)
			{
				_service.Dispose();
				_service = null;
			}

			// Before the RemoteServer and the engine below, which is what makes the bounded join in its Dispose
			// sufficient and keeps a sweep from running while the engine is being torn down.
			if (_nativeSessionManager != null)
			{
				_nativeSessionManager.Dispose();
				_nativeSessionManager = null;
			}

			_nativeService = null;
			_nativeServer = null;
			_unsetAdministratorPasswordWarning = null;
			// Dropped rather than disposed; the field's own note says why. After both hosts above, so that nothing lets go
			// of it while a host could still be serving on it.
			_serverCertificate = null;
			_secureTransport = false;

			if (_remoteServer != null)
			{
				_remoteServer.Dispose();
				_remoteServer = null;
			}

			if (_server != null)
			{
				_server.Stop();
				_server = null;
			}

			if (hostError != null)
				ExceptionDispatchInfo.Capture(hostError).Throw();
		}
	}
}
