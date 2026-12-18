/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using CoreWCF.Configuration;

namespace Alphora.Dataphor.DAE.Service
{
	using Alphora.Dataphor.DAE.Server;

	/// <summary>
	/// Finds the certificate an instance configured with <see cref="ServerConfiguration.SecureTransport"/> serves its
	/// encrypted connections with, in the computer's own certificate store, and refuses the start when it cannot.
	/// </summary>
	/// <remarks>
	/// <para>
	/// In the hosting assembly rather than beside <see cref="ServerConfiguration"/>, which only carries the five
	/// settings: reading a certificate store and installing a certificate into a service host are hosting concerns, and
	/// the engine's server assembly has no business with either.
	/// </para>
	/// <para>
	/// A certificate store and never a certificate file with a password, which is the whole of where a certificate comes
	/// from in this design: a private-key password in a machine-readable configuration file is the weakness WS11's
	/// password work exists to remove, and a second instance of it in the same release would be indefensible. The
	/// consequence for an operator is that the certificate has to be imported into the store first, and that the account
	/// the service runs as has to be granted its private key - which is the failure this class most expects to report.
	/// </para>
	/// <para>
	/// Every failure here refuses the start rather than warning. An instance that asked for encryption and got an
	/// unprotected channel instead is exactly the silent downgrade this capability exists to end, so there is no release
	/// of warnings beforehand; the decision is the owner's, 2026-12-17, recorded with WS11's transport-security design.
	/// </para>
	/// </remarks>
	public static class InstanceCertificate
	{
		/// <summary>How long before a certificate expires the server starts saying so in its log, in days.</summary>
		/// <remarks>
		/// The only notice an operator gets before an expiry takes the instance down, the refusal below being what
		/// happens on the day. Thirty days is the renewal window the design chose, and it is not an instance setting:
		/// there is nothing for an instance to gain by shortening its own warning. Documented as thirty days in
		/// docs/users-guide/dataphor-service.md, so change both together.
		/// </remarks>
		private const int ExpiryWarningDays = 30;

		/// <summary>
		/// The certificate the instance's connections are protected with, resolved from the computer's certificate
		/// store; never null, and every way of not having one throws.
		/// </summary>
		/// <param name="instance">The instance's configuration; the five certificate settings are read from it.</param>
		/// <param name="log">Where a notice about the certificate goes - the instance's own log, in a server.</param>
		/// <remarks>
		/// Called once per start, before either of this process's hosts is built, so that a certificate failure refuses
		/// the start before anything is listening. Only a caller that has established that the instance asks for
		/// encryption calls this at all; it does not test <see cref="ServerConfiguration.SecureTransport"/> itself,
		/// because the caller also has to know whether a site's own binding has taken the question over.
		/// </remarks>
		public static X509Certificate2 Resolve(ServerConfiguration instance, Action<LogEntryType, string> log)
		{
			string thumbprint = NormalizeThumbprint(instance.CertificateThumbprint);
			string subjectName = (instance.CertificateSubjectName ?? String.Empty).Trim();
			if ((thumbprint.Length == 0) && (subjectName.Length == 0))
				throw new ServerException(ServerException.Codes.ServerCertificateNotConfigured, instance.Name);

			if ((thumbprint.Length != 0) && (subjectName.Length != 0))
				log
				(
					LogEntryType.Warning,
					String.Format
					(
						"This instance names both a certificate thumbprint and a certificate subject name; the thumbprint is used and the subject name \"{0}\" is ignored. Clear one of the two settings.",
						subjectName
					)
				);

			X509Certificate2 certificate = Select(instance, thumbprint, subjectName, log);
			try
			{
				CheckPrivateKey(instance, certificate);
				CheckCurrentlyValid(instance, certificate);
				WarnIfExpiringSoon(certificate, log);
			}
			catch
			{
				certificate.Dispose();
				throw;
			}
			return certificate;
		}

		/// <summary>The certificate the settings name, out of the store they name; refuses when the store holds none.</summary>
		/// <remarks>
		/// The store is opened read-only and closed again here, and the certificate handed back outlives it: an
		/// <see cref="X509Certificate2"/> read out of a store carries its own copy of the certificate and does not
		/// reference the store handle. Every candidate this does not hand back is disposed, because each one is such a
		/// copy; the one handed back is the caller's to keep for as long as a host is serving on it.
		/// </remarks>
		// NOTE: accepted tradeoff - the selected certificate leaks where the log delegate below throws after it was
		// chosen, the finally releasing only the candidates this did not select. Guarding it was weighed and declined:
		// the only caller's delegate is Server.LogMessage, and a throw there aborts the start, on which path the handle
		// is released by the safe handle's own finalizer. Revisit if a caller ever passes a delegate that may throw and
		// carry on.
		private static X509Certificate2 Select(ServerConfiguration instance, string thumbprint, string subjectName, Action<LogEntryType, string> log)
		{
			string storeName = StoreNameOf(instance);
			List<X509Certificate2> matches = new List<X509Certificate2>();
			X509Certificate2 selected = null;
			try
			{
				using (X509Store store = new X509Store(storeName, instance.CertificateStoreLocation))
				{
					try
					{
						// OpenExistingOnly so that reading a store cannot create one: without it a mistyped certificatestorename
						// leaves an empty store of that name behind on the computer. A store that is not there is then the same
						// refusal as a store holding no such certificate, deliberately - both name the store and both are answered
						// by importing the certificate into it or correcting the setting, and a sixth message would not tell an
						// operator anything the fifth does not.
						store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
					}
					catch (CryptographicException exception)
					{
						throw NoSuchCertificate(instance, storeName, thumbprint, subjectName, exception);
					}

					foreach (X509Certificate2 candidate in store.Certificates)
					{
						if (thumbprint.Length != 0 ? String.Equals(NormalizeThumbprint(candidate.Thumbprint), thumbprint, StringComparison.Ordinal) : SubjectMatches(candidate, subjectName))
							matches.Add(candidate);
						else
							candidate.Dispose();
					}
				}

				if (matches.Count == 0)
					throw NoSuchCertificate(instance, storeName, thumbprint, subjectName, null);

				selected = Preferred(matches);
				if ((matches.Count > 1) && (thumbprint.Length == 0))
					log
					(
						LogEntryType.Information,
						String.Format
						(
							"{0} certificates in the {1}\\{2} certificate store carry the subject name \"{3}\". The one serving this instance's connections is the one of them that expires latest among those currently valid: \"{4}\", thumbprint {5}, valid until {6}.",
							matches.Count,
							instance.CertificateStoreLocation,
							storeName,
							subjectName,
							Describe(selected),
							selected.Thumbprint,
							Moment(selected.NotAfter)
						)
					);
				return selected;
			}
			finally
			{
				foreach (X509Certificate2 match in matches)
					if (!ReferenceEquals(match, selected))
						match.Dispose();
			}
		}

		/// <summary>
		/// The match to serve with: the one that expires latest among those currently valid, or - where none of them is
		/// currently valid - the one that expires latest of all, so that <see cref="CheckCurrentlyValid"/> refuses with
		/// the dates of the best candidate rather than of an arbitrary one.
		/// </summary>
		/// <remarks>
		/// Several matches is not a refusal, deliberately: every certificate renewal puts the old and the new certificate
		/// in the store together for a while, and an instance that refused to start during that overlap would be
		/// unserviceable exactly when someone is working on it.
		/// </remarks>
		private static X509Certificate2 Preferred(List<X509Certificate2> matches)
		{
			DateTime now = DateTime.Now;
			X509Certificate2 best = null;
			foreach (X509Certificate2 match in matches)
				if ((best == null) || Better(match, best, now))
					best = match;
			return best;
		}

		/// <summary>Whether <paramref name="candidate"/> is the better of the two to serve with; see <see cref="Preferred"/>.</summary>
		private static bool Better(X509Certificate2 candidate, X509Certificate2 best, DateTime now)
		{
			bool candidateIsValid = IsCurrentlyValid(candidate, now);
			if (candidateIsValid != IsCurrentlyValid(best, now))
				return candidateIsValid;
			return candidate.NotAfter > best.NotAfter;
		}

		/// <summary>Whether the certificate's own validity period includes <paramref name="now"/>.</summary>
		/// <remarks>NotBefore and NotAfter are local time, so the comparison is against local time too.</remarks>
		private static bool IsCurrentlyValid(X509Certificate2 certificate, DateTime now)
		{
			return (certificate.NotBefore <= now) && (now <= certificate.NotAfter);
		}

		/// <summary>Refuses a certificate whose validity period does not include now, naming both of its dates.</summary>
		private static void CheckCurrentlyValid(ServerConfiguration instance, X509Certificate2 certificate)
		{
			if (IsCurrentlyValid(certificate, DateTime.Now))
				return;

			throw new ServerException
			(
				ServerException.Codes.ServerCertificateNotCurrentlyValid,
				instance.Name,
				Describe(certificate),
				certificate.Thumbprint,
				instance.CertificateStoreLocation,
				StoreNameOf(instance),
				Moment(certificate.NotBefore),
				Moment(certificate.NotAfter)
			);
		}

		/// <summary>
		/// Refuses a certificate whose private key is not there, and one whose private key is there but unreadable by
		/// the account this process runs as - two failures that look identical to an operator and have different
		/// remedies, which is why each has a message of its own.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The unreadable key is the common failure in practice: the Windows service normally runs as the computer
		/// itself, and a certificate an administrator imported by hand carries an access rule naming that administrator
		/// and not the service's account. Reported here rather than left to the first connection, which would fail as a
		/// bare handshake error on a server that had started and said nothing.
		/// </para>
		/// <para>
		/// Checked before the validity period, although the validity period is the cheaper test of the two: a certificate
		/// with no usable private key is not a server certificate at all, and naming that first keeps an operator from
		/// renewing a certificate that would still not work once renewed.
		/// </para>
		/// <para>
		/// Verified by reading rather than by measurement - the measurement needs an account the test suite does not
		/// have. What is read: taking the private key is what raises <see cref="CryptographicException"/> when the key
		/// container cannot be opened, and the three algorithm accessors are asked in turn because a certificate's key
		/// is RSA, ECDSA or DSA and the accessor for the other two answers null rather than throwing. A key object taken
		/// this way is a handle of its own and disposing it leaves the certificate's key alone.
		/// </para>
		/// </remarks>
		private static void CheckPrivateKey(ServerConfiguration instance, X509Certificate2 certificate)
		{
			if (!certificate.HasPrivateKey)
				throw new ServerException
				(
					ServerException.Codes.ServerCertificateHasNoPrivateKey,
					instance.Name,
					Describe(certificate),
					certificate.Thumbprint,
					instance.CertificateStoreLocation,
					StoreNameOf(instance)
				);

			AsymmetricAlgorithm key = null;
			try
			{
				try
				{
					key = certificate.GetRSAPrivateKey();
					if (key == null)
						key = certificate.GetECDsaPrivateKey();
					if (key == null)
						key = certificate.GetDSAPrivateKey();
				}
				catch (CryptographicException exception)
				{
					throw PrivateKeyUnreadable(instance, certificate, exception);
				}

				if (key == null)
					throw PrivateKeyUnreadable(instance, certificate, null);
			}
			finally
			{
				if (key != null)
					key.Dispose();
			}
		}

		private static ServerException PrivateKeyUnreadable(ServerConfiguration instance, X509Certificate2 certificate, Exception innerException)
		{
			return
				new ServerException
				(
					ServerException.Codes.ServerCertificatePrivateKeyUnreadable,
					innerException,
					instance.Name,
					Describe(certificate),
					certificate.Thumbprint,
					instance.CertificateStoreLocation,
					StoreNameOf(instance)
				);
		}

		/// <summary>Writes one line to the instance's log for a certificate inside its last <see cref="ExpiryWarningDays"/> days.</summary>
		private static void WarnIfExpiringSoon(X509Certificate2 certificate, Action<LogEntryType, string> log)
		{
			DateTime now = DateTime.Now;
			if (certificate.NotAfter > now.AddDays(ExpiryWarningDays))
				return;

			log
			(
				LogEntryType.Warning,
				String.Format
				(
					"The certificate this instance serves its encrypted connections with, \"{0}\" (thumbprint {1}), expires on {2}. This instance does not start once it has expired, so renew the certificate and import the replacement into the same store before that date.",
					Describe(certificate),
					certificate.Thumbprint,
					Moment(certificate.NotAfter)
				)
			);
		}

		/// <summary>The refusal for a store that holds no certificate the settings name, naming the store and the value searched for.</summary>
		private static ServerException NoSuchCertificate(ServerConfiguration instance, string storeName, string thumbprint, string subjectName, Exception innerException)
		{
			return
				new ServerException
				(
					ServerException.Codes.ServerCertificateNotFound,
					innerException,
					instance.Name,
					thumbprint.Length != 0
						? String.Format("thumbprint {0}", thumbprint)
						: String.Format("subject name \"{0}\"", subjectName),
					instance.CertificateStoreLocation,
					storeName
				);
		}

		/// <summary>
		/// Whether this certificate is the one <paramref name="subjectName"/> names: the name it is issued to, or its
		/// whole subject, either compared without regard to letter case.
		/// </summary>
		/// <remarks>
		/// Two exact comparisons rather than the substring match the Windows tooling and WCF's own certificate setting
		/// make (X509FindType.FindBySubjectName), deliberately: a substring match answers "example.com" with a
		/// certificate issued to "test.example.com", and a server quietly serving the wrong certificate is worse than a
		/// refusal naming what was searched for. The whole subject is accepted as well as the simple name so that an
		/// operator who copied the distinguished name out of the certificate dialog - "CN=host, O=Example" - is not
		/// told it does not match.
		/// </remarks>
		private static bool SubjectMatches(X509Certificate2 certificate, string subjectName)
		{
			return
				String.Equals(certificate.GetNameInfo(X509NameType.SimpleName, false), subjectName, StringComparison.OrdinalIgnoreCase)
					|| String.Equals(certificate.Subject, subjectName, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// A thumbprint with everything that is not a hexadecimal digit removed and the rest upper-cased, which is what
		/// two thumbprints are compared as.
		/// </summary>
		/// <remarks>
		/// The thumbprint an operator copies out of the Windows certificate dialog carries a space between every byte
		/// pair and, on Windows, an invisible left-to-right mark at the front; pasted into the instance list as it
		/// stands it matches nothing, and the operator is told there is no such certificate while looking straight at
		/// it. This is the single most likely first-run failure of this capability, which is why the comparison is
		/// defined here rather than left to X509FindType.FindByThumbprint, whose normalization has changed between
		/// framework versions.
		/// </remarks>
		private static string NormalizeThumbprint(string thumbprint)
		{
			if (String.IsNullOrEmpty(thumbprint))
				return String.Empty;

			StringBuilder result = new StringBuilder(thumbprint.Length);
			foreach (char character in thumbprint)
				if (((character >= '0') && (character <= '9')) || ((character >= 'A') && (character <= 'F')))
					result.Append(character);
				else if ((character >= 'a') && (character <= 'f'))
					result.Append(Char.ToUpperInvariant(character));
			return result.ToString();
		}

		/// <summary>Installs <paramref name="certificate"/> as the service certificate of every host the builder is building; does nothing for a null one.</summary>
		/// <param name="builder">The host's service builder, after its endpoints have been added.</param>
		/// <param name="certificate">The certificate <see cref="Resolve"/> produced, or null where the instance serves unprotected connections.</param>
		/// <remarks>
		/// <para>
		/// Through the very same extension method a site's own <see cref="DataphorServiceHostHooks.ServiceBuilderHook"/>
		/// would use - ConfigureAllServiceHostBase, which hands a delegate each CoreWCF service host and its Credentials
		/// while that host is being built - and called before that hook, so that a site can still override what the
		/// product installed. That the route reaches each host's credentials is established by running it, in
		/// HostBindingHookTest.TestTheBuilderHookReachesEachHostsServiceCredentials.
		/// </para>
		/// <para>
		/// Null does nothing rather than being refused: both of this process's hosts call this unconditionally, and every
		/// instance that does not ask for a protected connection - which is every instance an existing instance list
		/// describes - has no certificate to install.
		/// </para>
		/// </remarks>
		public static void InstallInto(IServiceBuilder builder, X509Certificate2 certificate)
		{
			if (certificate == null)
				return;

			builder.ConfigureAllServiceHostBase(serviceHost => serviceHost.Credentials.ServiceCertificate.Certificate = certificate);
		}

		/// <summary>The store name as the instance names it, or the default where it names none; for a message.</summary>
		private static string StoreNameOf(ServerConfiguration instance)
		{
			return String.IsNullOrEmpty(instance.CertificateStoreName) ? ServerConfiguration.DefaultCertificateStoreName : instance.CertificateStoreName;
		}

		/// <summary>What a message calls a certificate: the name it is issued to, or its whole subject where it has no simple name.</summary>
		private static string Describe(X509Certificate2 certificate)
		{
			string name = certificate.GetNameInfo(X509NameType.SimpleName, false);
			return String.IsNullOrEmpty(name) ? certificate.Subject : name;
		}

		/// <summary>A certificate date as a message prints it: the invariant date and time, so that a log is readable anywhere.</summary>
		private static string Moment(DateTime value)
		{
			return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
		}
	}
}
