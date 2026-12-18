/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The instance dialog's transport-security fields: an instance's certificate settings come back out of them as they
	/// went in, and the thumbprint field takes the spellings an operator pastes into it.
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

		/// <summary>
		/// What the dialog will and will not let an operator leave in the thumbprint field. The accepted values are the
		/// spellings the things an operator pastes actually carry, which is a promise the user's guide makes in writing;
		/// the refused ones are what a value pasted out of the wrong field looks like. Pinned because the rule is a
		/// classification of characters that a later simplification could narrow without anything else noticing - the
		/// server would then report the thumbprint as a certificate the store has not got, a message that says nothing
		/// about the real mistake.
		/// </summary>
		/// <remarks>
		/// Reflection reads the rule because it is private to the dialog and the repository has no
		/// <c>InternalsVisibleTo</c> convention to use instead - the precedent <c>MSSQLBinaryParameterTest</c>,
		/// <c>CompiledScalarExpressionTest</c> and <c>ClientFileNamesTest</c> all cite.
		/// </remarks>
		[TestCase("", true, Description = "nothing named, which is how the subject name comes to be used")]
		[TestCase("   ", true, Description = "nothing named but whitespace")]
		[TestCase("A1B2C3D4E5F60718293A4B5C6D7E8F9001122334", true, Description = "forty digits, unseparated")]
		[TestCase("\u200ea1 b2 c3 d4", true, Description = "as the Windows certificate dialog gives it, leading mark and all")]
		[TestCase("A1:B2:C3:D4", true, Description = "colon-separated")]
		[TestCase("a1-b2-c3-d4", true, Description = "hyphen-separated")]
		[TestCase("the one in the Personal store", false, Description = "prose")]
		[TestCase("instance.example.com", false, Description = "the subject name, pasted into the wrong field")]
		[TestCase(":::", false, Description = "separators and not one digit")]
		public void TheThumbprintFieldTakesWhatAnOperatorPastesAndNothingElse(string thumbprint, bool expected)
		{
			MethodInfo isThumbprint = typeof(EditInstanceForm).GetMethod("IsThumbprint", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(isThumbprint, Is.Not.Null, "EditInstanceForm.IsThumbprint");
			Assert.That(isThumbprint.Invoke(null, new object[] { thumbprint }), Is.EqualTo(expected));
		}
	}
}
