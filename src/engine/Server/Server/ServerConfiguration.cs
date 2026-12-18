/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.ComponentModel;
using System.Security.Cryptography.X509Certificates;

using Alphora.Dataphor.Windows;

namespace Alphora.Dataphor.DAE.Server
{
	/// <summary>
	/// Defines the configuration of a single instance of a Dataphor server.
	/// </summary>
	public class ServerConfiguration
	{
		public const int DefaultPortNumber = 8061;
		public const string DefaultLocalInstanceName = "LocalInstance";
		public const int DefaultLocalPortNumber = 8062;
		
		private string _name;
		public string Name
		{
			get { return _name; }
			set { _name = value; }
		}
		
		private int _portNumber;
		public int PortNumber
		{
			get { return _portNumber; }
			set { _portNumber = value; }
		}
		
		// NOTE: the [DefaultValue] attributes on the nine properties below decide what a saved instance list contains -
		// BOP omits a property whose value equals its default - and the user guide's instance-configuration section
		// documents that. Adding or removing one changes the file an operator sees, so amend
		// docs/users-guide/dataphor-service.md in the same change.
		private bool _requireSecureConnection;
		/// <summary>
		/// Indicates whether or not the server will require all remote connections to use a secure channel.
		/// </summary>
		/// <remarks>
		/// <em>Do not serve at all unless the connection is encrypted</em>, where <see cref="SecureTransport"/> says
		/// <em>serve encrypted</em>. An instance that sets this and has nothing protecting its connections
		/// <strong>does not start</strong>; the check is DataphorServiceHost's, in the hosting assembly, because these
		/// settings only mean anything once something is listening.
		/// </remarks>
		[DefaultValue(false)]
		public bool RequireSecureConnection
		{
			get { return _requireSecureConnection; }
			set { _requireSecureConnection = value; }
		}
		
		private bool _shouldListen = true;
		[DefaultValue(true)]
		public bool ShouldListen
		{
			get { return _shouldListen; }
			set { _shouldListen = value; }
		}
		
		private int _overrideListenerPortNumber;
		[DefaultValue(0)]
		public int OverrideListenerPortNumber
		{
			get { return _overrideListenerPortNumber; }
			set { _overrideListenerPortNumber = value; }
		}
		
		private bool _requireSecureListenerConnection;
		/// <summary>The same requirement as <see cref="RequireSecureConnection"/>, for the connection a client makes to the computer's listener.</summary>
		/// <remarks>
		/// Refused the same way and in the same place, with the one carve-out stated there: an instance whose own
		/// configuration would serve a protected listener but which is not the one hosting the computer's shared listener
		/// - the port was already taken, or it asks to host none - warns instead, not being able to see what the listener
		/// that is running serves.
		/// </remarks>
		[DefaultValue(false)]
		public bool RequireSecureListenerConnection
		{
			get { return _requireSecureListenerConnection; }
			set { _requireSecureListenerConnection = value; }
		}
		
		private bool _secureTransport;
		/// <summary>Whether this instance serves its connections encrypted, with the certificate the four settings below name.</summary>
		/// <remarks>
		/// <para>
		/// This says <em>serve encrypted</em>, where <see cref="RequireSecureConnection"/> says <em>do not serve at all
		/// unless the connection is encrypted</em>; the two are separate so that an instance can be given a certificate
		/// before anything is made to depend on it. An instance list written before this setting existed carries neither
		/// it nor a certificate, so it reads as False and the instance behaves exactly as it did.
		/// </para>
		/// <para>
		/// An instance that sets this and cannot load its certificate <strong>does not start</strong>: serving unprotected
		/// connections out of a configuration that asked for encryption is the silent downgrade this setting exists to
		/// end. The refusals, and what each one means, are InstanceCertificate's in the hosting assembly.
		/// </para>
		/// </remarks>
		[DefaultValue(false)]
		public bool SecureTransport
		{
			get { return _secureTransport; }
			set { _secureTransport = value; }
		}
		
		/// <summary>The store <see cref="CertificateStoreName"/> names, when the instance's own list does not say.</summary>
		public const StoreLocation DefaultCertificateStoreLocation = StoreLocation.LocalMachine;
		
		/// <summary>The store the server looks in when the instance's own list does not say; the personal store.</summary>
		public const string DefaultCertificateStoreName = "My";
		
		private StoreLocation _certificateStoreLocation = DefaultCertificateStoreLocation;
		/// <summary>Which of the computer's two certificate stores the certificate is in.</summary>
		/// <remarks>
		/// The machine's own store by default, which is where a certificate a service can read is kept: the Windows
		/// service normally runs as the computer rather than as a person, and a person's store is unreadable from it.
		/// The <see cref="StoreLocation"/> enumeration rather than a string, so that a value the instance list cannot
		/// mean is refused when the file is read rather than when the server starts.
		/// </remarks>
		[DefaultValue(DefaultCertificateStoreLocation)]
		public StoreLocation CertificateStoreLocation
		{
			get { return _certificateStoreLocation; }
			set { _certificateStoreLocation = value; }
		}
		
		private string _certificateStoreName = DefaultCertificateStoreName;
		/// <summary>Which store inside <see cref="CertificateStoreLocation"/> the certificate is in; "My", the personal store, by default.</summary>
		/// <remarks>
		/// A string rather than the <see cref="StoreName"/> enumeration, so that a custom store an administrator created
		/// and opens by name works; the enumeration's own names ("My", "Root", "TrustedPeople", ...) are accepted because
		/// they are what that name is.
		/// </remarks>
		[DefaultValue(DefaultCertificateStoreName)]
		public string CertificateStoreName
		{
			get { return _certificateStoreName; }
			set { _certificateStoreName = value; }
		}
		
		private string _certificateThumbprint = String.Empty;
		/// <summary>The certificate, named exactly; empty to find it by <see cref="CertificateSubjectName"/> instead.</summary>
		/// <remarks>
		/// Wins over <see cref="CertificateSubjectName"/> where both are given, and the server says so in its log once.
		/// The value is compared with spaces, invisible marks and letter case disregarded, because the thumbprint an
		/// operator copies out of the Windows certificate dialog carries all three.
		/// </remarks>
		[DefaultValue("")]
		public string CertificateThumbprint
		{
			get { return _certificateThumbprint; }
			set { _certificateThumbprint = value; }
		}
		
		private string _certificateSubjectName = String.Empty;
		/// <summary>The name the certificate is issued to, used when no <see cref="CertificateThumbprint"/> is given.</summary>
		/// <remarks>
		/// Among the certificates in the store whose name this is, the one that expires latest of those currently valid
		/// is taken, so that the overlap every renewal creates is not a refusal; the server logs which it took.
		/// </remarks>
		[DefaultValue("")]
		public string CertificateSubjectName
		{
			get { return _certificateSubjectName; }
			set { _certificateSubjectName = value; }
		}
		
		private string _libraryDirectories;
		public string LibraryDirectories
		{
			get { return _libraryDirectories; }
			set { _libraryDirectories = value; }
		}
		
		private string _instanceDirectory;
		public string InstanceDirectory
		{
			get { return _instanceDirectory; }
			set { _instanceDirectory = value; }
		}
		
		private string _catalogStoreClassName;
		public string CatalogStoreClassName
		{
			get { return _catalogStoreClassName; }
			set { _catalogStoreClassName = value; }
		}
		
		private string _catalogStoreConnectionString;
		public string CatalogStoreConnectionString
		{
			get { return _catalogStoreConnectionString; }
			set { _catalogStoreConnectionString = value; }
		}
		
		private Schema.DeviceSettings _deviceSettings = new Schema.DeviceSettings();
		public Schema.DeviceSettings DeviceSettings
		{
			get { return _deviceSettings; }
		}
		
		public void ApplyTo(Server server)
		{
			server.Name = _name;
			server.LibraryDirectory = _libraryDirectories;
			server.InstanceDirectory = _instanceDirectory;
			server.CatalogStoreClassName = _catalogStoreClassName;
			server.CatalogStoreConnectionString = _catalogStoreConnectionString;
			server.DeviceSettings.AddRange(_deviceSettings);
		}
		
		public static ServerConfiguration DefaultInstance(string instanceName)
		{
			ServerConfiguration instance = new ServerConfiguration();
			instance.Name = String.IsNullOrEmpty(instanceName) ? Engine.DefaultServerName : instanceName;
			instance.PortNumber = DefaultPortNumber;
			instance.LibraryDirectories = Path.Combine(PathUtility.GetInstallationDirectory(), Server.DefaultLibraryDirectory);
			return instance;
		}
		
		public static ServerConfiguration DefaultLocalInstance()
		{
			ServerConfiguration instance = new ServerConfiguration();
			instance.Name = DefaultLocalInstanceName;
			instance.PortNumber = DefaultLocalPortNumber; // don't use the same default port as the service
			instance.LibraryDirectories = Path.Combine(PathUtility.GetInstallationDirectory(), Server.DefaultLibraryDirectory);
			return instance;
		}
	}
}
