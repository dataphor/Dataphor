/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The installer registers the Windows service declaratively, with a WiX ServiceInstall element, and
	/// <see cref="ServiceUtility"/> registers it through the service control manager - two subsystems writing the same
	/// registration with nothing in the build connecting them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// They have to agree. An operator may re-register with <c>DAEService.exe -i</c>, with
	/// <c>dataphor server install</c> or from the tray configuration utility after installing, the tray utility reads the
	/// registration, and a 3.1 registration is the baseline all of it was matched to - so a registration the installer
	/// writes differently from <see cref="ServiceUtility"/> is a compatibility break that neither side would notice.
	/// This fixture reads <c>installer\msi\Service.wxs</c> out of the repository and holds it to
	/// <see cref="ServiceUtility"/>, the way <c>ServiceUtilityTest</c> holds
	/// <see cref="ServiceUtility.EventLogSource"/> to <see cref="Engine.ServerSourceName"/>.
	/// </para>
	/// <para>
	/// It needs no MSI, no elevation and no Windows service. What it deliberately does not check is anything that only a
	/// real install can show - that Windows Installer quotes the image path it builds, that the service starts, that the
	/// firewall exception and the event-log source reach the machine. Those belong to <c>installer-test</c>'s elevated
	/// run, and reading the same rows out of a built MSI is that item's own fixture.
	/// </para>
	/// <para>
	/// Reflection reaches three private members of <see cref="ServiceUtility"/> - the description constant, the default
	/// image path and the three service control manager constants - deliberately: they are the subject of the agreement,
	/// and widening them to make this fixture possible would be worse (<c>tests\Dataphor.Benchmarks</c> reaches a private
	/// member the same way and for the same reason).
	/// </para>
	/// </remarks>
	[TestFixture]
	public class InstallerServiceRegistrationTest
	{
		private const string ServiceWxsRelativePath = @"installer\msi\Service.wxs";

		/// <summary>The WiX source namespace, which every element in the file but the extensions' own is in.</summary>
		private static readonly XNamespace WixNamespace = "http://wixtoolset.org/schemas/v4/wxs";

		/// <summary>The WixToolset.Util extension's namespace, which the event source element is in.</summary>
		private static readonly XNamespace UtilNamespace = "http://wixtoolset.org/schemas/v4/wxs/util";

		/// <summary>
		/// The WiX enumeration tokens for the three ServiceInstall columns this registration fixes, against the winsvc.h
		/// values Windows Installer writes for them.
		/// </summary>
		/// <remarks>
		/// A third copy of a handful of well-known constants, which is the price of comparing a WiX token with a number;
		/// the point of the comparison is that neither the token in the .wxs nor the constant in ServiceUtility can move
		/// without the other.
		/// </remarks>
		private static readonly Dictionary<string, uint> ServiceTypeValues =
			new Dictionary<string, uint> { { "ownProcess", 0x00000010 }, { "shareProcess", 0x00000020 } };

		private static readonly Dictionary<string, uint> StartTypeValues =
			new Dictionary<string, uint> { { "auto", 0x00000002 }, { "demand", 0x00000003 }, { "disabled", 0x00000004 } };

		private static readonly Dictionary<string, uint> ErrorControlValues =
			new Dictionary<string, uint> { { "ignore", 0x00000000 }, { "normal", 0x00000001 }, { "critical", 0x00000003 } };

		private static XDocument LoadServiceWxs()
		{
			string path = Path.Combine(TestEnvironment.RepositoryDirectory, ServiceWxsRelativePath);
			Assert.That(File.Exists(path), Is.True, String.Format("The installer's service source \"{0}\" is not in the repository", path));
			return XDocument.Load(path);
		}

		/// <summary>The one element of the given name in the installer's service source.</summary>
		/// <remarks>
		/// The count is asserted rather than assumed, and that is what the assertion is for in both directions. The package
		/// registers exactly one service - the default instance's - so a second ServiceInstall or EventSource would mean
		/// this fixture is checking an arbitrary half of the registration; and a fixture that only checked the elements it
		/// happened to find would pass with ServiceControl deleted, leaving a package that registers a service it never
		/// starts and never removes on uninstall.
		/// </remarks>
		private static XElement TheOne(XDocument document, XName name)
		{
			List<XElement> elements = document.Descendants(name).ToList();
			Assert.That(elements, Has.Count.EqualTo(1), String.Format("The installer's service source does not declare exactly one {0} element", name.LocalName));
			return elements[0];
		}

		private static string Attribute(XElement element, string name)
		{
			XAttribute attribute = element.Attribute(name);
			return attribute == null ? null : attribute.Value;
		}

		private static object PrivateConstant(string name)
		{
			FieldInfo field = typeof(ServiceUtility).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(field, Is.Not.Null, String.Format("ServiceUtility no longer declares {0}: this fixture no longer checks what it was written to check", name));
			return field.GetValue(null);
		}

		/// <summary>What <see cref="ServiceUtility"/> would register for the default instance: a quoted path, then the arguments.</summary>
		private static string DefaultImagePath()
		{
			MethodInfo method = typeof(ServiceUtility).GetMethod("GetDefaultImagePath", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null, "ServiceUtility no longer declares GetDefaultImagePath: this fixture no longer checks what it was written to check");
			return (string)method.Invoke(null, new object[] { Engine.DefaultServerName });
		}

		[Test]
		public void TheRegistrationMatchesServiceUtility()
		{
			XDocument document = LoadServiceWxs();
			XElement serviceInstall = TheOne(document, WixNamespace + "ServiceInstall");
			XElement serviceControl = TheOne(document, WixNamespace + "ServiceControl");
			string serviceName = ServiceUtility.GetServiceName(Engine.DefaultServerName);

			Assert.Multiple
			(
				delegate
				{
					Assert.That(Attribute(serviceInstall, "Name"), Is.EqualTo(serviceName), "service name");
					Assert.That(Attribute(serviceInstall, "DisplayName"), Is.EqualTo(serviceName), "display name");
					Assert.That(Attribute(serviceInstall, "Description"), Is.EqualTo(PrivateConstant("ServiceDescriptionText")), "description");

					Assert.That(ServiceTypeValues[Attribute(serviceInstall, "Type")], Is.EqualTo(PrivateConstant("ServiceWin32OwnProcess")), "service type");
					Assert.That(StartTypeValues[Attribute(serviceInstall, "Start")], Is.EqualTo(PrivateConstant("ServiceAutoStart")), "start type");
					Assert.That(ErrorControlValues[Attribute(serviceInstall, "ErrorControl")], Is.EqualTo(PrivateConstant("ServiceErrorNormal")), "error control");

					// ServiceUtility passes a null service start name to CreateService, which the service control manager reads
					// as LocalSystem; an absent Account attribute is what leaves the ServiceInstall row's StartName null. An
					// Account here, even one spelled "LocalSystem", would be a different registration from ServiceUtility's.
					Assert.That(Attribute(serviceInstall, "Account"), Is.Null, "account: the ServiceInstall element must leave StartName unset, as ServiceUtility passes null");

					// The service control element names the same service, or the installer starts and removes nothing.
					Assert.That(Attribute(serviceControl, "Name"), Is.EqualTo(serviceName), "service control name");
				}
			);
		}

		[Test]
		public void TheCommandLineMatchesServiceUtilitysDefaultImagePath()
		{
			// Windows Installer builds the service's command line itself: the key path of the component the ServiceInstall
			// row belongs to, then the Arguments column. So the two halves are checked in the two places they live - the
			// component's key file, and the attribute - against the one string ServiceUtility would register.
			string imagePath = DefaultImagePath();
			Assert.That(imagePath, Does.StartWith("\""), "ServiceUtility no longer quotes the image path it registers");
			int closingQuote = imagePath.IndexOf('"', 1);
			Assert.That(closingQuote, Is.GreaterThan(1), "ServiceUtility's default image path is no longer a quoted path followed by arguments");
			string executableName = Path.GetFileName(imagePath.Substring(1, closingQuote - 1));
			string arguments = imagePath.Substring(closingQuote + 1).Trim();

			XDocument document = LoadServiceWxs();
			XElement serviceInstall = TheOne(document, WixNamespace + "ServiceInstall");
			XElement component = serviceInstall.Parent;
			Assert.That(component.Name, Is.EqualTo(WixNamespace + "Component"), "the ServiceInstall element is no longer inside a Component");

			List<XElement> keyPathFiles =
				component.Elements(WixNamespace + "File")
					.Where(file => String.Equals(Attribute(file, "KeyPath"), "yes", StringComparison.Ordinal))
					.ToList();
			Assert.That(keyPathFiles, Has.Count.EqualTo(1), "the component holding the ServiceInstall element must declare exactly one key path file, which is the service's binary path");

			Assert.Multiple
			(
				delegate
				{
					Assert.That(Path.GetFileName(Attribute(keyPathFiles[0], "Source")), Is.EqualTo(executableName), "the component's key path file is not the executable ServiceUtility registers");
					Assert.That(Attribute(serviceInstall, "Arguments"), Is.EqualTo(arguments), "arguments");
				}
			);
		}

		[Test]
		public void TheEventLogSourceMatchesTheEngineConstants()
		{
			// The installer creates the source the server writes to, so that a fresh installation's first start logs its host
			// lifecycle lines rather than skipping them (DataphorHost.AddEventLog skips the provider when the source is
			// missing). Two more copies of two engine constants, in a file the compiler never reads.
			XElement eventSource = TheOne(LoadServiceWxs(), UtilNamespace + "EventSource");

			Assert.Multiple
			(
				delegate
				{
					Assert.That(Attribute(eventSource, "Name"), Is.EqualTo(Engine.ServerSourceName), "event source name");
					Assert.That(Attribute(eventSource, "Log"), Is.EqualTo(Engine.ServerLogName), "event log name");
				}
			);
		}
	}
}
