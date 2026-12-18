/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Contracts;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The alias dialog's connection fields: an out-of-process alias comes back out of them as it went in.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class EditAliasFormTest
	{
		/// <summary>
		/// What matters about this dialog and these settings: it builds a <em>fresh</em> alias from its own fields rather
		/// than writing onto the one it was opened with, so a setting the dialog forgets is a setting silently dropped from
		/// an alias someone opened to change something unrelated. Every connection field is asserted for that reason, not
		/// only the one this ticket added.
		/// </summary>
		[Test]
		public void TheConnectionSettingsComeBackOutAsTheyWentIn()
		{
			ConnectionAlias opened = new ConnectionAlias();
			opened.Name = "Encrypting";
			opened.HostName = "dataphor.example.com";
			opened.InstanceName = "Production";
			opened.OverridePortNumber = 8075;
			opened.SecurityMode = ConnectionSecurityMode.Transport;
			opened.OverrideListenerPortNumber = 8076;
			opened.ListenerSecurityMode = ConnectionSecurityMode.Transport;
			opened.ServerCertificateName = "certificate.example.com";
			opened.ClientConfigurationName = "DataphorEndpoint";
			opened.ClientSideLoggingEnabled = true;

			ConnectionAlias saved;
			using (EditAliasForm form = new EditAliasForm())
			{
				form.SetFromAlias(opened);
				saved = (ConnectionAlias)form.CreateAlias();
			}

			Assert.Multiple
			(
				() =>
				{
					Assert.That(saved.Name, Is.EqualTo("Encrypting"), "Name");
					Assert.That(saved.HostName, Is.EqualTo("dataphor.example.com"), "HostName");
					Assert.That(saved.InstanceName, Is.EqualTo("Production"), "InstanceName");
					Assert.That(saved.OverridePortNumber, Is.EqualTo(8075), "OverridePortNumber");
					Assert.That(saved.SecurityMode, Is.EqualTo(ConnectionSecurityMode.Transport), "SecurityMode");
					Assert.That(saved.OverrideListenerPortNumber, Is.EqualTo(8076), "OverrideListenerPortNumber");
					Assert.That(saved.ListenerSecurityMode, Is.EqualTo(ConnectionSecurityMode.Transport), "ListenerSecurityMode");
					Assert.That(saved.ServerCertificateName, Is.EqualTo("certificate.example.com"), "ServerCertificateName");
					Assert.That(saved.ClientConfigurationName, Is.EqualTo("DataphorEndpoint"), "ClientConfigurationName");
					Assert.That(saved.ClientSideLoggingEnabled, Is.True, "ClientSideLoggingEnabled");
				}
			);
		}
	}
}
