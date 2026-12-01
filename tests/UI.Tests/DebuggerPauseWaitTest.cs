/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.DAE;
using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.Dataphoria;
using Alphora.Dataphor.Dataphoria.Designers;
using Alphora.Dataphor.TestFixtures;

using Debugger = Alphora.Dataphor.Dataphoria.Debugger;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// How the development environment learns that the debugger has paused: a thread of its own that reads the debugger's
	/// row twice a second, in place of the client call to .System.Debug.WaitForPause() that used to be left outstanding
	/// for the whole of a debugging session.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A characterization of the wait rather than a reproduction of the defect that prompted it: pressing Attach wedged
	/// the environment three times by hand on 2026-11-30 and could not be reproduced under measurement, and what the
	/// three captured stacks had in common was that outstanding call - a request the server answers only once the
	/// debugger pauses, over a connection whose send and receive time-outs are infinite. So what is pinned here is that
	/// the environment no longer issues that call, that one pause is still reported exactly once, and that the thread
	/// doing the reading ends with the debugger rather than accumulating one per unpause as the thread it replaces did.
	/// </para>
	/// <para>
	/// The <see cref="Debugger"/> reaches the server only through <see cref="IDataphoria"/>, which is what makes this
	/// testable; the stand-in below answers over a real server, because the value being read is a real debugger's own row
	/// and a D4 expression is the honest way to get one. Everything the environment's own implementation answers on its
	/// user-interface thread the stand-in answers under one lock, which is the single-threadedness the real class relies
	/// on.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	// Not [Parallelizable]: the server runs in this process, and the shipped client stack starts a client-side engine of
	// its own, so this fixture runs two engines in one process - the reason AttachedDataViewTest records.
	public class DebuggerPauseWaitTest
	{
		private const string InstanceName = "UIDebuggerPauseWait";

		/// <summary>How long a case waits for something the wait thread should do within an interval or two.</summary>
		private const int WaitMilliseconds = 20000;
		private const int PollMilliseconds = 25;

		/// <summary>One server and one session for the fixture: a start is a server start plus a catalog store creation.</summary>
		private HostedInstance _instance;
		private DataSession _session;

		/// <summary>The process the stand-in answers queries on, as the environment's own utility process does.</summary>
		private IServerProcess _process;

		[OneTimeSetUp]
		public void SetUpFixture()
		{
			// No listener: the alias below is handed the port outright, and a listener would take the machine-wide
			// listener port, which belongs to this machine's real instances. AttachedDataViewTest records the rest.
			_instance = new HostedInstance(InstanceName, false, 0);
			try
			{
				_session = new DataSession();
				_session.Alias = NewAlias();
				_session.Open();
				_process = _session.ServerSession.StartProcess(new ProcessInfo(_session.ServerSession.SessionInfo));
			}
			catch
			{
				// NUnit does not run the one-time teardown of a fixture whose one-time setup threw, and the server is
				// already up by here: without this it would be left holding a port and a temporary folder.
				TearDownFixture();
				throw;
			}
		}

		[OneTimeTearDown]
		public void TearDownFixture()
		{
			try
			{
				try
				{
					if (_process != null)
					{
						_session.ServerSession.StopProcess(_process);
						_process = null;
					}
				}
				finally
				{
					if (_session != null)
					{
						_session.Dispose();
						_session = null;
					}
				}
			}
			finally
			{
				if (_instance != null)
				{
					_instance.Dispose();
					_instance = null;
				}
			}
		}

		/// <summary>An alias object carrying the instance's host name, instance name and port - never an alias name.</summary>
		/// <remarks>A name would resolve through this machine's and this user's Aliases.config, and resolving those two
		/// paths creates both folders; AttachedDataViewTest.NewAlias is the same code for the same reason.</remarks>
		private ConnectionAlias NewAlias()
		{
			ConnectionAlias alias = new ConnectionAlias();
			alias.Name = "DebuggerPauseWaitCase";
			alias.InstanceName = _instance.InstanceName;
			alias.HostName = HostedInstance.LoopbackAddress;
			alias.OverridePortNumber = _instance.PortNumber;
			return alias;
		}

		/// <summary>The stand-in the case under way drives the debugger through.</summary>
		private StandInDataphoria _dataphoria;

		[SetUp]
		public void SetUpCase()
		{
			_dataphoria = new StandInDataphoria(_process);
		}

		[TearDown]
		public void TearDownCase()
		{
			if (_dataphoria != null)
			{
				// Whatever the case left behind: a debugger still started on this session would be the next case's, since
				// the session is the fixture's.
				_dataphoria.ExecuteScript("if exists(.System.Debug.GetDebuggers() where Session_ID = SessionID()) then .System.Debug.Stop();");
				_dataphoria.Dispose();
				_dataphoria = null;
			}
		}

		/// <summary>Starting the debugger issues no .System.Debug.WaitForPause(), and the wait that replaces it is running.</summary>
		/// <remarks>
		/// The whole of the defect this fixture exists for is the call this case asserts the absence of. It is asserted
		/// over several intervals rather than at the moment Start returns, because the wait thread is where such a call
		/// would be issued from and it has not run yet when Start returns.
		/// </remarks>
		[Test]
		public void StartingTheDebuggerIssuesNoWaitForPause()
		{
			Debugger debugger = NewDebugger();
			try
			{
				debugger.Start();
				Assert.That(debugger.IsStarted, Is.True, "the debugger did not start");
				Assert.That(debugger.IsWaitingForPause, Is.True, "nothing is watching for the debugger to pause");

				WaitForReads(3);
				Assert.That
				(
					_dataphoria.Requests().Where(request => request.Contains("WaitForPause")),
					Is.Empty,
					"the environment issued a call that is answered only once the debugger pauses"
				);
			}
			finally
			{
				DisposeDebugger(debugger);
			}
		}

		/// <summary>A pause is reported once, however many times the wait reads it.</summary>
		/// <remarks>
		/// Pause rather than a breakpoint: the engine's debugger reports itself paused as soon as every attached process
		/// is parked, and with no process attached that is the moment the pause is requested - so this is the shortest
		/// path to the state the wait is watching for, and DebugBreakpoints.d4 owns getting a program stopped at a
		/// breakpoint.
		/// </remarks>
		[Test]
		public void ThePauseWaitReportsOnePauseOnce()
		{
			Debugger debugger = NewDebugger();
			try
			{
				int reported = 0;
				debugger.PropertyChanged +=
					(sender, propertyNames) =>
					{
						if ((Array.IndexOf(propertyNames, "IsPaused") >= 0) && ((Debugger)sender).IsPaused)
							Interlocked.Increment(ref reported);
					};

				debugger.Start();
				debugger.Pause();
				WaitUntil(() => Volatile.Read(ref reported) > 0, "the wait never reported the pause");

				Assert.That(debugger.IsPaused, Is.True, "the pause was reported but the debugger does not read as paused");

				// Three more intervals: a wait that reported per read rather than on the rising edge would be well past
				// one by here.
				Thread.Sleep(3 * Debugger.PauseWaitIntervalMilliseconds);
				Assert.That(Volatile.Read(ref reported), Is.EqualTo(1), "the one pause was reported more than once");
			}
			finally
			{
				DisposeDebugger(debugger);
			}
		}

		/// <summary>Stopping and disposing the debugger end the wait, and starting it again leaves one wait rather than two.</summary>
		/// <remarks>
		/// The second start is made inside the interval the stopped thread is still sleeping out, which is the window a
		/// wait that ended on a flag rather than on its own identity would survive; such a thread shows up here as a
		/// second thread reading the debugger's row.
		/// </remarks>
		[Test]
		public void StoppingAndDisposingEndTheOneWait()
		{
			Debugger debugger = NewDebugger();
			try
			{
				debugger.Start();
				WaitForReads(2);
				int[] before = _dataphoria.ReadingThreads();
				Assert.That(before.Distinct().Count(), Is.EqualTo(1), "more than one thread read the debugger's row");

				debugger.Stop();
				Assert.That(debugger.IsWaitingForPause, Is.False, "Stop left something watching for the debugger to pause");

				debugger.Start();
				WaitForReads(before.Length + 2);

				// The steady state after the restart rather than every read in it: the outgoing thread can already be waiting
				// to make one last read when Stop runs - in the environment that is a callback its user-interface thread has
				// not got to yet - and that read is harmless, because the thread ends on the next look at its own identity. A
				// wait that had survived its Stop, on the other hand, would still be reading here.
				int settled = _dataphoria.ReadingThreads().Length;
				WaitForReads(settled + 4);
				int[] after = _dataphoria.ReadingThreads().Skip(settled).ToArray();
				Assert.That(after.Distinct().Count(), Is.EqualTo(1), "the restarted debugger is watched by more than one thread");
			}
			finally
			{
				DisposeDebugger(debugger);
			}
			Assert.That(debugger.IsWaitingForPause, Is.False, "Dispose left something watching for the debugger to pause");
		}

		/// <summary>A read that throws is reported and the wait goes on; the pause after it is still reported.</summary>
		/// <remarks>
		/// The wait used to end on the first throw out of a read. That is reachable without the connection having gone,
		/// because reporting a pause runs inside the same call - DebuggerPaused reads the stopped processes, and the
		/// Error column of that view is what bug-a-stopped-programs-error-cannot-be-read-by-a-client had throwing from
		/// any client - so one such throw left the environment with nothing watching for a pause and only a line in the
		/// Errors pane to say so - which is the defect this fixture exists for in miniature. So a failed read is
		/// reported and tried again rather than retiring the wait; ending it is StopPauseWait's to do.
		/// </remarks>
		[Test]
		public void AReadThatThrowsDoesNotEndTheWait()
		{
			Debugger debugger = NewDebugger();
			try
			{
				debugger.Start();
				_dataphoria.FailNextRead();
				WaitUntil(() => _dataphoria.FailedReads() == 1, "the read never failed");
				Assert.That(debugger.IsWaitingForPause, Is.True, "a read that threw ended the wait");

				// Waited for rather than read straight off: the read failing and the failure being reported are two steps on
				// the wait thread - the throw comes out of one Invoke and the report goes in through the next, which has to
				// retake the stand-in's lock - so the count of failed reads above becomes readable before the report lands.
				WaitUntil(() => _dataphoria.ReportedErrors() >= 1, "the failed read was never reported");
				// Exactly one even here, so that a first failure reported twice is caught where it happens; a report per
				// interval is what the same assertion at the end of the case catches, several intervals further on.
				Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1), "the failed read was not reported exactly once");

				int reads = _dataphoria.ReadingThreads().Length;
				WaitForReads(reads + 2);
				debugger.Pause();
				WaitUntil(() => debugger.IsPaused, "the wait stopped reporting pauses after a read threw");
				Assert.That(_dataphoria.ReportedErrors(), Is.EqualTo(1), "the failed read was reported more than once");
			}
			finally
			{
				DisposeDebugger(debugger);
			}
		}

		private Debugger NewDebugger()
		{
			return new Debugger(_dataphoria);
		}

		/// <summary>Stops the debugger on the server if it is still started, and disposes it.</summary>
		private void DisposeDebugger(Debugger debugger)
		{
			try
			{
				if (debugger.IsStarted)
					debugger.Stop();
			}
			finally
			{
				debugger.Dispose();
			}
		}

		/// <summary>Waits until the debugger's own row has been read at least the given number of times.</summary>
		private void WaitForReads(int count)
		{
			WaitUntil
			(
				() => _dataphoria.ReadingThreads().Length >= count,
				String.Format("the debugger's row was read fewer than {0} times", count)
			);
		}

		private static void WaitUntil(Func<bool> condition, string message)
		{
			Stopwatch elapsed = Stopwatch.StartNew();
			while (!condition())
			{
				if (elapsed.ElapsedMilliseconds > WaitMilliseconds)
					Assert.Fail(String.Format("{0} within {1} ms", message, WaitMilliseconds));
				Thread.Sleep(PollMilliseconds);
			}
		}

		/// <summary>
		/// What the development environment looks like to the <see cref="Debugger"/>: the scripts and queries it issues,
		/// recorded with the thread that issued each, answered on one real server process under one lock.
		/// </summary>
		/// <remarks>
		/// The lock is as much the point of this class as the recording is. The real implementation answers all of these
		/// on its user-interface thread, and <see cref="Invoke(Delegate)"/> is what the debugger's wait thread marshals
		/// through to reach it; here Invoke runs the delegate on the calling thread, so without the lock a case would be
		/// calling one server process from two threads at once, which the environment never does.
		/// </remarks>
		private sealed class StandInDataphoria : IDataphoria
		{
			public StandInDataphoria(IServerProcess process)
			{
				_process = process;
				_warnings = new Frontend.Client.Windows.ErrorListView();
				// A real errors pane, so that what a case counts is an error actually appended to one - the debugger reports
				// with warning false, which is the event this control raises for an error rather than a warning.
				_warnings.OnErrorsAdded += delegate { Interlocked.Increment(ref _reportedErrors); };
			}

			/// <summary>The query the debugger's wait reads the debugger's own row with.</summary>
			private const string DebuggerStateQuery = "(.System.Debug.GetDebuggers() where Session_ID = SessionID())[]";

			private readonly IServerProcess _process;
			private readonly object _syncHandle = new object();
			private readonly List<string> _requests = new List<string>();
			private readonly List<int> _readingThreads = new List<int>();
			private bool _failNextRead;
			private int _failedReads;
			private int _reportedErrors;
			private Frontend.Client.Windows.ErrorListView _warnings;

			/// <summary>Every script and query the debugger has issued, in order.</summary>
			public string[] Requests()
			{
				lock (_syncHandle)
					return _requests.ToArray();
			}

			/// <summary>Makes the next read of the debugger's own row throw, as a read inside a pause report can.</summary>
			public void FailNextRead()
			{
				lock (_syncHandle)
					_failNextRead = true;
			}

			/// <summary>How many reads have been failed on request.</summary>
			public int FailedReads()
			{
				lock (_syncHandle)
					return _failedReads;
			}

			/// <summary>How many errors the debugger has appended to the errors pane.</summary>
			public int ReportedErrors()
			{
				return Volatile.Read(ref _reportedErrors);
			}

			/// <summary>The thread that issued each read of the debugger's own row, in order.</summary>
			public int[] ReadingThreads()
			{
				lock (_syncHandle)
					return _readingThreads.ToArray();
			}

			private void Record(string request)
			{
				_requests.Add(request);
				if (request == DebuggerStateQuery)
				{
					_readingThreads.Add(Environment.CurrentManagedThreadId);
					if (_failNextRead)
					{
						_failNextRead = false;
						_failedReads++;
						throw new InvalidOperationException("a read of the debugger's own row that the case asked to fail");
					}
				}
			}

			public void Dispose()
			{
				if (_warnings != null)
				{
					_warnings.Dispose();
					_warnings = null;
				}
				if (Disposed != null)
					Disposed(this, EventArgs.Empty);
			}

			public event EventHandler Disposed;

			// The members the debugger reaches

			// Accessors that do nothing rather than fields: this stand-in is handed an open session and never connects or
			// disconnects, so there is nothing to raise them from, and a field nothing raises is a warning.
			public event EventHandler Connected { add { } remove { } }
			public event EventHandler Disconnected { add { } remove { } }

			public bool IsConnected { get { return _process != null; } }

			public Frontend.Client.Windows.ErrorListView Warnings { get { return _warnings; } }

			public object Invoke(Delegate method)
			{
				return Invoke(method, null);
			}

			public object Invoke(Delegate method, params object[] args)
			{
				lock (_syncHandle)
					return method.DynamicInvoke(args);
			}

			public void ExecuteScript(string script)
			{
				lock (_syncHandle)
				{
					Record(script);
					IServerScript prepared = _process.PrepareScript(script);
					try
					{
						prepared.Execute(null);
					}
					finally
					{
						_process.UnprepareScript(prepared);
					}
				}
			}

			public IDataValue EvaluateQuery(string query)
			{
				return EvaluateQuery(query, null);
			}

			public IDataValue EvaluateQuery(string query, DataParams paramsValue)
			{
				lock (_syncHandle)
				{
					Record(query);
					IServerExpressionPlan plan = _process.PrepareExpression(query, paramsValue);
					try
					{
						return plan.Evaluate(paramsValue);
					}
					finally
					{
						_process.UnprepareExpression(plan);
					}
				}
			}

			public IServerCursor OpenCursor(string query)
			{
				return OpenCursor(query, null);
			}

			public IServerCursor OpenCursor(string query, DataParams paramsValue)
			{
				lock (_syncHandle)
				{
					Record(query);
					IServerExpressionPlan plan = _process.PrepareExpression(query, paramsValue);
					try
					{
						return plan.Open(paramsValue);
					}
					catch
					{
						_process.UnprepareExpression(plan);
						throw;
					}
				}
			}

			public void CloseCursor(IServerCursor cursor)
			{
				lock (_syncHandle)
				{
					IServerExpressionPlan plan = cursor.Plan;
					plan.Close(cursor);
					_process.UnprepareExpression(plan);
				}
			}

			// Everything else: present because the interface declares it, and reached by nothing the debugger does. A
			// throw rather than a null answer, so that a debugger that grows a dependency on the rest of the environment
			// says so here rather than failing somewhere further away.

			private static Exception NotUsed()
			{
				return new NotSupportedException("the debugger does not use this member of IDataphoria");
			}

			public event EventHandler OnFormDesignerLibrariesChanged { add { } remove { } }

			public Frontend.Client.Windows.Session FrontendSession { get { throw NotUsed(); } }
			public IServerProcess UtilityProcess { get { throw NotUsed(); } }
			public DataSession DataSession { get { throw NotUsed(); } }
			public BOP.Settings Settings { get { throw NotUsed(); } }
			public Debugger Debugger { get { throw NotUsed(); } }

			public FileDesignBuffer PromptForFileBuffer(IDesigner designer, string fileName) { throw NotUsed(); }
			public DocumentDesignBuffer PromptForDocumentBuffer(IDesigner designer, string libraryName, string documentName) { throw NotUsed(); }
			public void RefreshDocuments(string libraryName) { throw NotUsed(); }
			public void OpenFiles(string[] args) { throw NotUsed(); }
			public IDesigner GetDesigner(DesignBuffer buffer) { throw NotUsed(); }
			public IDesigner OpenDesigner(DesignerInfo info, DesignBuffer buffer) { throw NotUsed(); }
			public DesignBuffer DesignBufferFromLocator(out DesignerInfo info, DebugLocator locator) { throw NotUsed(); }
			public void OpenLocator(DebugLocator locator) { throw NotUsed(); }
			public DesignerInfo GetDefaultDesigner(string documentTypeID) { throw NotUsed(); }
			public void Execute(string query, DataParams paramsValue, Action<IRow> action) { throw NotUsed(); }
			public Dataphoria.TextEditor.TextEditor EvaluateAndEdit(string expression, string documentTypeID) { throw NotUsed(); }
			public Frontend.Client.Windows.Session GetLiveDesignableFrontendSession() { throw NotUsed(); }
			public void RefreshLibraries() { throw NotUsed(); }
			public void EnsureSecurityRegistered() { throw NotUsed(); }
			public void AttachForm(Dataphoria.BaseForm form) { throw NotUsed(); }
			public void InvokeHelp(string keyword) { throw NotUsed(); }
			public bool DocumentExists(string libraryName, string documentName) { throw NotUsed(); }
			public void CheckDocumentOverwrite(string libraryName, string documentName) { throw NotUsed(); }
			public void EnsureServerConnection() { throw NotUsed(); }
			public void Disconnect() { throw NotUsed(); }
			public IDesigner NewDesigner() { throw NotUsed(); }
			public void OpenFile() { throw NotUsed(); }
			public void OpenFileWith() { throw NotUsed(); }
			public void SaveCatalog() { throw NotUsed(); }
			public void BackupCatalog() { throw NotUsed(); }
			public void UpgradeLibraries() { throw NotUsed(); }
			public string GetCurrentLibraryName() { throw NotUsed(); }
			public void AddDesignerForm(Frontend.Client.IFormInterface interfaceValue, IDesigner designer) { throw NotUsed(); }
			public DesignerInfo ChooseDesigner(string documentTypeID) { throw NotUsed(); }
			public void RegisterDesigner(DesignBuffer buffer, IDesigner designer) { throw NotUsed(); }
			public void UnregisterDesigner(DesignBuffer buffer) { throw NotUsed(); }
			public void CheckNotRegistered(DesignBuffer buffer) { throw NotUsed(); }
			public bool LocateToError(Exception exception) { throw NotUsed(); }
			public void ErrorHighlighted(Exception exception) { throw NotUsed(); }
			public void ErrorSelected(Exception exception) { throw NotUsed(); }
			public object GetService(Type serviceType) { throw NotUsed(); }
		}
	}
}
