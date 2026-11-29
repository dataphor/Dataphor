/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Service;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The seam ui-client-layering put between the client library and the server's network hosting code: a
	/// <see cref="ServerConnection"/> over an in-process alias that is <em>not</em> embedded builds its host through
	/// <see cref="DataphorServiceHostFactory.BuildCall"/> rather than by naming <c>DataphorServiceHost</c>, so that
	/// DAE.Client, the ADO.NET provider and the script runner need no reference to the hosting assembly.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the contract the two Windows applications register against (ui-windows-client-port and
	/// ui-dataphoria-port each install the one line at start-up), and the error is what a host application that forgot
	/// to is told. Nothing in the product installs the call yet, so the second half of the first case is what every
	/// non-embedded in-process alias does today.
	/// </para>
	/// <para>
	/// A stub host rather than a real one, deliberately: a real one would start an engine beside the client's own
	/// catalog cache, which is the two-engines-in-one-process interaction that bug-object-id-counter-is-process-wide
	/// and bug-client-catalog-rebuild-reuses-object-ids settled, and nothing here is about that. The stub also makes
	/// "was Start called" and "is this the host's server" answerable at all.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: BuildCall is a process-wide static that a host application sets once at start-up, so a case
	// here changes what every ServerConnection built in this process would get.
	public class ServerConnectionHostSeamTest
	{
		/// <summary>Whatever the call was before this fixture ran, so that teardown restores it exactly.</summary>
		private Func<IDataphorServiceHost> _savedBuildCall;

		[SetUp]
		public void SaveTheBuildCall()
		{
			_savedBuildCall = DataphorServiceHostFactory.BuildCall;
		}

		[TearDown]
		public void RestoreTheBuildCall()
		{
			// Put back rather than cleared: the field is process-wide, and a stub left installed would be in force for
			// every fixture that runs after this one.
			DataphorServiceHostFactory.BuildCall = _savedBuildCall;
		}

		/// <summary>
		/// The whole of the branch: the installed call is what builds the host, the alias's instance name reaches it,
		/// autoStart starts it, the connection's server is the host's, and disposing the connection stops it. Then, with
		/// no call installed, that the connection refuses by name instead of failing somewhere inside the server.
		/// </summary>
		[Test]
		public void TheNonEmbeddedAliasBranchBuildsTheInstalledHostAndSaysSoWhenItCannot()
		{
			StubServiceHost built = null;
			DataphorServiceHostFactory.BuildCall = () => built = new StubServiceHost();

			InProcessAlias alias = new InProcessAlias();
			alias.Name = "ServerConnectionHostSeam";
			alias.InstanceName = "ServerConnectionHostSeamInstance";
			// The default, and the reason this branch matters: Dataphoria creates exactly such an alias on a machine
			// with no alias configuration, so it is the path a first run takes.
			Assert.That(alias.IsEmbedded, Is.False, "An in-process alias no longer defaults to the hosted-server branch, so this case is testing the wrong one.");

			using (ServerConnection connection = new ServerConnection(alias, true))
			{
				Assert.That(built, Is.Not.Null, "The connection did not build its host through DataphorServiceHostFactory.BuildCall.");
				Assert.That(built.InstanceName, Is.EqualTo(alias.InstanceName), "The alias's instance name did not reach the host.");
				Assert.That(built.StartCount, Is.EqualTo(1), "autoStart did not start the host exactly once.");
				Assert.That(connection.Server, Is.SameAs(built.Server), "The connection's server is not the one its host hosts.");
				Assert.That(built.StopCount, Is.EqualTo(0), "The host was stopped while the connection was still open.");
			}

			Assert.That(built.StopCount, Is.EqualTo(1), "Disposing the connection did not stop the host.");

			DataphorServiceHostFactory.BuildCall = null;
			ClientException error = Assert.Catch<ClientException>(() => new ServerConnection(alias, true));
			Assert.That(error.Code, Is.EqualTo((int)ClientException.Codes.ServiceHostFactoryNotInstalled), "Actual: " + error);
			// The message, not only the code: it is the whole remedy a host application's author gets, and it also shows
			// that the client's string table is still embedded under the name ClientException looks it up by.
			Assert.That(error.Message, Does.Contain("DataphorServiceHostFactory.BuildCall"), "Actual: " + error.Message);
			Assert.That(error.Message, Does.Contain("Alphora.Dataphor.DAE.Server.Hosting"), "Actual: " + error.Message);
		}

		/// <summary>A host that records what the connection did to it and hosts a server that is only an identity.</summary>
		private class StubServiceHost : IDataphorServiceHost
		{
			public string InstanceName { get; set; }

			public int StartCount { get; private set; }

			public int StopCount { get; private set; }

			private readonly StubServer _server = new StubServer();
			public IServer Server { get { return _server; } }

			public void Start()
			{
				StartCount++;
			}

			public void Stop()
			{
				StopCount++;
			}
		}

		/// <summary>
		/// An IServer that answers nothing: the case asks only whether ServerConnection.Server is this object, so every
		/// member throws rather than returning a default that could make a later wrong call look right.
		/// </summary>
		private class StubServer : IServer
		{
			// Explicit accessors rather than a field-like event, so that the compiler does not report an event this
			// stub never raises; nothing on the path under test subscribes to it.
			public event EventHandler Disposed
			{
				add { throw new NotSupportedException(); }
				remove { throw new NotSupportedException(); }
			}

			public string Name { get { throw new NotSupportedException(); } }

			public ServerState State { get { throw new NotSupportedException(); } }

			public long CacheTimeStamp { get { throw new NotSupportedException(); } }

			public long DerivationTimeStamp { get { throw new NotSupportedException(); } }

			public Schema.Catalog Catalog { get { throw new NotSupportedException(); } }

			public void Start()
			{
				throw new NotSupportedException();
			}

			public void Stop()
			{
				throw new NotSupportedException();
			}

			public IServerSession Connect(SessionInfo sessionInfo)
			{
				throw new NotSupportedException();
			}

			public void Disconnect(IServerSession session)
			{
				throw new NotSupportedException();
			}
		}
	}
}
