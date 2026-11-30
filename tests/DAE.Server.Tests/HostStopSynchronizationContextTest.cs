/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Stopping a hosted server must need nothing of the thread that asks for it: the Windows client and the
	/// development environment both stop a non-embedded in-process alias on the user-interface thread, and that thread
	/// is blocked inside the stop for its whole duration.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of the hang ui-dataphoria-port met by hand on 2026-11-29: the development environment never
	/// exited, stuck on "Disconnecting...", its user-interface thread blocked in NetTcpServiceHost.Stop under
	/// ListenerServiceHost.Dispose. Something under IHost.StopAsync posts a continuation back to the calling thread's
	/// synchronization context, and a thread blocked on that task's result never runs it.
	/// </para>
	/// <para>
	/// The case asserts the property instead of waiting for a deadlock, so that a regression fails in seconds rather
	/// than hanging the suite: the context installed here runs everything posted to it on the thread pool, which cannot
	/// deadlock, and counts the posts. A count above zero is the defect, whether or not this particular thread would
	/// have hung on it.
	/// </para>
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: starts a server, and two servers in one process share the engine's static state.
	public class HostStopSynchronizationContextTest
	{
		private const string InstanceName = "HostStopSyncContext";

		/// <summary>
		/// A stand-in for a user-interface thread's context that cannot deadlock: it counts what is posted to it and
		/// runs the callback on the thread pool rather than on the thread that installed it.
		/// </summary>
		private sealed class CountingSynchronizationContext : SynchronizationContext
		{
			private int _postCount;

			public int PostCount { get { return Volatile.Read(ref _postCount); } }

			public override void Post(SendOrPostCallback call, object state)
			{
				Interlocked.Increment(ref _postCount);
				ThreadPool.QueueUserWorkItem(ignored => call(state));
			}

			public override void Send(SendOrPostCallback call, object state)
			{
				Interlocked.Increment(ref _postCount);
				call(state);
			}
		}

		[Test]
		public void StoppingAHostedInstanceSchedulesNothingOnTheCallingThread()
		{
			// Redirected for the same reason CoreWcfProtocolTest redirects it: the listener serves the instance list its
			// own process resolves, and resolving the machine's folder creates it under %ProgramData%.
			string instanceDirectory = TestEnvironment.NewDirectory(InstanceName + "-Instances");
			InstanceManager.InstanceDirectory = instanceDirectory;
			try
			{
				// Started with no context installed, as a host program does from Main; the subject here is the stop.
				// With the listener, because that is the half the by-hand run blocked in.
				HostedInstance host = new HostedInstance(InstanceName, true, 0);
				CountingSynchronizationContext context = new CountingSynchronizationContext();
				SynchronizationContext saved = SynchronizationContext.Current;
				SynchronizationContext.SetSynchronizationContext(context);
				try
				{
					host.Dispose();
				}
				finally
				{
					SynchronizationContext.SetSynchronizationContext(saved);
				}

				Assert.That
				(
					context.PostCount,
					Is.Zero,
					"Stopping the hosted server scheduled work back on the calling thread. On a user-interface thread, which is blocked inside the stop, that deadlocks and the program never exits."
				);
			}
			finally
			{
				// Static, so a redirection left set would be in force for every fixture after this one.
				InstanceManager.InstanceDirectory = null;
				TestEnvironment.TryDeleteDirectory(instanceDirectory);
			}
		}
	}
}
