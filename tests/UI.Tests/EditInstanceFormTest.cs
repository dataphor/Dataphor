/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Security.Cryptography.X509Certificates;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The instance dialog's transport-security fields: an instance's certificate settings come back out of them as they
	/// went in.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class EditInstanceFormTest
	{
		/// <summary>
		/// The contract that matters about these settings and this dialog: an operator who opens an encrypting instance to
		/// change something unrelated must not have its encryption quietly turned off by the save. Applied onto a
		/// <em>fresh</em> configuration rather than back onto the one it was set from, so that what is asserted is the six
		/// values travelling through the dialog's own fields rather than the object identity <c>ApplyToConfiguration</c>
		/// deliberately keeps - which is what <c>security-transport-instance-configuration</c> made it do, and what this
		/// also pins.
		/// </summary>
		/// <remarks>
		/// The thumbprint carries the spaces the Windows certificate dialog puts between its byte pairs, because that is
		/// what an operator pastes: the dialog accepts the value and stores it as it was typed, the server disregarding the
		/// spaces when it compares.
		/// </remarks>
		[Test]
		public void TheTransportSecuritySettingsComeBackOutAsTheyWentIn()
		{
			ServerConfiguration opened = new ServerConfiguration();
			opened.Name = "Encrypting";
			opened.PortNumber = 8061;
			opened.RequireSecureConnection = true;
			opened.SecureTransport = true;
			opened.CertificateStoreLocation = StoreLocation.CurrentUser;
			opened.CertificateStoreName = "DataphorInstances";
			opened.CertificateThumbprint = "a1 b2 c3 d4";
			opened.CertificateSubjectName = "instance.example.com";

			ServerConfiguration saved = new ServerConfiguration();
			using (EditInstanceForm form = new EditInstanceForm())
			{
				form.SetFromConfiguration(opened);
				form.ApplyToConfiguration(saved);
			}

			Assert.Multiple
			(
				() =>
				{
					Assert.That(saved.RequireSecureConnection, Is.True, "requiresecureconnection");
					Assert.That(saved.SecureTransport, Is.True, "securetransport");
					Assert.That(saved.CertificateStoreLocation, Is.EqualTo(StoreLocation.CurrentUser), "certificatestorelocation");
					Assert.That(saved.CertificateStoreName, Is.EqualTo("DataphorInstances"), "certificatestorename");
					Assert.That(saved.CertificateThumbprint, Is.EqualTo("a1 b2 c3 d4"), "certificatethumbprint");
					Assert.That(saved.CertificateSubjectName, Is.EqualTo("instance.example.com"), "certificatesubjectname");
				}
			);
		}
	}
}
