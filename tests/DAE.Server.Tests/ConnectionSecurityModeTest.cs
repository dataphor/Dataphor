/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ServiceModel;
using System.ServiceModel.Channels;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Contracts;
using Alphora.Dataphor.DAE.NativeCLI;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a client makes of a connection setting that asks for an encrypted connection: that it builds a client for it at
	/// all, which binding it builds, and what it makes of the name on the server's certificate.
	/// </summary>
	/// <remarks>
	/// <para>
	/// No server, and no port opened: every case here is settled before a channel is connected, so the fixture costs
	/// milliseconds. Building a client is where the refusal used to be - <c>DataphorServiceUtility.CheckSecurityMode</c>
	/// refused <see cref="ConnectionSecurityMode.Transport"/> at every client surface, as decision D17 said it would until
	/// transport security was designed - so the cases that asserted the refusal are gone and what is asserted here instead
	/// is that each mode builds a client. The encrypted connection itself is <c>InstanceCertificateTest</c>'s, which has a
	/// server with a certificate to connect to.
	/// </para>
	/// <para>
	/// The binding cases assert what is in a binding and which object it is, neither of which needs a server either.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: several cases install a client binding hook or build a binding the class then memoizes, both
	// of which are process-wide state, so they change what every client built in this process would connect with.
	public class ConnectionSecurityModeTest
	{
		/// <summary>An override port, which keeps the listener out of the path. Nothing is connected to, so no port is opened.</summary>
		private const int OverridePort = 18061;

		private const string HostName = "localhost";
		private const string InstanceName = "ConnectionSecurityMode";

		/// <summary>
		/// The hooks, and the binding memoized from them, start from the product's own whatever ran before this fixture:
		/// they are process-wide, and another fixture's client has very likely already built the binding.
		/// </summary>
		[SetUp]
		public void SetUp()
		{
			DataphorServiceUtility.RevertHooksToDefault();
		}

		/// <summary>
		/// Puts the client hooks back whatever a case did with them, on the failure path too: they are process-wide, so a
		/// hook left installed would be in force for every fixture that runs after this one.
		/// </summary>
		[TearDown]
		public void TearDown()
		{
			DataphorServiceUtility.RevertHooksToDefault();
		}

		/// <summary>
		/// Every security mode builds a client, Transport included: a request for an encrypted connection is no longer
		/// refused at the client surface, which is where it was refused until this capability was built. An alias given an
		/// override port does not consult the listener's setting at all, so that one is independent of the connection's.
		/// </summary>
		/// <remarks>
		/// Opening the client is as far as this goes, which is as far as it can go with nothing to connect to: what the
		/// client then does on the wire is <c>InstanceCertificateTest</c>'s. Each combination is also closed again, so that
		/// a case which did open a channel factory does not leave one in the cache for the next.
		/// </remarks>
		[Test]
		public void TestEverySecurityModeBuildsAClient()
		{
			Assert.DoesNotThrow(() => Open(ConnectionSecurityMode.Default, ConnectionSecurityMode.Default, OverridePort));
			Assert.DoesNotThrow(() => Open(ConnectionSecurityMode.None, ConnectionSecurityMode.None, OverridePort));
			Assert.DoesNotThrow
			(
				() => Open(ConnectionSecurityMode.Transport, ConnectionSecurityMode.Default, OverridePort),
				"A connection asking for an encrypted connection was refused rather than built."
			);
			Assert.DoesNotThrow
			(
				() => Open(ConnectionSecurityMode.Default, ConnectionSecurityMode.Transport, OverridePort),
				"A connection given an override port was affected by a listener setting it never consults."
			);
		}

		/// <summary>
		/// Reverting the hooks has to discard every memoized binding as well, because the client memoizes one per security
		/// configuration on first use: a memo left behind outlives the hook that built it, and every client built afterwards
		/// connects with the binding the caller has just asked to be rid of. Both entries, not just the one a connection has
		/// used, which is what a table rather than a single memo made possible to get wrong.
		/// </summary>
		[Test]
		public void TestRevertingTheHooksDiscardsTheMemoizedBinding()
		{
			Binding siteBinding = new CustomBinding();
			DataphorServiceUtility.BuildBindingCall = mode => siteBinding;
			// Asserted here rather than in a case of its own: HasCustomBinding is how a caller tells whether a site has
			// replaced the binding, and this is the one case that both replaces it and puts it back.
			Assert.That(DataphorServiceUtility.HasCustomBinding, Is.True, "A replaced BuildBindingCall is still reported as the product's own binding.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default), Is.SameAs(siteBinding), "A replaced BuildBindingCall did not reach the binding a client connects with.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), Is.SameAs(siteBinding), "A replaced BuildBindingCall did not reach the binding a secured client connects with.");

			DataphorServiceUtility.RevertHooksToDefault();
			Assert.That(DataphorServiceUtility.HasCustomBinding, Is.False, "Reverting the hooks left the binding reported as a site's own.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default), Is.Not.SameAs(siteBinding), "Reverting the hooks left the site's own binding memoized, so a client built afterwards still connects with it.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), Is.Not.SameAs(siteBinding), "Reverting the hooks cleared one entry of the binding table and not the other, so a secured client built afterwards still connects with the site's own binding.");
		}

		/// <summary>
		/// The secured configuration's binding carries the one element that secures the transport, and the unsecured one
		/// does not: the table's two keys describe different channels rather than the same one twice. Asserted here as
		/// what is in each binding, which costs no server; that the secured one really does encrypt a connection is
		/// <c>InstanceCertificateTest</c>'s.
		/// </summary>
		[Test]
		public void TestOnlyTheSecuredBindingSecuresTheTransport()
		{
			BindingElementCollection secured = DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport).CreateBindingElements();
			Assert.That(secured.Find<SslStreamSecurityBindingElement>(), Is.Not.Null, "The secured binding carries no transport security, so a Transport connection built on it would be unsecured.");

			BindingElementCollection unsecured = DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default).CreateBindingElements();
			Assert.That(unsecured.Find<SslStreamSecurityBindingElement>(), Is.Null, "The unsecured binding secures the transport, which the host's own binding has no counterpart for.");
		}

		/// <summary>
		/// One binding object per security configuration, handed back every time, with Default and None sharing it. This is
		/// what the cache of open channel factories in ServiceClient&lt;T&gt; rests on: EndpointDescriptor compares bindings
		/// by object identity, so an equal-but-different object turns that cache off - a channel factory built and opened per
		/// client and per instance-discovery call, nothing failing, just that work done again every time. Asserted as object
		/// identity, deliberately, because that is the comparison the cache makes.
		/// </summary>
		[Test]
		public void TestEachSecurityConfigurationHasOneBindingObject()
		{
			Binding unsecured = DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default);
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default), Is.SameAs(unsecured), "A second unsecured client would be given a different binding object, so each one builds and opens a channel factory of its own.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.None), Is.SameAs(unsecured), "None and Default describe the same channel and must share one binding object; two would split the channel-factory cache between two descriptions of it.");

			Binding secured = DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport);
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), Is.SameAs(secured), "A second secured client would be given a different binding object.");
			Assert.That(secured, Is.Not.SameAs(unsecured), "The two security configurations share one binding object, so one of them connects on a channel it did not ask for.");
		}

		/// <summary>
		/// A replaced binding hook is told which kind of connection it is building for, which is what taking an argument is
		/// for: a site that supplies its own channel can then serve a secured and an unsecured connection from one process.
		/// None arrives as Default, because the two share a key and a hook that answered them differently would hand back a
		/// binding every later Default caller was given as well.
		/// </summary>
		[Test]
		public void TestTheBindingHookIsCalledWithTheModeItIsBuildingFor()
		{
			List<ConnectionSecurityMode> asked = new List<ConnectionSecurityMode>();
			DataphorServiceUtility.BuildBindingCall =
				mode =>
				{
					asked.Add(mode);
					return new CustomBinding();
				};

			DataphorServiceUtility.GetBinding(ConnectionSecurityMode.None);
			DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport);
			Assert.That(asked, Is.EqualTo(new[] { ConnectionSecurityMode.Default, ConnectionSecurityMode.Transport }), "The hook was not asked for each kind of connection in turn, or was asked for None rather than for the key None shares with Default.");
		}

		/// <summary>
		/// The name on the server's certificate becomes the identity a secured connection checks the server against, and an
		/// empty name - the common case, where the address dialled is itself that name - becomes no identity at all rather
		/// than an identity on the empty string, which would fail every check.
		/// </summary>
		/// <remarks>
		/// Run rather than read, because the identity types moved under this port: EndpointIdentity.CreateDnsIdentity is gone
		/// from the .NET WCF client packages, and on this platform a type that compiles is not yet a type that works.
		/// </remarks>
		[Test]
		public void TestTheEndpointIdentityIsBuiltFromTheCertificateName()
		{
			Assert.That(DataphorServiceUtility.BuildEndpointIdentityCall(String.Empty), Is.Null, "An empty certificate name produced an identity, which every secured connection would then be checked against.");

			EndpointIdentity identity = DataphorServiceUtility.BuildEndpointIdentityCall("dataphor.example.com");
			Assert.That(identity, Is.InstanceOf<DnsEndpointIdentity>(), "The certificate name did not become a DNS identity, which is what a secured connection checks the server's certificate against.");
			// The claim's resource rather than the identity itself: EndpointIdentity.Equals throws
			// PlatformNotSupportedException here, and its ToString prints the claim's type and right without its resource.
			Assert.That(identity.IdentityClaim.Resource, Is.EqualTo("dataphor.example.com"), "The identity does not carry the name it was built from. Actual: " + identity.IdentityClaim.Resource);
		}

		/// <summary>
		/// The four-argument NativeCLIClient constructor applies its security mode to the connection, not to the listener.
		/// It passed the caller's mode into the listener's slot and left the connection's at Default, which is now the
		/// difference between an encrypted connection and an unencrypted one.
		/// </summary>
		/// <remarks>
		/// The two settings as the client holds them, rather than the channel they produce: with an override port given
		/// the listener is not used at all, so the only observable difference between the two slots is which property the
		/// caller's mode landed in. Nothing is connected - a native CLI client builds its channel factory and no more.
		/// </remarks>
		[Test]
		public void TestTheNativeClientsSecurityModeIsTheConnections()
		{
			using (NativeSessionCLIClient client = new NativeSessionCLIClient(HostName, InstanceName, OverridePort, ConnectionSecurityMode.Transport))
			{
				Assert.That(client.SecurityMode, Is.EqualTo(ConnectionSecurityMode.Transport), "The caller's security mode did not reach the connection's own setting.");
				Assert.That(client.ListenerSecurityMode, Is.EqualTo(ConnectionSecurityMode.Default), "The caller's security mode reached the listener's setting, which is the slot it used to land in.");
			}
		}

		/// <summary>The certificate name a program gives the native CLI client reaches the client it built.</summary>
		/// <remarks>
		/// The constructor is the whole of this surface - there is no setter - and the name is what a connection with
		/// transport security checks the server against, so a name that did not arrive would fail every such connection
		/// with an identity-check failure naming the empty claim.
		/// </remarks>
		[Test]
		public void TestTheNativeClientCarriesTheCertificateNameItWasGiven()
		{
			using (NativeSessionCLIClient named = new NativeSessionCLIClient(HostName, InstanceName, OverridePort, ConnectionSecurityMode.Transport, 0, ConnectionSecurityMode.Default, "dataphor.example.com"))
				Assert.That(named.ServerCertificateName, Is.EqualTo("dataphor.example.com"));

			using (NativeSessionCLIClient unnamed = new NativeSessionCLIClient(HostName, InstanceName, OverridePort, ConnectionSecurityMode.Default))
				Assert.That(unnamed.ServerCertificateName, Is.Empty, "A client built without a certificate name does not read as having none.");
		}

		/// <summary>Builds a client the way a connection alias builds one, and closes it again when it opened.</summary>
		/// <remarks>
		/// A bare ClientServer rather than a LocalServer: no engine is wanted here, and the constructor calls Open, so
		/// whatever opening does arrives from the constructor.
		/// </remarks>
		private static void Open(ConnectionSecurityMode securityMode, ConnectionSecurityMode listenerSecurityMode, int overridePortNumber)
		{
			ClientServer clientServer = new ClientServer(HostName, InstanceName, overridePortNumber, securityMode, 0, listenerSecurityMode);
			clientServer.Close();
		}
	}
}
