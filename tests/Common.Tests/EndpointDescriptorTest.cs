/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Reflection;
using System.ServiceModel;
using System.ServiceModel.Channels;

using NUnit.Framework;

using Alphora.Common.WCF;

namespace Alphora.Dataphor.Common.Tests
{
	/// <summary>
	/// What makes two endpoints the same, which is the key the cache of open channel factories in ServiceClient&lt;T&gt; is
	/// kept under: every client of the Dataphor protocol that goes through that class shares a factory with every other
	/// client whose endpoint compares equal to its own.
	/// </summary>
	/// <remarks>
	/// Reflection because EndpointDescriptor is internal to the protocol assembly and the repository has no
	/// InternalsVisibleTo convention to use instead - the precedent MSSQLBinaryParameterTest and CompiledScalarExpressionTest
	/// both cite. The alternative, driving this through two real clients, needs a secured server and two certificate names
	/// to tell the cases apart, and still cannot see which factory either client was handed.
	/// </remarks>
	[TestFixture]
	[Parallelizable(ParallelScope.Self)]
	public class EndpointDescriptorTest
	{
		/// <summary>
		/// Two connections to one address that name different certificates are different endpoints. The name a secured
		/// connection checks the server against travels on the address, and the cached factory is built from the whole
		/// address, so a factory shared across two names would check the second connection against the first's name - or,
		/// where the first named none, against no name at all, which is the check silently not happening. Equal names still
		/// compare equal, or a secured connection would never hit the cache at all.
		/// </summary>
		[Test]
		public void TestTheCertificateNameIsPartOfWhatMakesTwoEndpointsTheSame()
		{
			Binding binding = new CustomBinding();
			Uri uri = new Uri("net.tcp://localhost:8061/Dataphor/service");

			object unnamed = NewDescriptor(binding, new EndpointAddress(uri));
			object named = NewDescriptor(binding, new EndpointAddress(uri, new DnsEndpointIdentity("dataphor.example.com")));

			Assert.That(NewDescriptor(binding, new EndpointAddress(uri)), Is.EqualTo(unnamed), "Two connections to one address naming no certificate are not the same endpoint, so each builds and opens a channel factory of its own.");
			Assert.That(NewDescriptor(binding, new EndpointAddress(uri, new DnsEndpointIdentity("dataphor.example.com"))), Is.EqualTo(named), "Two connections to one address naming the same certificate are not the same endpoint, so a secured connection never hits the channel-factory cache.");

			Assert.That(named, Is.Not.EqualTo(unnamed), "An address naming a certificate and one naming none are the same endpoint, so whichever connects first decides whether the server's name is checked for both.");
			Assert.That(NewDescriptor(binding, new EndpointAddress(uri, new DnsEndpointIdentity("other.example.com"))), Is.Not.EqualTo(named), "Two addresses naming different certificates are the same endpoint, so the second connection is checked against the first's name.");
		}

		/// <summary>A descriptor over the given endpoint; see the fixture's remarks for why this is reflection.</summary>
		private static object NewDescriptor(Binding binding, EndpointAddress address)
		{
			Type type = typeof(ServiceClient<>).Assembly.GetType("Alphora.Common.WCF.EndpointDescriptor", true);
			return Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { binding, address }, null);
		}
	}
}
