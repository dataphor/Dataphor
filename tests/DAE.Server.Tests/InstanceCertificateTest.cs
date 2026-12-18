/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Security;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Contracts;
using Alphora.Dataphor.DAE.Service;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// An instance that sets <c>securetransport</c>: the certificate it is found by, the five ways of not having one,
	/// and the encrypted connection it then serves.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The certificates are made here and installed into <c>CurrentUser\My</c>, never <c>LocalMachine</c> - which is the
	/// product's default and is the machine's own state - and each is taken out again in teardown whatever the case did.
	/// The in-process host runs under this test's own account, so a certificate in that store is readable by it.
	/// </para>
	/// <para>
	/// Two of the cases that reach the wire build a channel factory of their own, because what they are about is the
	/// channel: whether the binding encrypts, and whether the server's name is checked. The other two go through the
	/// shipped client stack - <c>ClientServer</c> under a <c>LocalServer</c>, as a connection alias assembles it - which
	/// is the end-to-end capability, and which could not be asked for a protected connection at all until
	/// security-transport-client lifted the refusal that D17 put in.
	/// </para>
	/// <para>
	/// Every case that reaches the wire turns the client's certificate checking off, a self-signed certificate chaining
	/// to nothing, and does so through <see cref="DataphorServiceUtility.ServiceEndpointHook"/> - the same extension
	/// point a deployment with that problem would use. The product ships chain trust and deliberately has no setting for
	/// turning it off; nothing here changes that.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: two servers in one process share the engine's static state (see the note on
	// TestServerInstance), the hooks these cases assert around are process-wide, and the certificate store is the
	// account's.
	public class InstanceCertificateTest
	{
		/// <summary>The password the certificate is carried from its own key container into the store's under; it leaves this process in nothing.</summary>
		private const string TransferPassword = "InstanceCertificateTest";

		private const string InstanceName = "InstanceCertificate";

		/// <summary>The store every certificate here goes into: the account's own personal store, never the machine's.</summary>
		private const StoreLocation TestStoreLocation = StoreLocation.CurrentUser;

		/// <summary>What this fixture installed, so that teardown takes it out again whatever the case did.</summary>
		private readonly List<X509Certificate2> _installed = new List<X509Certificate2>();

		/// <summary>
		/// Takes every certificate this case installed out of the store and deletes the key container it left behind,
		/// and puts the process-wide hooks back.
		/// </summary>
		[TearDown]
		public void TearDown()
		{
			try
			{
				foreach (X509Certificate2 certificate in _installed)
					Uninstall(certificate);
			}
			finally
			{
				_installed.Clear();
				DataphorServiceHostHooks.RevertHooksToDefault();
				DataphorServiceUtility.RevertHooksToDefault();
			}
		}

		/// <summary>
		/// The capability: an instance that sets securetransport serves its connections encrypted, and real work crosses
		/// that channel. Nothing short of a call completing establishes it - that the host was built with a protected
		/// binding proves only that it was built.
		/// </summary>
		/// <remarks>
		/// The client is given the certificate's name as the endpoint identity, which it needs whatever its certificate
		/// checking is set to; TestTheServerNameIsCheckedWithCertificateCheckingOff is that half's own case.
		/// </remarks>
		[Test]
		public void TestAnInstanceWithSecureTransportServesAnEncryptedConnection()
		{
			string certificateName = NewCertificateName();
			X509Certificate2 certificate = Install(certificateName, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			WithAProtectedHost
			(
				"SecureTransportServes",
				instance => instance.CertificateThumbprint = certificate.Thumbprint,
				portNumber => Assert.That(ServerNameOverTheWire(portNumber, certificateName), Is.EqualTo(InstanceName))
			);
		}

		/// <summary>
		/// The behaviour nobody would guess, and so the one most worth pinning: a protected connection checks the name on
		/// the server's certificate against the address it dialled on every connection, <em>even with the certificate
		/// itself unchecked</em>. So the certificate's name is a per-connection fact a client has to be able to state,
		/// which is what the endpoint identity is for.
		/// </summary>
		[Test]
		public void TestTheServerNameIsCheckedWithCertificateCheckingOff()
		{
			string certificateName = NewCertificateName();
			X509Certificate2 certificate = Install(certificateName, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			WithAProtectedHost
			(
				"SecureTransportIdentity",
				instance => instance.CertificateThumbprint = certificate.Thumbprint,
				portNumber =>
				{
					Exception error =
						Assert.Catch
						(
							() => ServerNameOverTheWire(portNumber, String.Empty),
							"A protected connection to a server whose certificate does not name the address dialled was completed, so nothing checks the server's name."
						);
					// The identity check and not some other failure of the connection: measured 2026-12-18, the failure is a
					// MessageSecurityException reading "Identity check failed for outgoing message. The expected DNS identity of
					// the remote endpoint was '127.0.0.1' but the remote endpoint provided DNS claim '<the certificate's name>'".
					Assert.That(error, Is.InstanceOf<MessageSecurityException>(), "The connection failed as something other than the server-name check. Actual: " + error);
					// Both names, because a message naming only one of them leaves an operator unable to tell which end is
					// wrong: the address dialled is what the client expected the certificate to say.
					Assert.That(error.ToString(), Does.Contain(HostedInstance.LoopbackAddress), "The identity-check failure does not name the address dialled. Actual: " + error);
					Assert.That(error.ToString(), Does.Contain(certificateName), "The identity-check failure does not name what the server's certificate says. Actual: " + error);

					Assert.DoesNotThrow
					(
						() => ServerNameOverTheWire(portNumber, certificateName),
						"The same connection was refused with the certificate's own name supplied as the endpoint identity, so there is no way for a client to reach a server whose certificate does not name its address."
					);
				}
			);
		}

		/// <summary>
		/// The capability as an application meets it: the client the product ships, asked for an encrypted connection by
		/// the setting a connection alias carries, reaches an encrypting instance and does real work on a session over
		/// that connection. The case that proves the mechanism above builds its own channel; this one proves that the
		/// shipped client builds the same thing from the alias's own settings.
		/// </summary>
		/// <remarks>
		/// The alias's <c>ServerCertificateName</c> is what makes this reachable at all - the address dialled is a
		/// loopback address and the certificate names neither it nor this machine - which is also the half of this that
		/// cannot be read off the code: see TestTheServerNameIsCheckedWithCertificateCheckingOff.
		/// </remarks>
		[Test]
		public void TestTheShippedClientConnectsToAnInstanceWithSecureTransport()
		{
			string certificateName = NewCertificateName();
			X509Certificate2 certificate = Install(certificateName, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			WithAProtectedHost
			(
				"SecureTransportShippedClient",
				instance => instance.CertificateThumbprint = certificate.Thumbprint,
				portNumber =>
				{
					TurnTheClientsCertificateCheckingOff();

					using (ProtocolClient client = new ProtocolClient(HostedInstance.LoopbackAddress, InstanceName, portNumber, ConnectionSecurityMode.Transport, certificateName))
						client.OnProcess(process => Assert.That(process.Evaluate("1 + 1", null).AsNative, Is.EqualTo(2), "A session opened over an encrypted connection could not evaluate an expression."));
				}
			);
		}

		/// <summary>
		/// A certificate name that is not what the server's certificate says fails the connection rather than connecting
		/// unchecked, which is the whole of what naming the server buys: a client that accepted any name would be
		/// encrypted against whoever answered the address.
		/// </summary>
		[Test]
		public void TestTheShippedClientRefusesAServerWhoseCertificateNameIsWrong()
		{
			X509Certificate2 certificate = Install(NewCertificateName(), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			WithAProtectedHost
			(
				"SecureTransportWrongName",
				instance => instance.CertificateThumbprint = certificate.Thumbprint,
				portNumber =>
				{
					TurnTheClientsCertificateCheckingOff();

					Exception error =
						Assert.Catch
						(
							() => { using (new ProtocolClient(HostedInstance.LoopbackAddress, InstanceName, portNumber, ConnectionSecurityMode.Transport, "not-this-server.invalid")) { } },
							"A client naming a certificate the server does not have connected anyway."
						);
					// The name is what failed, and both names are in the chain: the client's expectation and what the server
					// actually presented. Measured 2026-12-18 as a MessageSecurityException from the channel, which the
					// client reports as its own error with that exception beneath it.
					Assert.That(error.ToString(), Does.Contain("not-this-server.invalid"), "The failure does not name what the client expected the certificate to say. Actual: " + error);
				}
			);
		}

		/// <summary>
		/// A thumbprint copied out of the Windows certificate dialog carries a space between every byte pair and, on
		/// Windows, an invisible left-to-right mark at the front. Pasted into the instance list as it stands it has to
		/// resolve all the same: an operator who is told there is no such certificate while looking straight at it is the
		/// most likely first-run failure of this whole capability.
		/// </summary>
		[Test]
		public void TestAThumbprintPastedFromTheCertificateDialogResolves()
		{
			X509Certificate2 certificate = Install(NewCertificateName(), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			using (X509Certificate2 resolved = Resolve(Settings(AsPastedFromTheDialog(certificate.Thumbprint), String.Empty), new List<string>()))
				Assert.That(resolved.Thumbprint, Is.EqualTo(certificate.Thumbprint), "A thumbprint with the dialog's spaces and leading mark resolved to a different certificate, or to none.");
		}

		/// <summary>Nothing in the store matches: refused, naming the store it looked in and the value it searched for.</summary>
		[Test]
		public void TestNothingMatchedIsRefusedNamingTheStoreAndTheValue()
		{
			// A thumbprint of the right shape that no certificate can have: 40 hexadecimal digits of one value.
			string thumbprint = new String('A', 40);
			ServerException error = Refusal(Settings(thumbprint, String.Empty), ServerException.Codes.ServerCertificateNotFound);
			Assert.That(error.Message, Does.Contain(thumbprint), "The refusal does not name the value searched for. Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain(TestStoreLocation.ToString()), "The refusal does not name the store location looked in. Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain(ServerConfiguration.DefaultCertificateStoreName), "The refusal does not name the store looked in. Actual: " + error.Message);
		}

		/// <summary>securetransport with no certificate named at all: refused, naming both settings that would name one.</summary>
		[Test]
		public void TestSecureTransportWithNoCertificateNamedIsRefused()
		{
			ServerException error = Refusal(Settings(String.Empty, String.Empty), ServerException.Codes.ServerCertificateNotConfigured);
			Assert.That(error.Message, Does.Contain("certificatethumbprint"), "The refusal does not name the thumbprint setting. Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain("certificatesubjectname"), "The refusal does not name the subject-name setting. Actual: " + error.Message);
		}

		/// <summary>
		/// A certificate imported without its private key - a <c>.cer</c> rather than a <c>.pfx</c> - is refused as
		/// itself. Its own message, because the remedy differs from every other refusal here: import the file that
		/// carries the key.
		/// </summary>
		[Test]
		public void TestACertificateWithNoPrivateKeyIsRefused()
		{
			X509Certificate2 certificate = InstallWithoutItsPrivateKey(NewCertificateName());
			ServerException error = Refusal(Settings(certificate.Thumbprint, String.Empty), ServerException.Codes.ServerCertificateHasNoPrivateKey);
			Assert.That(error.Message, Does.Contain(".pfx"), "The refusal does not say what to import instead. Actual: " + error.Message);
		}

		/// <summary>An expired certificate is refused, with both of its dates, so that an operator can see it is the dates and not the lookup.</summary>
		[Test]
		public void TestAnExpiredCertificateIsRefusedWithItsDates()
		{
			DateTimeOffset notBefore = DateTimeOffset.UtcNow.AddDays(-400);
			DateTimeOffset notAfter = DateTimeOffset.UtcNow.AddDays(-30);
			X509Certificate2 certificate = Install(NewCertificateName(), notBefore, notAfter);

			ServerException error = Refusal(Settings(certificate.Thumbprint, String.Empty), ServerException.Codes.ServerCertificateNotCurrentlyValid);
			Assert.That(error.Message, Does.Contain(certificate.NotBefore.ToString("yyyy-MM-dd")), "The refusal does not name the date the certificate became valid. Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain(certificate.NotAfter.ToString("yyyy-MM-dd")), "The refusal does not name the date the certificate expired. Actual: " + error.Message);
		}

		/// <summary>
		/// Several certificates carrying one subject name is the ordinary state of a store during a renewal, so it is not
		/// a refusal: the one that expires latest among those currently valid is served with, and the server says in its
		/// log which one that was. Without the log line an operator has no way to tell which of two certificates a server
		/// picked up.
		/// </summary>
		[Test]
		public void TestTheLatestExpiringSubjectMatchIsTakenAndLogged()
		{
			string certificateName = NewCertificateName();
			X509Certificate2 expiringSooner = Install(certificateName, DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddDays(30));
			X509Certificate2 expiringLater = Install(certificateName, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));

			List<string> log = new List<string>();
			using (X509Certificate2 resolved = Resolve(Settings(String.Empty, certificateName), log))
			{
				Assert.That(resolved.Thumbprint, Is.EqualTo(expiringLater.Thumbprint), "The certificate taken is not the one of the two that expires latest.");
				Assert.That(resolved.Thumbprint, Is.Not.EqualTo(expiringSooner.Thumbprint));
			}

			Assert.That(String.Join(Environment.NewLine, log), Does.Contain(expiringLater.Thumbprint), "Nothing in the log says which of the matching certificates was taken.");
		}

		/// <summary>
		/// A site that supplied its own binding owns that channel, so the product reads none of the certificate settings
		/// and refuses nothing: an instance with securetransport and a thumbprint matching nothing still starts. Cheap on
		/// purpose - what the hook does to the channel is HostBindingHookTest's subject, and this is only about the
		/// product keeping out of it.
		/// </summary>
		[Test]
		public void TestASiteSuppliedBindingTakesTheCertificateSettingsOutOfPlay()
		{
			DataphorServiceHostHooks.BuildBindingCall = secureTransport => DataphorServiceHostBinding.Build(false);
			Assert.That(DataphorServiceHostHooks.HasCustomBinding, Is.True, "A replaced BuildBindingCall is still reported as the product's own binding.");

			Assert.DoesNotThrow
			(
				() =>
					WithAProtectedHost
					(
						"SecureTransportCustomBinding",
						instance => instance.CertificateThumbprint = new String('B', 40),
						portNumber => { }
					),
				"A server refused to start over a certificate setting at a site whose own binding the product has no business second-guessing."
			);
		}

		#region Resolving

		/// <summary>An instance configured to serve protected connections with the given certificate settings, and nothing else.</summary>
		/// <remarks>No directories and no store class: these cases call the resolver rather than starting a server.</remarks>
		private static ServerConfiguration Settings(string thumbprint, string subjectName)
		{
			ServerConfiguration instance = new ServerConfiguration();
			instance.Name = InstanceName;
			instance.SecureTransport = true;
			instance.CertificateStoreLocation = TestStoreLocation;
			instance.CertificateThumbprint = thumbprint;
			instance.CertificateSubjectName = subjectName;
			return instance;
		}

		/// <summary>Resolves the certificate the way a starting server does, collecting what it wrote to the log.</summary>
		/// <remarks>
		/// The log is collected rather than read back from a server's own, this suite running its servers with logging off
		/// (see the root AGENTS.md); the delegate is the same one <c>DataphorServiceHost</c> passes.
		/// </remarks>
		private static X509Certificate2 Resolve(ServerConfiguration instance, List<string> log)
		{
			return InstanceCertificate.Resolve(instance, (entryType, description) => log.Add(entryType + ": " + description));
		}

		/// <summary>Resolves, expecting the given refusal, and hands back the exception for the case to read.</summary>
		private static ServerException Refusal(ServerConfiguration instance, ServerException.Codes code)
		{
			Exception error = Assert.Catch(() => Resolve(instance, new List<string>()), "The certificate resolved rather than being refused.");
			Assert.That(error, Is.InstanceOf<ServerException>(), "Actual: " + error);
			Assert.That((long)((ServerException)error).Code, Is.EqualTo((long)code), "The refusal carries the wrong error code. Actual: " + error);
			return (ServerException)error;
		}

		/// <summary>A thumbprint as the Windows certificate dialog hands it over: byte pairs apart, with the invisible left-to-right mark it prefixes.</summary>
		private static string AsPastedFromTheDialog(string thumbprint)
		{
			System.Text.StringBuilder result = new System.Text.StringBuilder();
			result.Append('‎');
			for (int index = 0; index < thumbprint.Length; index += 2)
			{
				if (index > 0)
					result.Append(' ');
				result.Append(Char.ToLowerInvariant(thumbprint[index]));
				result.Append(Char.ToLowerInvariant(thumbprint[index + 1]));
			}
			return result.ToString();
		}

		#endregion

		#region Serving

		/// <summary>
		/// Starts a server of this suite's own that serves protected connections, runs <paramref name="body"/> against its
		/// port, and stops it.
		/// </summary>
		/// <param name="configure">Fills in the certificate settings; everything else about the instance is set here.</param>
		// NOTE: this helper, Install and Uninstall are this fixture's own, and an encrypting instance is a thing only this
		// fixture needs so far - security-transport, the one ticket left in the chain, refuses to *start* and wants no
		// certificate. If a second fixture ever needs an encrypting instance, lift these three into tests/TestFixtures
		// beside HostedInstance rather than copying them; until then a shared fixture would be one caller's abstraction.
		private static void WithAProtectedHost(string instanceName, Action<ServerConfiguration> configure, Action<int> body)
		{
			string directory = TestEnvironment.NewDirectory(instanceName);
			try
			{
				TestEnvironment.CopyLibraries(Path.Combine(directory, TestServerInstance.LibrariesFolderName), new string[0]);

				int portNumber = HostedInstance.ReserveLoopbackPorts(1)[0];
				// Not listening: the client below is given the instance's port outright, so the listener is out of the path,
				// which is what keeps this case about the instance's own endpoints.
				ServerConfiguration instance = HostedInstance.Configuration(InstanceName, directory, portNumber, false, 0);
				instance.SecureTransport = true;
				instance.CertificateStoreLocation = TestStoreLocation;
				configure(instance);

				DataphorServiceHost host = HostedInstance.NewHost();
				try
				{
					host.Start(instance);
					body(portNumber);
				}
				finally
				{
					host.Stop();
				}
			}
			finally
			{
				TestEnvironment.TryDeleteDirectory(directory);
			}
		}

		/// <summary>
		/// Stops this process's clients checking the certificate chain, which a self-signed test certificate has none of.
		/// </summary>
		/// <remarks>
		/// Through <see cref="DataphorServiceUtility.ServiceEndpointHook"/>, which is the extension point a deployment
		/// that cannot install a root certificate would use, and the reason the product needs no setting of its own for
		/// this. Process-wide, like every hook on that class, and put back by this fixture's teardown. The cases that
		/// build their own channel factory set the same thing on it directly, having no need of a hook to reach it.
		/// </remarks>
		private static void TurnTheClientsCertificateCheckingOff()
		{
			DataphorServiceUtility.ServiceEndpointHook =
				endpoint =>
				{
					// Searched rather than asked for by type: this platform's ServiceEndpoint.EndpointBehaviors is a plain
					// KeyedCollection, not the KeyedByTypeCollection whose Find<T> the classic client had.
					ClientCredentials credentials = null;
					foreach (IEndpointBehavior behavior in endpoint.EndpointBehaviors)
						if (behavior is ClientCredentials clientCredentials)
							credentials = clientCredentials;

					Assert.That(credentials, Is.Not.Null, "A channel factory's endpoint carries no ClientCredentials, so a client's certificate checking cannot be reached through the endpoint hook.");
					credentials.ServiceCertificate.SslCertificateAuthentication = NoCertificateChecking();
				};
		}

		/// <summary>Certificate checking off and no revocation look-up; what a self-signed certificate needs of a client.</summary>
		private static X509ServiceCertificateAuthentication NoCertificateChecking()
		{
			return
				new X509ServiceCertificateAuthentication
				{
					CertificateValidationMode = X509CertificateValidationMode.None,
					RevocationMode = X509RevocationMode.NoCheck
				};
		}

		/// <summary>
		/// Asks the server for its name over a protected connection built here rather than by the product: the product's
		/// own protected binding, and the server's certificate name as the endpoint identity.
		/// </summary>
		/// <param name="serverCertificateName">The name on the server's certificate, or empty for no endpoint identity at all.</param>
		/// <remarks>
		/// Its own channel because what these two cases are about is the channel. The shipped client's own path is
		/// TestTheShippedClientConnectsToAnInstanceWithSecureTransport.
		/// </remarks>
		private static string ServerNameOverTheWire(int portNumber, string serverCertificateName)
		{
			EndpointAddress address =
				new EndpointAddress
				(
					new Uri(DataphorServiceUtility.BuildInstanceURI(HostedInstance.LoopbackAddress, portNumber, InstanceName)),
					DataphorServiceUtility.BuildEndpointIdentityCall(serverCertificateName)
				);

			ChannelFactory<IClientDataphorService> factory = new ChannelFactory<IClientDataphorService>(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), address);
			try
			{
				factory.Credentials.ServiceCertificate.SslCertificateAuthentication = NoCertificateChecking();

				IClientDataphorService channel = factory.CreateChannel();
				IAsyncResult result = channel.BeginGetServerName(null, null);
				result.AsyncWaitHandle.WaitOne();
				return channel.EndGetServerName(result);
			}
			finally
			{
				factory.Abort();
			}
		}

		#endregion

		#region The certificates

		/// <summary>A name no other certificate on this machine can have, so that a case cannot match one it did not make.</summary>
		private static string NewCertificateName()
		{
			return "dataphor-test-" + Guid.NewGuid().ToString("N") + ".invalid";
		}

		/// <summary>Makes a self-signed server certificate, installs it into this account's personal store, and records it for teardown.</summary>
		/// <remarks>
		/// The key has to outlive this process for the server to serve with it: a certificate's private key is persisted
		/// only when it arrives in the store through a key container, so the certificate is exported as a PKCS#12 blob in
		/// memory and loaded back with PersistKeySet. Teardown deletes that container again.
		/// </remarks>
		private X509Certificate2 Install(string certificateName, DateTimeOffset notBefore, DateTimeOffset notAfter)
		{
			X509Certificate2 certificate;
			using (X509Certificate2 ephemeral = NewCertificate(certificateName, notBefore, notAfter))
				certificate =
					X509CertificateLoader.LoadPkcs12
					(
						ephemeral.Export(X509ContentType.Pkcs12, TransferPassword),
						TransferPassword,
						X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet
					);

			_installed.Add(certificate);
			AddToStore(certificate);
			return certificate;
		}

		/// <summary>Installs only the public half of a new certificate, which is what importing a <c>.cer</c> file leaves in the store.</summary>
		private X509Certificate2 InstallWithoutItsPrivateKey(string certificateName)
		{
			X509Certificate2 certificate;
			using (X509Certificate2 ephemeral = NewCertificate(certificateName, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365)))
				certificate = X509CertificateLoader.LoadCertificate(ephemeral.Export(X509ContentType.Cert));

			_installed.Add(certificate);
			AddToStore(certificate);
			return certificate;
		}

		/// <summary>A self-signed certificate for server authentication, with its own name as a subject alternative name.</summary>
		/// <remarks>
		/// The subject alternative name is what a client checks the server's name against; a certificate carrying only a
		/// common name would make the identity cases below say more about name-matching fallbacks than about Dataphor.
		/// </remarks>
		private static X509Certificate2 NewCertificate(string certificateName, DateTimeOffset notBefore, DateTimeOffset notAfter)
		{
			using (RSA key = RSA.Create(2048))
			{
				CertificateRequest request = new CertificateRequest("CN=" + certificateName, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
				request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
				request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
				// 1.3.6.1.5.5.7.3.1 is server authentication, which is what this certificate is for.
				request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
				SubjectAlternativeNameBuilder alternativeNames = new SubjectAlternativeNameBuilder();
				alternativeNames.AddDnsName(certificateName);
				request.CertificateExtensions.Add(alternativeNames.Build());
				return request.CreateSelfSigned(notBefore, notAfter);
			}
		}

		private static void AddToStore(X509Certificate2 certificate)
		{
			using (X509Store store = new X509Store(StoreName.My, TestStoreLocation))
			{
				store.Open(OpenFlags.ReadWrite);
				store.Add(certificate);
			}
		}

		/// <summary>Takes the certificate out of the store and deletes the key container it left behind; never throws.</summary>
		private static void Uninstall(X509Certificate2 certificate)
		{
			try
			{
				using (X509Store store = new X509Store(StoreName.My, TestStoreLocation))
				{
					store.Open(OpenFlags.ReadWrite);
					store.Remove(certificate);
				}
			}
			catch (Exception exception)
			{
				TestContext.WriteLine("Removing the test certificate " + certificate.Thumbprint + " from the store failed: " + exception.Message);
			}

			DeleteKeyContainer(certificate);

			certificate.Dispose();
		}

		/// <summary>
		/// Deletes the private key container PersistKeySet created, so that a run leaves nothing behind in this account's
		/// key store; best effort, because a leftover key container is litter and not a failure of what is being tested.
		/// </summary>
		private static void DeleteKeyContainer(X509Certificate2 certificate)
		{
			try
			{
				if (!certificate.HasPrivateKey)
					return;

				using (RSA key = certificate.GetRSAPrivateKey())
				{
					RSACng cngKey = key as RSACng;
					if (cngKey != null)
						cngKey.Key.Delete();
					else
					{
						RSACryptoServiceProvider provider = key as RSACryptoServiceProvider;
						if (provider != null)
							provider.PersistKeyInCsp = false;
					}
				}
			}
			catch (Exception exception)
			{
				TestContext.WriteLine("Deleting the test certificate's key container failed: " + exception.Message);
			}
		}

		#endregion
	}
}
