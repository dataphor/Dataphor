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
	/// What a client makes of a connection setting that asks for a secured connection: which binding it builds for it, what
	/// it makes of the name on the server's certificate, and - until security-transport-client - that it refuses the request
	/// rather than connecting unsecured instead, which would defeat exactly what the setting asked for.
	/// </summary>
	/// <remarks>
	/// No server, and no port opened: every case here is settled before a connection is opened, which is the property the
	/// refusal has to have - a connection must make no unsecured call on its way to being refused - so the fixture costs
	/// milliseconds. The binding cases assert what is in a binding and which object it is, neither of which needs a server
	/// either. The server's half of this work is two log warnings, which are verified by inspection: asserting a log line
	/// needs a server with logging on, and this suite deliberately runs its servers with logging off (see the root
	/// AGENTS.md).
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
		/// The refusal itself, and what the message owes the person who has to act on it: the setting that caused it, and
		/// the one route to a secured connection there has ever been.
		/// </summary>
		[Test]
		public void TestAConnectionAskingForTransportSecurityIsRefused()
		{
			Exception error =
				Assert.Catch
				(
					() => Open(ConnectionSecurityMode.Transport, ConnectionSecurityMode.Default, OverridePort),
					"A connection asking for transport security was opened rather than refused."
				);
			Assert.That(error, Is.InstanceOf<NotSupportedException>(), "Actual: " + error);
			Assert.That(error.Message, Does.Contain("SecurityMode"), "The refusal does not name the setting that caused it. Actual: " + error.Message);
			Assert.That(error.Message, Does.Not.Contain("ListenerSecurityMode"), "The refusal names the listener's setting rather than the connection's. Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain("BuildBindingCall"), "The refusal does not name the one route to a secured connection. Actual: " + error.Message);
		}

		/// <summary>
		/// The listener's setting is a request only on the path that uses the listener. The refusing case runs with no
		/// listener anywhere, so a refusal that arrived after the discovery call would fail on the exception type.
		/// </summary>
		[Test]
		public void TestTheListenersSecurityModeIsCheckedOnlyWhereTheListenerIsUsed()
		{
			Exception error =
				Assert.Catch
				(
					() => Open(ConnectionSecurityMode.Default, ConnectionSecurityMode.Transport, 0),
					"A connection whose listener lookup asked for transport security was opened rather than refused."
				);
			Assert.That(error, Is.InstanceOf<NotSupportedException>(), "The connection was refused by something other than the security check, so the listener was contacted first. Actual: " + error);
			Assert.That(error.Message, Does.Contain("ListenerSecurityMode"), "The refusal does not name the listener's setting. Actual: " + error.Message);

			Assert.DoesNotThrow
			(
				() => Open(ConnectionSecurityMode.Default, ConnectionSecurityMode.Transport, OverridePort),
				"A connection given an override port was refused for a listener setting it never consults."
			);
		}

		/// <summary>Default and None both mean an unsecured connection, which is what they get; only Transport is a request this version cannot honour.</summary>
		[Test]
		public void TestUnsecuredModesAreNotRefused()
		{
			Assert.DoesNotThrow(() => Open(ConnectionSecurityMode.Default, ConnectionSecurityMode.Default, OverridePort));
			Assert.DoesNotThrow(() => Open(ConnectionSecurityMode.None, ConnectionSecurityMode.None, OverridePort));
		}

		/// <summary>
		/// A site that supplies its own binding owns that channel's security, and is the one deployment that could ever
		/// have had a secured connection, so nothing is refused there.
		/// </summary>
		[Test]
		public void TestASiteSuppliedBindingSuppressesTheRefusal()
		{
			// The product's own binding is what the hook hands back: this case is about where a binding came from, not about
			// what is in it.
			Binding productBinding = DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default);
			DataphorServiceUtility.BuildBindingCall = mode => productBinding;
			Assert.That(DataphorServiceUtility.HasCustomBinding, Is.True, "A replaced BuildBindingCall is still reported as the product's own binding.");

			Assert.DoesNotThrow
			(
				() => Open(ConnectionSecurityMode.Transport, ConnectionSecurityMode.Default, OverridePort),
				"A connection was refused at a site whose own binding may well secure the transport."
			);

			DataphorServiceUtility.RevertHooksToDefault();
			Assert.That(DataphorServiceUtility.HasCustomBinding, Is.False, "Reverting the hooks left the binding reported as a site's own.");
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
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default), Is.SameAs(siteBinding), "A replaced BuildBindingCall did not reach the binding a client connects with.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), Is.SameAs(siteBinding), "A replaced BuildBindingCall did not reach the binding a secured client connects with.");

			DataphorServiceUtility.RevertHooksToDefault();
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Default), Is.Not.SameAs(siteBinding), "Reverting the hooks left the site's own binding memoized, so a client built afterwards still connects with it.");
			Assert.That(DataphorServiceUtility.GetBinding(ConnectionSecurityMode.Transport), Is.Not.SameAs(siteBinding), "Reverting the hooks cleared one entry of the binding table and not the other, so a secured client built afterwards still connects with the site's own binding.");
		}

		/// <summary>
		/// The secured configuration's binding carries the one element that secures the transport, and the unsecured one
		/// does not. Nothing in the product reaches the secured binding yet - <see cref="DataphorServiceUtility.CheckSecurityMode"/>
		/// refuses Transport at every client surface until security-transport-client lifts it - so this case is the only
		/// thing that says the table's two keys describe different channels rather than the same one twice.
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
		/// It passed the caller's mode into the listener's slot and left the connection's at Default; with an override port
		/// given the listener's mode is not consulted at all, so before the fix nothing here was refused.
		/// </summary>
		[Test]
		public void TestTheNativeClientsSecurityModeIsTheConnections()
		{
			Exception error =
				Assert.Catch
				(
					() => { using (new NativeSessionCLIClient(HostName, InstanceName, OverridePort, ConnectionSecurityMode.Transport)) { } },
					"A native CLI client asking for transport security was built rather than refused."
				);
			Assert.That(error, Is.InstanceOf<NotSupportedException>(), "Actual: " + error);
			Assert.That(error.Message, Does.Contain("SecurityMode"), "The refusal does not name the setting that caused it. Actual: " + error.Message);
			Assert.That(error.Message, Does.Not.Contain("ListenerSecurityMode"), "The refusal names the listener's setting, so the mode still reaches the listener's slot. Actual: " + error.Message);
		}

		/// <summary>Builds a client the way a connection alias builds one, and closes it again when it opened.</summary>
		/// <remarks>
		/// A bare ClientServer rather than a LocalServer: no engine is wanted here, and the constructor calls Open, so a
		/// refusal arrives from the constructor.
		/// </remarks>
		private static void Open(ConnectionSecurityMode securityMode, ConnectionSecurityMode listenerSecurityMode, int overridePortNumber)
		{
			ClientServer clientServer = new ClientServer(HostName, InstanceName, overridePortNumber, securityMode, 0, listenerSecurityMode);
			clientServer.Close();
		}
	}
}
