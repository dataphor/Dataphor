/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

#define LOADFROMLIBRARIES
#define PROCESSSTREAMSOWNED // Determines whether or not the process will deallocate all streams allocated by the process.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;

namespace Alphora.Dataphor.DAE.Server
{
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Debug;
	using Alphora.Dataphor.DAE.Device.ApplicationTransaction;
	using Alphora.Dataphor.DAE.Device.Catalog;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using RealSQL = Alphora.Dataphor.DAE.Language.RealSQL;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;
	using Alphora.Dataphor.DAE.Streams;

	// ServerProcess
	public class ServerProcess : ServerChildObject, IServerProcess
	{
		internal ServerProcess(ServerSession serverSession) : base()
		{
			InternalCreate(serverSession, new ProcessInfo(serverSession.SessionInfo));
		}
		
		internal ServerProcess(ServerSession serverSession, ProcessInfo processInfo) : base()
		{
			InternalCreate(serverSession, processInfo);
		}
		
		private void InternalCreate(ServerSession serverSession, ProcessInfo processInfo)
		{
			_serverSession = serverSession;
			_plans = new ServerPlans();
			_scripts = new ServerScripts();
			_parser = new Parser();
			_processID = GetHashCode();
			_processInfo = processInfo;
			_deviceSessions = new Schema.DeviceSessions(false);
			_streamManager = (IStreamManager)this;
			_valueManager = new ValueManager(this, this);
			#if PROCESSSTREAMSOWNED
			_ownedStreams = new Dictionary<StreamID, bool>();
			#endif

			_executingPrograms = new Programs();
			_processLocalStack = new List<DataParams>();
			PushProcessLocals();
			_processProgram = new Program(this);
			_processProgram.Start(null);
			
			if (_serverSession.DebuggedByID > 0)
				_serverSession.Server.GetDebugger(_serverSession.DebuggedByID).Attach(this);
		}
		
		private bool _disposed;
		
		protected void DeallocateProcessLocals(DataParams paramsValue)
		{
			foreach (DataParam param in paramsValue)
				DataValue.DisposeValue(_valueManager, param.Value);
		}
	
		protected void DeallocateProcessLocalStack()
		{
			foreach (DataParams paramsValue in _processLocalStack)
				DeallocateProcessLocals(paramsValue);
		}
		
		protected override void Dispose(bool disposing)
		{
			// Disposal is a call on the process like any other, and takes the latch BeginCall/EndCall take: two threads
			// must never run down this object graph at once. Engine.TerminateProcess calls TerminateProcessThread first,
			// but that waits only for ExecutingThread, and the cleanup ExecuteAsync's worker runs once its script has
			// finished - SystemExecuteAsyncNode.ExecuteResults, which disposes the ServerScript - holds no executing
			// thread. A StopProcess landing in that window used to tear the scripts and batches collections apart and
			// report the resulting null dereference as a nil at the StopProcess statement.
			// Cost: Dispose now waits for whatever call is in flight, and how long that can be is the caller's to know.
			// Engine.TerminateProcess and ServerSession.StopProcesses abort the executing thread first and give up with
			// ProcessNotResponding after ProcessTerminationTimeout / 2, so the wait they leave this lock is short - except
			// for a thread parked in BeginCall on the concurrent-process throttle, which has not raised the executing-thread
			// count, so TerminateProcessThread returns at once and the whole of Engine.ProcessWaitTimeout falls to this lock.
			// IServerSession.StopProcess(IServerProcess) aborts nothing - it is the only StopProcess on that interface, so it
			// is the one the client library and SystemExecuteAsyncNode's cleanup use - and waits for as long as the call runs.
			// NOTE: this takes the process latch before the session's process collection - base.Dispose fires Disposed, which
			// ServerChildObjects answers by disowning under the collection's lock. The reverse order exists in that class:
			// Removing disposes an owned child while holding it. Not reachable for a process today, because the only path
			// there is ServerProcesses.Dispose -> Clear and ServerSession.Dispose drains the collection with StopProcesses
			// first. If a process is ever removed from its session by Clear, Remove or RemoveAt instead of being disowned,
			// that is the deadlock, and the fix is to disown before disposing there, not to drop this lock.
			lock (_syncHandle)
				InternalDispose(disposing);
		}

		private void InternalDispose(bool disposing)
		{
			// The steps run in the order they always have, and each runs whatever an earlier one threw - this was a nest of
			// finally blocks, one per step. The first failure is the one raised and each later one is attached to it, where
			// a failing finally used to replace whatever was already in flight.
			CleanupErrors errors = new CleanupErrors();

			errors.Run(() =>
			{
				if (_debuggedBy != null)
					_debuggedBy.Detach(this);

				if (_applicationTransactionID != Guid.Empty)
					InternalLeaveApplicationTransaction();
			});

			if (_transactions != null)
			{
				// Rollback all active transactions, whatever the rollback of an inner one threw, unless a failing one has not ended its level
				int levelCount = _transactions.Count + 1;
				while (InTransaction && (_transactions.Count < levelCount))
				{
					levelCount = _transactions.Count;
					errors.Run(RollbackTransaction);
				}

				errors.Run(_transactions.UnprepareDeferredConstraintChecks);
			}

			errors.Run(() =>
			{
				if (_plans != null)
					foreach (ServerPlan plan in _plans)
					{
						if (plan.ActiveCursor != null)
							plan.ActiveCursor.Dispose();
					}
			});

			// A D4 cursor the script never closed belongs to the session's cursor manager, which is
			// disposed after the session's processes are - but the cursor holds a table bound to a program
			// on this process and a copy of this process's stack values, and releases them through this
			// process's managers, so by then it is holding a process that has already nulled them. Closing
			// it here, while the process is still usable and before CloseDeviceSessions, is what makes
			// releasing that copy safe, and closes the cursor's table against device sessions still open.
			// Its own step, because a plan cursor that fails to close must not leave a D4 cursor holding
			// this process: that one would reach the session's cursor manager at disconnect instead, where
			// the release it owes dereferences the managers this process has by then nulled.
			errors.Run(() =>
			{
				if (_serverSession != null)
					_serverSession.CloseProcessCursors(this);
			});

			if (_deviceSessions != null)
			{
				errors.Run(CloseDeviceSessions);
				errors.Run(() =>
				{
					_deviceSessions.Dispose();
					_deviceSessions = null;
				});
			}

			if (_remoteSessions != null)
			{
				errors.Run(CloseRemoteSessions);
				errors.Run(() =>
				{
					_remoteSessions.Dispose();
					_remoteSessions = null;
				});
			}

			if (_transactions != null)
				errors.Run(() =>
				{
					_transactions.Dispose();
					_transactions = null;
				});

			if (_processProgram != null)
				errors.Run(() =>
				{
					_processProgram.Stop(null);
					_processProgram = null;
				});

			if (_processLocalStack != null)
				errors.Run(() =>
				{
					DeallocateProcessLocalStack();
					_processLocalStack = null;
				});

			if (_scripts != null)
			{
				errors.Run(UnprepareScripts);
				errors.Run(() =>
				{
					_scripts.Dispose();
					_scripts = null;
				});
			}

			if (_plans != null)
			{
				errors.Run(UnpreparePlans);
				errors.Run(() =>
				{
					_plans.Dispose();
					_plans = null;
				});
			}

			if ((errors.Exception == null) && !_disposed)
				_disposed = true;

			#if PROCESSSTREAMSOWNED
			errors.Run(ReleaseStreams);
			#endif

			_executingPrograms = null;
			_streamManager = null;
			_valueManager = null;
			_serverSession = null;
			_processID = -1;
			_parser = null;

			// Last, and run whatever failed: it fires Disposed, which disowns this process from its session's collection.
			errors.Run(() => base.Dispose(disposing));

			errors.ThrowIfAny();
		}

		// ServerSession
		private ServerSession _serverSession;
		public ServerSession ServerSession { get { return _serverSession; } }
		
		// This is an internal program used to ensure that there is always at
		// least on executing program on the process. At this point, this is used 
		// only by the value manager to evaluate sorts and perform scalar 
		// representation processing to avoid the overhead of having to create
		// a program each time a sort comparison or scalar transformation is
		// required. Even then, it is only necessary for out-of-process
		// processes, or in-process Dataphoria processes.
		private Program _processProgram;
		
		// ProcessID
		private int _processID = -1;
		public int ProcessID { get { return _processID; } }
		
		// ProcessInfo
		private ProcessInfo _processInfo;
		public ProcessInfo ProcessInfo { get { return _processInfo; } }
		
		/// <summary>Determines the default isolation level for transactions on this process.</summary>
		public IsolationLevel DefaultIsolationLevel
		{
			get { return _processInfo.DefaultIsolationLevel; }
			set { _processInfo.DefaultIsolationLevel = value; }
		}
		
		/// <summary>Returns the isolation level of the current transaction, if one is active. Otherwise, returns the default isolation level.</summary>
		public IsolationLevel CurrentIsolationLevel()
		{
			return _transactions.Count > 0 ? _transactions.CurrentTransaction().IsolationLevel : DefaultIsolationLevel;
		}
		
		// MaxStackDepth
		public int MaxStackDepth
		{
			get { return _executingPrograms.Count == 0 ? _serverSession.SessionInfo.DefaultMaxStackDepth : ExecutingProgram.Stack.MaxStackDepth; }
			set 
			{ 
				if (_executingPrograms.Count == 0)
					_serverSession.SessionInfo.DefaultMaxStackDepth = value;
				else
					ExecutingProgram.Stack.MaxStackDepth = value;
			}
		}
		
		// MaxCallDepth
		public int MaxCallDepth
		{
			get { return _executingPrograms.Count == 0 ? _serverSession.SessionInfo.DefaultMaxCallDepth : ExecutingProgram.Stack.MaxCallDepth; }
			set
			{
				if (_executingPrograms.Count == 0)
					_serverSession.SessionInfo.DefaultMaxCallDepth = value;
				else
					ExecutingProgram.Stack.MaxCallDepth = value;
			}
		}
		
		// NonLogged - Indicates whether logging is performed within the device.  
		// Is is an error to attempt non logged operations against a device that does not support non logged operations
		private int _nonLoggedCount;
		public bool NonLogged
		{
			get { return _nonLoggedCount > 0; }
			set { _nonLoggedCount += (value ? 1 : (NonLogged ? -1 : 0)); }
		}
		
		// IServerProcess.GetServerProcess()
		ServerProcess IServerProcess.GetServerProcess()
		{
			return this;
		}

		// IServerProcess.Session
		IServerSession IServerProcess.Session { get { return _serverSession; } }
		
		// Parsing
		private Parser _parser;		
		private RealSQL.Parser _sqlParser;
		private RealSQL.Compiler _sqlCompiler;

		private void EnsureSQLCompiler()
		{
			if (_sqlParser == null)
			{
				_sqlParser = new RealSQL.Parser();
				_sqlCompiler = new RealSQL.Compiler();
			}
		}
		
		public Statement ParseScript(string script, ParserMessages messages)
		{
			Statement statement;								  
			if (_processInfo.Language == QueryLanguage.RealSQL)
			{
				EnsureSQLCompiler();
				statement = _sqlCompiler.Compile(_sqlParser.ParseScript(script));
			}
			else
				statement = _parser.ParseScript(script, messages);
			return statement;
		}
		
		public Statement ParseStatement(string statement, ParserMessages messages)
		{
			Statement localStatement;
			if (_processInfo.Language == QueryLanguage.RealSQL)
			{
				EnsureSQLCompiler();
				localStatement = _sqlCompiler.Compile(_sqlParser.ParseStatement(statement));
			}
			else
				localStatement = _parser.ParseStatement(statement, messages);
			return localStatement;
		}
		
		public Expression ParseExpression(string expression)
		{
			Expression localExpression;
			if (_processInfo.Language == QueryLanguage.RealSQL)
			{
				EnsureSQLCompiler();
				Statement localStatement = _sqlCompiler.Compile(_sqlParser.ParseStatement(expression));
				if (localStatement is SelectStatement)
					localExpression = ((SelectStatement)localStatement).CursorDefinition;
				else
					throw new CompilerException(CompilerException.Codes.TableExpressionExpected);
			}
			else
				localExpression = _parser.ParseCursorDefinition(expression);
			return localExpression;
		}

		// Plans
		private ServerPlans _plans;
		public ServerPlans Plans { get { return _plans; } }
        
		private void UnpreparePlans()
		{
			CleanupErrors errors = new CleanupErrors();
			while (_plans.Count > 0)
			{
				try
				{
					ServerPlan plan = _plans.DisownAt(0) as ServerPlan;
					if (!ServerSession.ReleaseCachedPlan(this, plan))
						plan.Dispose();
					else
						plan.NotifyReleased();
				}
				catch (Exception E)
				{
					errors.Add(E);
				}
			}
			errors.ThrowIfAny();
		}
        
		// Scripts
		private ServerScripts _scripts;
		public ServerScripts Scripts { get { return _scripts; } }

		private void UnprepareScripts()
		{
			// NOTE: check-then-act over a collection another thread could be emptying - ServerChildObjects locks each
			// operation but not the pair, so Count can read non-zero and DisownAt(0) then find the slot already cleared.
			// Safe only because Dispose, the one caller, now holds the process's call latch, so nothing else is running
			// through the process. UnpreparePlans above and ServerScript.UnprepareBatches have the same shape and the
			// same protection: each is reached only from a Dispose that runs under this latch. If another path that
			// disposes these collections concurrently is ever found, the fix is an atomic "disown the first item or
			// report empty" primitive on ServerChildObjects, not a second lock here: two threads running down the same
			// object graph is the defect, and a lock at the crash site only makes it quiet.
			CleanupErrors errors = new CleanupErrors();
			while (_scripts.Count > 0)
			{
				try
				{
					_scripts.DisownAt(0).Dispose();
				}
				catch (Exception E)
				{
					errors.Add(E);
				}
			}
			errors.ThrowIfAny();
		}
		
		#if USEROWMANAGER
		// RowManager
		public RowManager RowManager { get { return FServerSession.Server.RowManager; } }
		#endif
		
		#if USESCALARMANAGER
		// ScalarManager
		public ScalarManager ScalarManager { get { return FServerSession.Server.ScalarManager; } }
		#endif
		
		// IValueManager
		private IValueManager _valueManager;
		public IValueManager ValueManager { get { return _valueManager; } }
		
		// IStreamManager
		private IStreamManager _streamManager;
		public IStreamManager StreamManager { get { return _streamManager; } }
		
		#if PROCESSSTREAMSOWNED
		private Dictionary<StreamID, bool> _ownedStreams;
		
		private void ReleaseStreams()
		{
			if (_ownedStreams != null)
			{
				foreach (StreamID streamID in _ownedStreams.Keys)
					try
					{
						ServerSession.Server.StreamManager.Deallocate(streamID);
					}
					catch
					{
						// Just keep going, get rid of as many as possible.
					}

				_ownedStreams = null;
			}
		}
		#endif
		
		StreamID IStreamManager.Allocate()
		{
			StreamID streamID = ServerSession.Server.StreamManager.Allocate();
			#if PROCESSSTREAMSOWNED
			_ownedStreams.Add(streamID, false);
			#endif
			return streamID;
		}
		
		StreamID IStreamManager.Reference(StreamID streamID)
		{
			StreamID localStreamID = ServerSession.Server.StreamManager.Reference(streamID);
			#if PROCESSSTREAMSOWNED
			_ownedStreams.Add(localStreamID, true);
			#endif
			return localStreamID;
		}
		
		public StreamID Register(IStreamProvider streamProvider)
		{
			StreamID streamID = ServerSession.Server.StreamManager.Register(streamProvider);
			#if PROCESSSTREAMSOWNED
			_ownedStreams.Add(streamID, false);
			#endif
			return streamID;
		}
		
		void IStreamManager.Deallocate(StreamID streamID)
		{
			#if PROCESSSTREAMSOWNED
			_ownedStreams.Remove(streamID);
			#endif
			ServerSession.Server.StreamManager.Deallocate(streamID);
		}
		
		Stream IStreamManager.Open(StreamID streamID, LockMode lockMode)
		{
			return ServerSession.Server.StreamManager.Open(_processID, streamID, lockMode);
		}

		IRemoteStream IStreamManager.OpenRemote(StreamID streamID, LockMode lockMode)
		{
			return ServerSession.Server.StreamManager.OpenRemote(_processID, streamID, lockMode);
		}

		#if UNMANAGEDSTREAM
		void IStreamManager.Close(StreamID AStreamID)
		{
			ServerSession.Server.StreamManager.Close(FProcessID, AStreamID);
		}
		#endif
		
		// ClassLoader
		public object CreateObject(ClassDefinition classDefinition, object[] arguments)
		{
			return _serverSession.Server.Catalog.ClassLoader.CreateObject(CatalogDeviceSession, classDefinition, arguments);
		}
		
		public Type CreateType(ClassDefinition classDefinition)
		{
			return _serverSession.Server.Catalog.ClassLoader.CreateType(CatalogDeviceSession, classDefinition);
		}
		
		// DeviceSessions		
		private Schema.DeviceSessions _deviceSessions;
		internal Schema.DeviceSessions DeviceSessions { get { return _deviceSessions; } }

		public Schema.DeviceSession DeviceConnect(Schema.Device device)
		{
			int index = DeviceSessions.IndexOf(device);
			if (index < 0)
			{
				EnsureDeviceStarted(device);
				Schema.DeviceSession session = device.Connect(this, ServerSession.SessionInfo);
				try
				{
					#if REFERENCECOUNTDEVICESESSIONS
					session.FReferenceCount = 1;
					#endif
					// Each level gets the isolation level it was begun at, indexed by how deep the new session already is:
					// the levels being caught up on are the outer ones, and a client may have begun each at a different
					// level. On a SQL device the outermost level's is the one that becomes the back-end transaction's
					// (SQLDeviceSession.InternalBeginTransaction records it only at Transactions.Count == 1), so passing
					// the innermost level's here ran the whole back-end transaction at the wrong isolation.
					while (session.Transactions.Count < _transactions.Count)
						session.BeginTransaction(_transactions[session.Transactions.Count].IsolationLevel);
					DeviceSessions.Add(session);
					return session;
				}
				catch
				{
					device.Disconnect(session);
					throw;
				}
			}
			else
			{
				#if REFERENCECOUNTDEVICESESSIONS
				DeviceSessions[index].FReferenceCount++;
				#endif
				return DeviceSessions[index];
			}
		}
		
		internal void CloseDeviceSessions()
		{
			while (DeviceSessions.Count > 0)
				DeviceSessions[0].Device.Disconnect(DeviceSessions[0]);
		}
		
		public void DeviceDisconnect(Schema.Device device)
		{
			int index = DeviceSessions.IndexOf(device);
			if (index >= 0)
			{
				#if REFERENCECOUNTDEVICESESSIONS
				DeviceSessions[index].FReferenceCount--;
				if (DeviceSessions[index].FReferenceCount == 0)
				#endif
				device.Disconnect(DeviceSessions[index]);
			}
		}
		
		public void EnsureDeviceStarted(Schema.Device device)
		{
			ServerSession.Server.StartDevice(this, device);
		}
		
		// CatalogDeviceSession
		public CatalogDeviceSession CatalogDeviceSession
		{
			get
			{
				CatalogDeviceSession session = DeviceConnect(ServerSession.Server.CatalogDevice) as CatalogDeviceSession;
				Error.AssertFail(session != null, "Could not connect to catalog device");
				return session;
			}
		}
		
		// RemoteSessions
		private RemoteSessions _remoteSessions;
		internal RemoteSessions RemoteSessions
		{
			get 
			{ 
				if (_remoteSessions == null)
					_remoteSessions = new RemoteSessions();
				return _remoteSessions; 
			}
		}
		
		internal string RemoteSessionClassName = "Alphora.Dataphor.DAE.Server.RemoteSessionImplementation,AlphoraDataphorServer";
		
		/// <summary>Brings a connection to another Dataphor server up to this process's transaction depth, beginning each level it is missing at the isolation level that level was begun at.</summary>
		/// <remarks>
		/// The one place a connection is enlisted in a transaction, and the guarantee the rest of the transaction code rests on:
		/// work only ever reaches a connection through <see cref="RemoteConnect"/>, which calls this before returning it, so
		/// every remote operation runs at a remote level corresponding to this process's innermost level and the levels a
		/// connection is missing are ones no work was done at. See the invariant on <see cref="RemoteSession.TransactionCount"/>.
		/// </remarks>
		// NOTE: a site that reached Execute, Evaluate or PrepareTableVar on a RemoteSession without coming through RemoteConnect
		// would break that argument rather than merely skip an optimisation - its work would land at whatever level the
		// connection last held. Verified by grep over src and libraries: Plan.RemoteConnect and Program.RemoteConnect both
		// delegate here and are the only ways a plan node reaches a connection (SystemNodes.cs for ExecuteOn and EvaluateOn,
		// TableNodes.cs for select … on <link>), no site holds a RemoteSession across statements, and the one other caller, in
		// Runtime.Data/SystemTableValues.cs, is inside #if OnExpression and is not compiled.
		private void EnlistRemoteSession(RemoteSession session)
		{
			// Indexed by the connection's own depth, as DeviceConnect's catch-up is: the levels being caught up on are the
			// outer ones, each with the isolation level it was begun at.
			while (session.TransactionCount < _transactions.Count)
				session.BeginTransaction(_transactions[session.TransactionCount].IsolationLevel);

			// The guarantee above, asserted at the one seam that gives it.
			Error.AssertFail
			(
				session.TransactionCount == _transactions.Count,
				"The connection for server link \"{0}\" has {1} transaction level(s) open where this process has {2}.",
				session.ServerLink.Name,
				session.TransactionCount,
				_transactions.Count
			);
		}

		/// <summary>This process's connection to another Dataphor server through the given link, opened on first use and brought up to the process's transaction depth on every use.</summary>
		/// <remarks>
		/// The funnel for every use of a link - <c>Program.RemoteConnect</c> for the three runtime sites (<c>ExecuteOn</c>,
		/// <c>EvaluateOn</c> and <c>select … on &lt;link&gt;</c>) and <c>Plan.RemoteConnect</c> for the compile-time one that
		/// describes a remote table - which is why the refusal of work the transaction no longer accepts is asked here, and why
		/// the enlistment is. Refusing the compile-time path too is harmless: it only happens as part of a statement that would
		/// be refused anyway.
		/// </remarks>
		internal RemoteSession RemoteConnect(Schema.ServerLink serverLink)
		{
			CheckTransactionAcceptsWork();

			int index = RemoteSessions.IndexOf(serverLink);
			if (index >= 0)
			{
				RemoteSession heldSession = RemoteSessions[index];
				try
				{
					EnlistRemoteSession(heldSession);
					return heldSession;
				}
				catch (Exception exception)
				{
					// The same rule the transaction begin applied before this reclaim moved here: a connection with no level of
					// its own open is a participant in no transaction this process still has open, so nothing has been done on
					// it that this process's transaction protocol still owes an answer for, and it may be let go and this use
					// connect again. One that does hold a level may not be - work has been done on it at a level that is still
					// open, and forgetting it would let the local commit believe the remote half committed - so its failure is
					// the caller's. A connection whose catch-up failed part-way keeps the levels it did open, which is a legal
					// state under the invariant on RemoteSession.TransactionCount and needs no unwinding.
					if (heldSession.InTransaction)
						throw;

					DiscardRemoteSession(heldSession, exception);
				}
			}

			// Exactly one retry: a discarded connection falls through to here, and a failure here reaches the caller.
			RemoteSession session = (RemoteSession)Activator.CreateInstance(Type.GetType(RemoteSessionClassName, true), this, serverLink);
			try
			{
				EnlistRemoteSession(session);
				RemoteSessions.Add(session);
				return session;
			}
			catch
			{
				session.Dispose();
				throw;
			}
		}
		
		internal void RemoteDisconnect(Schema.ServerLink serverLink)
		{
			int index = RemoteSessions.IndexOf(serverLink);
			if (index >= 0)
				RemoteSessions[index].Dispose();
			else
				throw new ServerException(ServerException.Codes.NoRemoteSessionForServerLink, serverLink.Name);
		}
		
		internal void CloseRemoteSessions()
		{
			while (RemoteSessions.Count > 0)
				RemoteSessions[0].Dispose();
		}
		
		// Plans
		/// <summary>Indicates whether or not warnings encountered during compilation of plans on this process will be reported.</summary>
		public bool SuppressWarnings
		{
			get { return _processInfo.SuppressWarnings; }
			set { _processInfo.SuppressWarnings = value; }
		}
		
		// ProcessLocals
		private List<DataParams> _processLocalStack;
		public DataParams ProcessLocals { get { return _processLocalStack[_processLocalStack.Count - 1]; } }
		
		public void PushProcessLocals()
		{
			_processLocalStack.Add(new DataParams());
		}
		
		public void PopProcessLocals()
		{
			DeallocateProcessLocals(ProcessLocals);
			_processLocalStack.RemoveAt(_processLocalStack.Count - 1);
		}
		
		public void AddProcessLocal(DataParam LParam)
		{
			DataParams processLocals = ProcessLocals;
			int paramIndex = processLocals.IndexOf(LParam.Name);
			if (paramIndex >= 0)
			{
				DataValue.DisposeValue(_valueManager, processLocals[paramIndex].Value);
				processLocals[paramIndex].Value = LParam.Value;
				LParam.Value = null;
			}
			else
				processLocals.Add(LParam);
		}
		
		private void Compile(Plan plan, Program program, Statement statement, DataParams paramsValue, bool isExpression, SourceContext sourceContext)
		{
			#if TIMING
			DateTime startTime = DateTime.Now;
			System.Diagnostics.Debug.WriteLine(String.Format("{0} -- ServerSession.Compile", DateTime.Now.ToString("hh:mm:ss.ffff")));
			#endif
			Schema.DerivedTableVar tableVar = null;
			tableVar = new Schema.DerivedTableVar(plan.GetNextObjectID(), Schema.Object.NameFromGuid(program.ID));
			tableVar.SessionObjectName = tableVar.Name;
			tableVar.SessionID = plan.SessionID;
			plan.PushCreationObject(tableVar);
			try
			{
				DataParams localParamsValue = new DataParams();
				if (program.ShouldPushLocals)
					foreach (DataParam param in ProcessLocals)
						localParamsValue.Add(param);

				if (paramsValue != null)
					foreach (DataParam param in paramsValue)
						localParamsValue.Add(param);

				program.Code = Compiler.Compile(plan, statement, localParamsValue, isExpression, sourceContext);
				program.SetSourceContext(sourceContext);

				// Include dependencies for any process context that may be being referenced by the plan
				// This is necessary to support the variable declaration statements that will be added to support serialization of the plan
				if (program.ShouldPushLocals && plan.NewSymbols != null)
					foreach (Symbol symbol in plan.NewSymbols)
					{
						program.ProcessLocals.Add(new DataParam(symbol.Name, symbol.DataType, Modifier.Var));
						plan.PlanCatalog.IncludeDependencies(CatalogDeviceSession, plan.Catalog, symbol.DataType, EmitMode.ForRemote);
					}

				if (!plan.Messages.HasErrors && isExpression)
				{
					if (program.Code.DataType == null)
						throw new CompilerException(CompilerException.Codes.ExpressionExpected);
					program.DataType = CopyDataType(plan, program.Code, tableVar);
				}
			}
			finally
			{
				plan.PopCreationObject();
			}
			#if TIMING
			System.Diagnostics.Debug.WriteLine(String.Format("{0} -- ServerSession.Compile -- Compile Time: {1}", DateTime.Now.ToString("hh:mm:ss.ffff"), (DateTime.Now - startTime).ToString()));
			#endif
		}
        
		internal ServerPlan CompileStatement(Statement statement, ParserMessages messages, DataParams paramsValue, SourceContext sourceContext)
		{
			ServerStatementPlan plan = new ServerStatementPlan(this);
			try
			{
				if (messages != null)
					plan.Plan.Messages.AddRange(messages);
				// Off in every configuration, so this is a read of one static bool unless a test run has turned it on; the
				// snapshot is kept on the plan because each execution compares against the statement as the caller wrote it
				// rather than against whatever the previous execution left (StatementChangeCheck says why).
				StatementSnapshot snapshot = StatementChangeCheck.Snapshot(statement);
				Compile(plan.Plan, plan.Program, statement, paramsValue, false, sourceContext);
				StatementChangeCheck.Verify(statement, snapshot, "compiling", sourceContext);
				plan.StatementSnapshot = snapshot;
				plan.SourceStatement = statement;
				plan.SourceContext = sourceContext;
				// Stamped at compilation and not only on admission to the shared plan memo (PlanCache.Add, which deliberately
				// re-stamps there): ServerPlan.IsStale reads this, and a plan the memo never admits would otherwise carry 0 and
				// read as infinitely stale, so every use of it would compile it again. Every batch plan is one - ServerBatch
				// comes straight here - and so is every plan of a session with the plan cache off (ServerSession.AddCachedPlan
				// names the four ways). Re-measured 2026-12-07 with this line taken out: the engine still starts and the suite
				// still passes, so the only thing that reports this line going missing is
				// HeldPlanStalenessTest.TestAnUnadmittedPlanIsNotRecompiledWithoutACatalogChange.
				plan.PlanCacheTimeStamp = Catalog.PlanCacheTimeStamp;
				_plans.Add(plan);
				return plan;
			}
			catch
			{
				plan.Dispose();
				throw;
			}
		}

		/// <summary>Compiles the given plan's statement afresh and swaps the new compilation in for the one the plan holds.</summary>
		/// <remarks>
		/// <para>
		/// For a plan whose statement changes the catalog, which is good for one execution (ServerStatementPlan.Execute says
		/// why). The new pair is compiled first and swapped in only once it has compiled without errors, so a compilation
		/// error executes nothing and leaves the plan as executable as it was. Compiling collects its errors rather than
		/// throwing them (Compiler.Compile), which is why the check is here and explicit; the error the caller is given is the
		/// one preparing the statement again would have given.
		/// </para>
		/// <para>
		/// The parameters are the ones this execution was given rather than any kept from prepare time, because Compile folds
		/// the process locals and the parameters into the compilation and these are what the execution will bind. The new
		/// program is given the plan's own ID: a remote client holds a PlanDescriptor carrying it, the debugger's program
		/// locator is built from it, and an expression plan names its plan catalog's table variable after it. Parser messages
		/// are not carried over and none can be lost: every parser message is an error (ParserMessages.HasErrors is a count),
		/// and a plan with errors never executes.
		/// </para>
		/// </remarks>
		internal void RecompileStatementPlan(ServerStatementPlan serverPlan, DataParams paramsValue)
		{
			Plan plan = new Plan(this);

			// The compilation to dispose on the way out: the new one until the swap goes through, the one the swap displaces
			// afterwards. Disposing is kept out of SwapCompilation, which only assigns, so that nothing between the assignment
			// and here can leave this block disposing the compilation the plan is now holding.
			Plan abandonedPlan = plan;
			try
			{
				Program program = new Program(this, serverPlan.ID);
				program.ShouldPushLocals = true;
				program.IsCached = serverPlan.Program.IsCached;

				// NOTE: this binds the execution's context and not the prepare's - the process locals, the session's current
				// library, an open application transaction - which is what compiling the statement now means. So a session that
				// calls System.SetLibrary between two executions of a held create plan builds into the library it has now.
				// NOTE: compiling writes into the statement it compiles at two sites - a metadata tag the compiler computes and
				// an indexer expression's resolved by-clause - and each one found writes back a value the next compilation computes
				// the same way, so compiling one statement twice yields the same program (measured for metadata tags on 2026-11-25).
				// A class type's inherited conveyor was a third until bug-create-type-like-copies-a-stale-picture-of-the-type-it-copies:
				// Compiler.CompileCreateScalarTypeStatement now writes none of the definitions it builds into the statement, and the
				// metadata tag above - the object identifier Plan.GetObjectID takes out of a create statement's own metadata - is
				// all it still changes there. A compiler change that wrote something a recompilation read differently would make a
				// re-executed plan diverge in silence; the answer then is to compile from a copy of the statement, which needs a
				// deep clone of the D4 syntax tree, and there is none.
				Compile(plan, program, serverPlan.SourceStatement, paramsValue, false, serverPlan.SourceContext);
				plan.CheckCompiled();
				abandonedPlan = serverPlan.SwapCompilation(plan, program);

				// Re-stamped so the plan cache's staleness check stays truthful for what the plan now holds: this compilation
				// is against the catalog as it is now, whatever has bumped the timestamp since the plan was first compiled.
				serverPlan.PlanCacheTimeStamp = Catalog.PlanCacheTimeStamp;
			}
			finally
			{
				if (abandonedPlan != null)
					abandonedPlan.Dispose();
			}
		}

		/// <summary>Compiles the given query plan's expression afresh and swaps the new compilation in for the one the plan holds, where the two describe the same result.</summary>
		/// <remarks>
		/// <para>
		/// For a plan the caller is holding whose compilation is stale (ServerExpressionPlan.RecompileIfStale says what goes
		/// wrong without this). Built to the same shape as RecompileStatementPlan above, and its remarks' two notes apply here
		/// unchanged: compiling writes into the statement it compiles at the two sites named there, each of them converging, and the
		/// recompilation binds the execution's context rather than the prepare's. The difference is the equivalence gate: a
		/// query plan has published the shape of its result, so the new compilation is checked against the old one and refused
		/// where they disagree (ServerExpressionPlan.CheckRecompilationPublishesTheSameResult, error 106214), leaving the plan
		/// exactly as it was.
		/// </para>
		/// <para>
		/// Where the compilation itself fails - the expression names an object that has been dropped, say - the compiler's own
		/// error is what the caller gets, which is what preparing the expression again would have given, and nothing is swapped
		/// in, so the plan is left as executable as it was.
		/// </para>
		/// </remarks>
		internal void RecompileExpressionPlan(ServerExpressionPlan serverPlan, DataParams paramsValue)
		{
			Plan plan = new Plan(this);

			// The compilation to dispose on the way out: the new one until the swap goes through, the one the swap displaces
			// afterwards. As in RecompileStatementPlan, disposal is kept out of the swap itself.
			Plan abandonedPlan = plan;
			try
			{
				Program program = new Program(this, serverPlan.ID);
				program.ShouldPushLocals = true;
				program.IsCached = serverPlan.Program.IsCached;

				Compile(plan, program, serverPlan.SourceStatement, paramsValue, true, serverPlan.SourceContext);
				plan.CheckCompiled();
				abandonedPlan = serverPlan.CheckAndSwapCompilation(plan, program);

				// Re-stamped so one catalog change costs one recompilation and not one per use, as RecompileStatementPlan does.
				serverPlan.PlanCacheTimeStamp = Catalog.PlanCacheTimeStamp;
			}
			finally
			{
				if (abandonedPlan != null)
					abandonedPlan.Dispose();
			}
		}

		private void InternalUnprepare(ServerPlan plan)
		{
			BeginCall();
			try
			{
				_plans.Disown(plan);
				if (!ServerSession.ReleaseCachedPlan(this, plan))
					plan.Dispose();
				else
					plan.NotifyReleased();
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		private int GetContextHashCode(DataParams paramsValue)
		{
			StringBuilder contextName = new StringBuilder();
			for (int index = 0; index < ProcessLocals.Count; index++)
				contextName.Append(ProcessLocals[index].DataType.Name);
			if (paramsValue != null)
				for (int index = 0; index < paramsValue.Count; index++)
					contextName.Append(paramsValue[index].DataType.Name);
			return contextName.ToString().GetHashCode();
		}
		
		public IServerStatementPlan PrepareStatement(string statement, DataParams paramsValue)
		{
			return PrepareStatement(statement, paramsValue, null);
		}
		
		// PrepareStatement        
		public IServerStatementPlan PrepareStatement(string statement, DataParams paramsValue, DebugLocator locator)
		{
			BeginCall();
			try
			{
				int contextHashCode = GetContextHashCode(paramsValue);
				IServerStatementPlan plan = ServerSession.GetCachedPlan(this, statement, contextHashCode) as IServerStatementPlan;
				if (plan != null)
				{
					_plans.Add(plan);
					ServerPlan cachedPlan = (ServerPlan)plan;
					cachedPlan.SourceContext = new SourceContext(statement, locator);
					cachedPlan.Program.SetSourceContext(cachedPlan.SourceContext);
				}
				else
				{
					ParserMessages messages = new ParserMessages();
					Statement localStatement = ParseStatement(statement, messages);
					plan = (IServerStatementPlan)CompileStatement(localStatement, messages, paramsValue, new SourceContext(statement, locator));
					if (!plan.Messages.HasErrors)
						ServerSession.AddCachedPlan(this, statement, contextHashCode, (ServerPlan)plan);
				}
				return plan;
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		// UnprepareStatement
		public void UnprepareStatement(IServerStatementPlan plan)
		{
			InternalUnprepare((ServerPlan)plan);
		}
        
		// Execute
		public void Execute(string statement, DataParams paramsValue)
		{
			IServerStatementPlan statementPlan = PrepareStatement(statement, paramsValue);
			try
			{
				statementPlan.Execute(paramsValue);
			}
			finally
			{
				UnprepareStatement(statementPlan);
			}
		}
		
		private Schema.IDataType CopyDataType(Plan plan, PlanNode code, Schema.DerivedTableVar tableVar)
		{
			#if TIMING
			System.Diagnostics.Debug.WriteLine(String.Format("{0} -- ServerProcess.CopyDataType", DateTime.Now.ToString("hh:mm:ss.ffff")));
			#endif
			if (code.DataType is Schema.CursorType)
			{
				TableNode sourceNode = (TableNode)code.Nodes[0];	
				Schema.TableVar sourceTableVar = sourceNode.TableVar;

				AdornExpression adornExpression = new AdornExpression();
				adornExpression.MetaData = new MetaData();
				adornExpression.MetaData.Tags.Add(new Tag("DAE.IsChangeRemotable", (sourceTableVar.IsChangeRemotable || !sourceTableVar.ShouldChange).ToString()));
				adornExpression.MetaData.Tags.Add(new Tag("DAE.IsDefaultRemotable", (sourceTableVar.IsDefaultRemotable || !sourceTableVar.ShouldDefault).ToString()));
				adornExpression.MetaData.Tags.Add(new Tag("DAE.IsValidateRemotable", (sourceTableVar.IsValidateRemotable || !sourceTableVar.ShouldValidate).ToString()));

				if (sourceNode.Order != null)
				{
					if (!sourceTableVar.Orders.Contains(sourceNode.Order))
						sourceTableVar.Orders.Add(sourceNode.Order);
					adornExpression.MetaData.Tags.Add(new Tag("DAE.DefaultOrder", sourceNode.Order.Name));
				}
				
				foreach (Schema.TableVarColumn column in sourceNode.TableVar.Columns)
				{
					if (!((column.IsDefaultRemotable || !column.ShouldDefault) && (column.IsValidateRemotable || !column.ShouldValidate) && (column.IsChangeRemotable || !column.ShouldChange)))
					{
						AdornColumnExpression columnExpression = new AdornColumnExpression();
						columnExpression.ColumnName = Schema.Object.EnsureRooted(column.Name);
						columnExpression.MetaData = new MetaData();
						columnExpression.MetaData.Tags.AddOrUpdate("DAE.IsChangeRemotable", (column.IsChangeRemotable || !column.ShouldChange).ToString());
						columnExpression.MetaData.Tags.AddOrUpdate("DAE.IsDefaultRemotable", (column.IsDefaultRemotable || !column.ShouldDefault).ToString());
						columnExpression.MetaData.Tags.AddOrUpdate("DAE.IsValidateRemotable", (column.IsValidateRemotable || !column.ShouldValidate).ToString());
						adornExpression.Expressions.Add(columnExpression);
					}
				}
				
				PlanNode viewNode = sourceNode;
				while (viewNode is BaseOrderNode)
					viewNode = viewNode.Nodes[0];
					
				viewNode = Compiler.EmitAdornNode(plan, viewNode, adornExpression);

				tableVar.CopyTableVar(plan, (TableNode)viewNode);
				tableVar.CopyReferences(plan, (TableNode)viewNode);
				tableVar.InheritMetaData(((TableNode)viewNode).TableVar.MetaData);
				#if USEORIGINALEXPRESSION
				ATableVar.OriginalExpression = (Expression)viewNode.EmitStatement(EmitMode.ForRemote);
				#else
				tableVar.InvocationExpression = (Expression)viewNode.EmitStatement(EmitMode.ForRemote);
				#endif
				
				// Gather AT dependencies
				// Each AT object will be emitted remotely as the underlying object, so report the dependency so that the catalog emission happens in the correct order.
				Schema.Objects aTObjects = new Schema.Objects();
				if (tableVar.HasDependencies())
					for (int index = 0; index < tableVar.Dependencies.Count; index++)
					{
						Schema.Object objectValue = tableVar.Dependencies.ResolveObject(CatalogDeviceSession, index);
						if ((objectValue != null) && objectValue.IsATObject && ((objectValue is Schema.TableVar) || (objectValue is Schema.Operator)))
							aTObjects.Add(objectValue);
					}

				foreach (Schema.Object aTObject in aTObjects)
				{
					Schema.TableVar aTTableVar = aTObject as Schema.TableVar;
					if (aTTableVar != null)
					{
						Schema.TableVar localTableVar = (Schema.TableVar)plan.Catalog[plan.Catalog.IndexOfName(aTTableVar.SourceTableName)];
						tableVar.Dependencies.Ensure(localTableVar);
						continue;
					}

					Schema.Operator aTOperator = aTObject as Schema.Operator;
					if (aTOperator != null)
					{
						tableVar.Dependencies.Ensure(ServerSession.Server.ATDevice.ResolveSourceOperator(plan, aTOperator));
					}
				}
				
				plan.PlanCatalog.IncludeDependencies(CatalogDeviceSession, plan.Catalog, tableVar, EmitMode.ForRemote);
				plan.PlanCatalog.Remove(tableVar);
				plan.PlanCatalog.Add(tableVar);
				return tableVar.DataType;
			}
			else
			{
				plan.PlanCatalog.IncludeDependencies(CatalogDeviceSession, plan.Catalog, tableVar, EmitMode.ForRemote);
				plan.PlanCatalog.SafeRemove(tableVar);
				plan.PlanCatalog.IncludeDependencies(CatalogDeviceSession, plan.Catalog, code.DataType, EmitMode.ForRemote);
				return code.DataType;
			}
		}

		internal ServerPlan CompileExpression(Statement expression, ParserMessages messages, DataParams paramsValue, SourceContext sourceContext)
		{
			ServerPlan plan = new ServerExpressionPlan(this);
			try
			{
				if (messages != null)
					plan.Plan.Messages.AddRange(messages);
				Compile(plan.Plan, plan.Program, expression, paramsValue, true, sourceContext);
				plan.SourceStatement = expression;
				plan.SourceContext = sourceContext;
				// Stamped at compilation and not only on admission to the shared plan memo (PlanCache.Add, which deliberately
				// re-stamps there): ServerPlan.IsStale reads this, and a plan the memo never admits would otherwise carry 0 and
				// read as infinitely stale, so every use of it would compile it again. Every batch plan is one - ServerBatch
				// comes straight here - and so is every plan of a session with the plan cache off (ServerSession.AddCachedPlan
				// names the four ways). Re-measured 2026-12-07 with this line taken out: the engine still starts and the suite
				// still passes, so the only thing that reports this line going missing is
				// HeldPlanStalenessTest.TestAnUnadmittedPlanIsNotRecompiledWithoutACatalogChange.
				plan.PlanCacheTimeStamp = Catalog.PlanCacheTimeStamp;
				_plans.Add(plan);
				return plan;
			}
			catch
			{
				plan.Dispose();
				throw;
			}
		}
		
		public IServerExpressionPlan PrepareExpression(string expression, DataParams paramsValue)
		{
			return PrepareExpression(expression, paramsValue, null);
		}
		
		// PrepareExpression
		public IServerExpressionPlan PrepareExpression(string expression, DataParams paramsValue, DebugLocator locator)
		{
			BeginCall();
			try
			{
				int contextHashCode = GetContextHashCode(paramsValue);
				IServerExpressionPlan plan = ServerSession.GetCachedPlan(this, expression, contextHashCode) as IServerExpressionPlan;
				if (plan != null)
				{
					_plans.Add(plan);
					ServerPlan cachedPlan = (ServerPlan)plan;
					cachedPlan.SourceContext = new SourceContext(expression, locator);
					cachedPlan.Program.SetSourceContext(cachedPlan.SourceContext);
				}
				else
				{
					ParserMessages messages = new ParserMessages();
					plan = (IServerExpressionPlan)CompileExpression(ParseExpression(expression), messages, paramsValue, new SourceContext(expression, locator));
					if (!plan.Messages.HasErrors)
						ServerSession.AddCachedPlan(this, expression, contextHashCode, (ServerPlan)plan);
				}
				return plan;
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		// UnprepareExpression
		public void UnprepareExpression(IServerExpressionPlan plan)
		{
			InternalUnprepare((ServerPlan)plan);
		}
		
		// Evaluate
		public IDataValue Evaluate(string expression, DataParams paramsValue)
		{
			IServerExpressionPlan plan = PrepareExpression(expression, paramsValue);
			try
			{
				return plan.Evaluate(paramsValue);
			}
			finally
			{
				UnprepareExpression(plan);
			}
		}
		
		// OpenCursor
		public IServerCursor OpenCursor(string expression, DataParams paramsValue)
		{
			IServerExpressionPlan plan = PrepareExpression(expression, paramsValue);
			try
			{
				return plan.Open(paramsValue);
			}
			catch
			{
				UnprepareExpression(plan);
				throw;
			}
		}
		
		// CloseCursor
		public void CloseCursor(IServerCursor cursor)
		{
			IServerExpressionPlan plan = cursor.Plan;
			try
			{
				plan.Close(cursor);
			}
			finally
			{
				UnprepareExpression(plan);
			}
		}
		
		public IServerScript PrepareScript(string script)
		{
			return PrepareScript(script, null);
		}
        
		// PrepareScript
		public IServerScript PrepareScript(string script, DebugLocator locator)
		{
			BeginCall();
			try
			{
				ServerScript localScript = new ServerScript(this, script, locator);
				try
				{
					_scripts.Add(localScript);
					return localScript;
				}
				catch
				{
					localScript.Dispose();
					throw;
				}
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		// UnprepareScript
		public void UnprepareScript(IServerScript script)
		{
			BeginCall();
			try
			{
				((ServerScript)script).Dispose();
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
		
		// ExecuteScript
		public void ExecuteScript(string script)
		{
			IServerScript localScript = PrepareScript(script);
			try
			{
				localScript.Execute(null);
			}
			finally
			{
				UnprepareScript(localScript);
			}
		}

		// Transaction		
		private ServerTransactions _transactions = new ServerTransactions();
		public ServerTransactions Transactions { get { return _transactions; } }

		internal ServerTransaction CurrentTransaction { get { return _transactions.CurrentTransaction(); } }
		internal ServerTransaction RootTransaction { get { return _transactions.RootTransaction(); } }
		
		internal void AddInsertTableVarCheck(Schema.TableVar tableVar, IRow row)
		{
			_transactions.AddInsertTableVarCheck(tableVar, row);
		}
		
		internal void AddUpdateTableVarCheck(Schema.TableVar tableVar, IRow oldRow, IRow newRow, BitArray valueFlags)
		{
			_transactions.AddUpdateTableVarCheck(tableVar, oldRow, newRow, valueFlags);
		}
		
		internal void AddDeleteTableVarCheck(Schema.TableVar tableVar, IRow row)
		{
			_transactions.AddDeleteTableVarCheck(tableVar, row);
		}
		
		internal void RemoveDeferredConstraintChecks(Schema.TableVar tableVar)
		{
			if (_transactions != null)
				_transactions.RemoveDeferredConstraintChecks(tableVar);
		}
		
		internal void RemoveDeferredHandlers(Schema.EventHandler handler)
		{
			if (_transactions != null)
				_transactions.RemoveDeferredHandlers(handler);
		}
		
		internal void RemoveCatalogConstraintCheck(Schema.CatalogConstraint constraint)
		{
			if (_transactions != null)
				_transactions.RemoveCatalogConstraintCheck(constraint);
		}
		
		// TransactionCount
		public int TransactionCount { get { return _transactions.Count; } }

		// InTransaction
		public bool InTransaction { get { return _transactions.Count > 0; } }

		/// <summary>Whether a transaction open on this process was begun explicitly - by BeginTransaction rather than by the engine for a statement - counting an implicit transaction left open because the call that began it failed to end it.</summary>
		/// <remarks>
		/// Reads <see cref="ServerTransaction.ImplicitCallDepth"/>, which is 0 for exactly those two shapes, and not the nesting
		/// count: a statement several transactional calls deep still runs in the one implicit transaction the outermost call began,
		/// so a predicate built on the count - or on <see cref="InTransactionBeyondCurrentCall"/>, which compares the stamp against
		/// the current call depth - would read that as explicit. Public rather than internal because <c>LibraryUtility</c>, in the
		/// server assembly, asks it.
		/// </remarks>
		public bool InExplicitTransaction
		{
			get
			{
				for (int index = 0; index < _transactions.Count; index++)
					if (_transactions[index].ImplicitCallDepth == 0)
						return true;
				return false;
			}
		}

		internal void CheckInTransaction()
		{
			if (!InTransaction)
			{
				if (_transactionLossCause != null)
					ExceptionDispatchInfo.Throw(_transactionLossCause);
				throw new ServerException(ServerException.Codes.NoTransactionActive);
			}
		}

		/// <summary>Refuses to commit a transaction a device has lost its part of, whether or not its levels have been rolled back yet.</summary>
		/// <remarks>
		/// Committing one would keep the other participants' part of it, or nothing at all with no error: a back end may answer the
		/// commit of a transaction it has given up by quietly rolling it back, as PostgreSQL does.
		/// </remarks>
		private void CheckTransactionNotLost()
		{
			CheckInTransaction();
			if (RootTransaction.LossCause != null)
				ExceptionDispatchInfo.Throw(RootTransaction.LossCause);
		}

		/// <summary>Refuses work in a transaction that can only be rolled back: one whose commit has already failed part-way, or one a device has lost.</summary>
		/// <remarks>
		/// <para>
		/// A lost transaction is refused because the back end is no longer in it: SQL Server runs a statement sent then outside any
		/// transaction and keeps what it did, although the program is told that everything was rolled back. The refusal is the
		/// failure that lost the transaction. It stands until the program or the client has rolled the outermost level back itself,
		/// until a program that began the lost transaction begins another (see <see cref="InternalBeginTransaction"/>), or until the
		/// outermost call has ended. Beginning a transaction is not refused, only work in it.
		/// </para>
		/// <para>
		/// Asked at the seams where work reaches a participant - <c>Schema.DeviceSession</c>'s <c>Execute</c>, <c>InsertRow</c>,
		/// <c>UpdateRow</c> and <c>DeleteRow</c>, <c>ServerCatalogDeviceSession.AcquireCatalogStoreConnection</c> for a write,
		/// <see cref="RemoteConnect"/>, and <c>SQLDeviceSession.RequestConnection</c>, which SQL an application sends itself reaches
		/// without passing any of the others - rather than at the statement boundary. A statement is the wrong place for two measured
		/// reasons: <c>RollbackTransaction()</c> is itself an ordinary D4 operator invocation, so a blanket refusal there would
		/// refuse the one call that gets the session out (including the <c>while TransactionCount() &gt; 0 do
		/// RollbackTransaction();</c> idiom, whose plan root is a <c>while</c> and so cannot be recognised and exempted); and a
		/// script that swallows the failure in its own error handler has no statement boundary between that failure and the
		/// work after it.
		/// </para>
		/// <para>
		/// The third refusal reading <see cref="ServerTransaction.CommitBegun"/>, beside <see cref="InternalBeginTransaction"/>,
		/// which refuses a level on top of a half-committed one, and <see cref="InternalPrepareTransaction"/>, which refuses a
		/// retried commit of one. Because a nested begin is refused, the half-committed level is always the innermost one, so the
		/// current transaction is the one to ask about; once it has been rolled back the enclosing level is clean and work is
		/// allowed again.
		/// </para>
		/// <para>
		/// The rollback exemption is load-bearing rather than defensive: the catalog device's rollback writes the catalog store
		/// while the half-committed transaction is still the current one. <see cref="InternalRollbackTransaction"/> and
		/// <c>RollbackBegunParticipants</c> set <see cref="ServerTransaction.InRollback"/> for exactly those spans. The commit
		/// needs no such exemption, because <see cref="InternalCommitTransaction"/> records the half-commit only once it has
		/// failed - see the note there.
		/// </para>
		/// <para>
		/// Reads are refused along with writes, deliberately. A read of a half-committed level is consistent (measured: both
		/// devices answered the same count), so this is a choice about predictability - one rule covering everything that reaches
		/// a participant is simpler to hold than one that turns on a plan node being read-only, and the session's only useful next
		/// move is a rollback either way. The cost, recorded in docs/migration-notes.md, is that a client whose error handler reads
		/// something in order to log it must roll back first.
		/// </para>
		/// <para>
		/// <see cref="DeviceConnect"/> is deliberately not a seam, where <see cref="RemoteConnect"/> is, and the asymmetry is not an
		/// oversight: connecting a device session and catching it up to this process's depth does the back end no harm that the
		/// rollback does not undo - the new session holds every level this process does, so the rollback ends the half-committed one
		/// on it like any other participant - and the work that follows the connect is refused at the four methods below it. A
		/// connection to another Dataphor server is asked at the connect because the catch-up begins transactions on a *far server*,
		/// which this process cannot clean up if the link then fails (see <c>DiscardRemoteSession</c>).
		/// </para>
		/// </remarks>
		public void CheckTransactionAcceptsWork()
		{
			if (InTransaction)
			{
				if (CurrentTransaction.InRollback)
					return;
				if (CurrentTransaction.CommitBegun)
					throw new ServerException(ServerException.Codes.TransactionCanOnlyBeRolledBack);
				if (RootTransaction.LossCause != null)
					ExceptionDispatchInfo.Throw(RootTransaction.LossCause);
			}

			if (_callLossCause != null)
				ExceptionDispatchInfo.Throw(_callLossCause);
		}

		// UseDTC
		public bool UseDTC
		{
			get { return _processInfo.UseDTC; }
			set
			{
				lock (this)
				{
					// Checked before InTransaction: every D4 statement runs inside an implicit transaction,
					// so a D4 update of System.Processes would otherwise always report TransactionActive.
					if (value)
						throw new ServerException(ServerException.Codes.DTCNotSupported);

					if (InTransaction)
						throw new ServerException(ServerException.Codes.TransactionActive);

					_processInfo.UseDTC = value;
				}
			}
		}
		
		// UseImplicitTransactions
		public bool UseImplicitTransactions
		{
			get { return _processInfo.UseImplicitTransactions; }
			set { _processInfo.UseImplicitTransactions = value; }
		}

		// BeginTransaction
		public void BeginTransaction(IsolationLevel isolationLevel)
		{
			BeginCall();
			try
			{
				InternalBeginTransaction(isolationLevel);
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		// PrepareTransaction
		public void PrepareTransaction()
		{
			BeginCall();
			try
			{
				RunAsTransactionalCall(InternalPrepareTransaction);
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
        
		// CommitTransaction
		public void CommitTransaction()
		{
			BeginCall();
			try
			{
				RunAsTransactionalCall(InternalCommitTransaction);
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}

		/// <summary>Runs a prepare or a commit so that a device failure its deferred handlers and checks meet is acted on as it is inside a statement.</summary>
		/// <remarks>
		/// A program's own prepare or commit is inside a call already. One the client makes is not, and an <c>Execute</c> in a deferred
		/// handler was then the outermost call, which begins by forgetting a failure still pending: the commit reported success. A
		/// failure pending from before is forgotten here for the same reason as there. It left the client its levels, and if it lost
		/// them their transaction still says so (<see cref="ServerTransaction.LossCause"/>).
		/// </remarks>
		private void RunAsTransactionalCall(Action action)
		{
			if (_transactionalCallDepth > 0)
			{
				action();
				return;
			}

			StopError = false;
			_outermostCallHadTransaction = InTransaction;
			_transactionalCallDepth++;
			try
			{
				action();
			}
			finally
			{
				if (_callLossCause != null)
					RollbackLostLevels();
				_callLossCause = null;
				_transactionalCallDepth--;
			}
		}

		// RollbackTransaction        
		public void RollbackTransaction()
		{
			BeginCall();
			try
			{
				InternalRollbackTransaction();
			}
			catch (Exception E)
			{
				throw WrapException(E);
			}
			finally
			{
				EndCall();
			}
		}
    
		protected internal void InternalBeginTransaction(IsolationLevel isolationLevel)
		{
			// UseDTC can arrive true through ProcessInfo or a session's DefaultUseDTC without passing the
			// setter's check; raise before any transaction state changes so the process stays usable.
			if (UseDTC)
				throw new ServerException(ServerException.Codes.DTCNotSupported);

			// A level begun on top of a half-committed one would be begun on every device session, so the ones the failed commit
			// left shallow would stay one level behind the others at every depth above and a device session's level count
			// would no longer say which of this process's levels it holds - which is what HoldsEndingLevel reads, and what the
			// rollback of any of those levels then depends on. Beside the check above, before any transaction state changes.
			if (InTransaction && _transactions.CurrentTransaction().CommitBegun)
				throw new ServerException(ServerException.Codes.TransactionCanOnlyBeRolledBack);

			if (!InTransaction)
			{
				// Whatever transactions a stop error still pending was about, the program has ended them itself.
				StopError = false;

				// A program that lost a transaction of its own and begins another has started again. Not so inside a call that had
				// a transaction when it began: that one is still lost, whatever is begun after it - an implicit transaction for a
				// nested call, say - and the call has yet to report it.
				if ((_transactionalCallDepth == 0) || !_outermostCallHadTransaction)
				{
					_transactionLossCause = null;
					_callLossCause = null;
				}
			}

			ServerTransaction transaction = _transactions.BeginTransaction(this, isolationLevel);
			int deviceSessionsBegun = 0;
			try
			{
				// Begin a transaction on all device sessions. Nothing here speaks to a connection to another Dataphor server:
				// such a connection joins this level when a statement next uses that link, through EnlistRemoteSession, which is
				// what keeps a statement that has nothing to do with a link from paying three network round trips on it.
				foreach (Schema.DeviceSession deviceSession in DeviceSessions)
				{
					deviceSession.BeginTransaction(isolationLevel);
					deviceSessionsBegun++;
				}
			}
			catch
			{
				// The begin is all or nothing: the failing participant has begun nothing, so undo this level on those that began it.
				// NOTE: a device's WrapException sets StopError on a connection or transaction failure, which during a statement makes
				// EndTransactionalCall roll back every level. A begin called by the client that fails that way unwinds only its own level
				// here, and the outer levels stay open until the client rolls them back, refusing work and a commit meanwhile
				// (ServerTransaction.LossCause); rolling them back here too would be a separate decision.
				transaction.InRollback = true;
				try
				{
					RollbackBegunParticipants(deviceSessionsBegun);
				}
				finally
				{
					transaction.InRollback = false;
					_transactions.EndTransaction(false);
				}
				throw;
			}
		}

		/// <summary>Lets a connection to another server go, because a transaction operation on it failed and it is a participant in no transaction this process still has open.</summary>
		/// <remarks>
		/// The warning is shaped on <c>RemoteSessionImplementation.ReportFailedRemoteStop</c>, which is the existing warning
		/// for the neighbouring case, and a connection whose server has gone usually writes that one too, out of the disposal
		/// below: this one says the connection was released, that one says the far server could not be told. Both are per
		/// connection let go, so the volume is bounded by connections rather than by statements.
		/// </remarks>
		// NOTE: the reclaim is at RemoteConnect because that is the one call this process makes on a connection it is about to do
		// work on, and the one point at which the far server has provably done nothing yet at the level being begun. A failed
		// Execute or Evaluate is still not a reclaim point - that call may have been delivered and run. It used to sit at the
		// transaction begin, which spoke to every connection the process held whether the statement used it or not; since
		// debt-remote-session-lazy-enlistment a statement that does not use a link never speaks to its connection at all, so a
		// dead connection no longer fails such a statement by construction, and what is left for the reclaim is the narrower
		// case of a statement that does use the link. With UseImplicitTransactions on (the default) a connection stands at depth
		// 0 between statements, so that statement finds it there and lets it go.
		private void DiscardRemoteSession(RemoteSession session, Exception cause)
		{
			// Before the disposal so that the log reads in causal order: this warning, then whatever the disposal writes about
			// not reaching the far server. Nothing forces the order - the link survives the disposal, and the log is reached
			// through this process's own session rather than through the one being let go.
			ServerSession.Server.LogMessage
			(
				LogEntryType.Warning,
				String.Format
				(
					"The connection the server link \"{0}\" held to instance \"{1}\" on host \"{2}\" has been released by this server, because a transaction operation on it failed and it was a participant in no transaction this process still has open; this use of the link connects again. The error was: {3}",
					session.ServerLink.Name,
					session.ServerLink.InstanceName,
					session.ServerLink.HostName,
					cause.Message
				)
			);

			// Disowned first, so that the entry is out of the list however the disposal goes: a DisposableList drops an item
			// when the item raises Disposed, so a disposal that threw before raising it would leave the dead entry in place
			// to fail the next statement in the same way.
			RemoteSessions.Disown(session);
			try
			{
				session.Dispose();
			}
			catch (Exception exception)
			{
				// A guard rather than an expected path: RemoteSessionImplementation.Dispose logs a failed remote stop as a
				// warning rather than throwing, since engine-server-link-session-outlives-drop.
				ServerSession.Server.LogError(exception);
			}
		}

		/// <summary>
		/// Rolls back the level a failed InternalBeginTransaction began on its first device sessions: in reverse with the catalog
		/// device session last, as InternalRollbackTransaction orders it. Rollback errors are logged and not thrown, so that the
		/// begin's own error reaches the caller.
		/// </summary>
		/// <remarks>
		/// Device sessions only, because the begin itself is: a connection to another Dataphor server is enlisted by the
		/// statement that uses the link rather than by the begin, and an enlistment that fails part-way is left where it failed
		/// (see <see cref="RemoteConnect"/>).
		/// </remarks>
		// Deliberately not HoldsEndingLevel, and not to be "helpfully" converted to it: this undoes a *partial* begin, where
		// counting the device sessions that began the level is more precise than any level count - the ones after the failure
		// never began it and must not be rolled back. HoldsEndingLevel belongs to InternalRollbackTransaction, which ends a level
		// on the participants that hold it.
		private void RollbackBegunParticipants(int deviceSessionCount)
		{
			Schema.DeviceSession catalogDeviceSession = null;
			for (int index = deviceSessionCount - 1; index >= 0; index--)
			{
				Schema.DeviceSession deviceSession = DeviceSessions[index];
				if (deviceSession is CatalogDeviceSession)
					catalogDeviceSession = deviceSession;
				else
					RollbackBegunParticipant(deviceSession.RollbackTransaction);
			}

			if (catalogDeviceSession != null)
				RollbackBegunParticipant(catalogDeviceSession.RollbackTransaction);
		}

		private void RollbackBegunParticipant(Action rollback)
		{
			try
			{
				rollback();
			}
			catch (Exception exception)
			{
				ServerSession.Server.LogError(exception);
			}
		}
		
		protected internal void InternalPrepareTransaction()
		{
			CheckTransactionNotLost();

			ServerTransaction transaction = _transactions.CurrentTransaction();

			// Before the Prepared test, so that a retried commit is refused whether or not the prepare had completed. Committing
			// a half-committed level again would commit the *outer* level on the participants the first commit had already
			// brought down to it - a level the client never asked to commit and could no longer roll back.
			if (transaction.CommitBegun)
				throw new ServerException(ServerException.Codes.TransactionCanOnlyBeRolledBack);

			if (!transaction.Prepared)
			{
				// Only the connections that hold the level being prepared. A connection joins a level when a statement uses its
				// link, so one may hold fewer levels than this process by design, and no work was done on it at the levels it is
				// missing - there is nothing there for a prepare to say anything about. See the invariant on
				// RemoteSession.TransactionCount.
				foreach (RemoteSession remoteSession in RemoteSessions)
					if (HoldsEndingLevel(remoteSession))
						remoteSession.PrepareTransaction();
					
				foreach (Schema.DeviceSession deviceSession in DeviceSessions)
					deviceSession.PrepareTransaction();
					
				// NOTE: the deferred handlers and the deferred constraint validation below run after the participant loops, so a
				// handler or a constraint expression that uses a server link enlists that connection in the level being prepared -
				// after the prepare has passed it by. The commit then commits a level this process never prepared on it. Nothing is
				// lost, because a Dataphor server's own CommitTransaction prepares first; what is lost is the chance to learn of the
				// failure before any participant has committed. Pre-existing in kind - a handler that opened a *new* connection has
				// always done this - and lazy enlistment widens it to connections the process already held. Looping the prepare until
				// no participant appears would close it; not done here, because it makes the prepare's cost unbounded in the handlers'
				// own work for a window nothing in the suite has been seen to reach.

				// Create a new program to perform the deferred validation
				Program program = new Program(this);
				program.Start(null);
				try
				{
					// Invoke event handlers for work done during this transaction
					transaction.InvokeDeferredHandlers(program);

					// Validate Constraints which have been affected by work done during this transaction
					_transactions.ValidateDeferredConstraints(program);

					foreach (Schema.CatalogConstraint constraint in transaction.CatalogConstraints)
						constraint.Validate(program);
				}
				finally
				{
					program.Stop(null);
				}
				
				// Again, because what ran above can meet a loss and handle the error itself.
				CheckTransactionNotLost();
				transaction.Prepared = true;
			}
		}
		
		protected internal void InternalCommitTransaction()
		{
			CheckInTransaction();

			// Prepare Commit Phase
			InternalPrepareTransaction();

			// Held in a local because the clean-up below removes the transaction object from the stack, and because the record
			// must land on this level whatever happens: a clean-up that throws after the level is gone must not mark the
			// enclosing one, which the commit did reach the end of.
			ServerTransaction transaction = _transactions.CurrentTransaction();
			try
			{
				// Commit
				// Guarded as the prepare above is: a connection that does not hold this level had no work done on it here.
				// NOTE: every remote session commits before any device session, and that order is load-bearing: it is what makes
				// a commit on a connection whose server has gone fail (at the remote prepare above, in fact) before anything
				// local has committed. Do not reorder these two loops.
				foreach (RemoteSession remoteSession in RemoteSessions)
					if (HoldsEndingLevel(remoteSession))
						remoteSession.CommitTransaction();

				Schema.DeviceSession catalogDeviceSession = null;
				foreach (Schema.DeviceSession deviceSession in DeviceSessions)
				{
					if (deviceSession is CatalogDeviceSession)
						catalogDeviceSession = deviceSession;
					else
						deviceSession.CommitTransaction();
				}

				// Commit the catalog device session last. The catalog device session tracks devices
				// dropped during the session, and will defer the stop of those devices until after the
				// transaction has committed, allowing any active transactions in that device to commit.
				if (catalogDeviceSession != null)
					catalogDeviceSession.CommitTransaction();

				_transactions.EndTransaction(true);
			}
			catch
			{
				// The participants were asked one at a time and no protocol can undo one that has said yes, so this level may now
				// be half-committed; this is the record of that, and it is what the three refusals read. Never cleared - the path
				// that succeeds removes the transaction object - and after the prepare, because a commit that fails in prepare has
				// committed nothing and stays retryable.
				//
				// In the catch rather than before the loops, so that the commit's own work on the participants is not refused by
				// CheckTransactionAcceptsWork: EndTransaction(true) deletes the deferred constraint checks this level logged, which is a
				// cursor and a delete on a device, and a deferred device stop can write the catalog store. Nothing can observe the
				// record any earlier - the refusals that read it are reached only from outside a commit - so this costs nothing and
				// saves the commit an exemption of its own, which the rollback needs (see ServerTransaction.InRollback).
				transaction.CommitBegun = true;
				throw;
			}
		}

		/// <summary>Whether a participant holding the given number of transaction levels still holds the level a rollback is now ending.</summary>
		/// <remarks>
		/// <para>
		/// The same question <c>ServerCatalogDeviceSession.StoreHasEndingLevel</c> asks of the catalog store's connection, and
		/// asked for the same reason. A commit that failed part-way left the participants it had already committed one level
		/// shallower than this process - <see cref="RemoteSession.CommitTransaction"/> counts the level down whatever the far
		/// server did, deliberately (see its remarks), and <c>Schema.DeviceSession.CommitTransaction</c> removes the level as
		/// soon as the device's own commit has returned - and on those the innermost open level is the *outer* transaction, one
		/// this session has not finished with and may still commit. Ending that level discarded the outer transaction's work on
		/// them, silently, while the local half of the same transaction stayed live and committable.
		/// </para>
		/// <para>
		/// Equality rather than a lower bound because a participant can never be deeper than this process: the only code that
		/// begins a level on one is this process - the three callers of <see cref="InternalBeginTransaction"/>, the catch-up in
		/// <see cref="DeviceConnect"/> and <c>EnlistRemoteSession</c> - and both kinds count the level down in a finally on every
		/// path, failures included. A participant *shallower* than this process means different things on the two arms. On a
		/// connection to another Dataphor server it is ordinary: a connection joins a level only when a statement uses its link,
		/// so its open levels are a prefix of this process's level stack and equality is exactly "holds the level being ended"
		/// (see the invariant on <see cref="RemoteSession.TransactionCount"/>). On a device session, which is enlisted in every
		/// level, it still means a commit that failed part-way. Either way skipping the shallower participants restores the
		/// depths rather than deferring the question, since the rollback pops this process to the depth they are already at.
		/// Asserted rather than assumed, as <c>ServerCatalogDeviceSession.CheckStoreTransactionLevels</c> asserts it one layer down.
		/// </para>
		/// <para>
		/// One body, asked at every site that ends a level, so that a loop added later asks this question instead of re-deriving
		/// it from a raw count: the device loops used to ask only whether the participant was in a transaction at all, which
		/// after a partial commit is true of a committed participant for the level *outside* the one being ended.
		/// </para>
		/// <para>
		/// <c>debt-remote-session-lazy-enlistment</c> has landed, and the two questions this used to leave open are settled. A
		/// connection's open levels are a contiguous prefix of this process's level stack, so comparing counts still answers
		/// which level it holds and needs no record of which transaction each remote level was begun for. And
		/// <see cref="CheckTransactionAcceptsWork"/> stays unconditional at <see cref="RemoteConnect"/>: a connection that holds fewer
		/// levels would otherwise be caught up *into* a level that can only be rolled back, and one that holds the level is doing
		/// work on a half-committed level, which is refused on every participant, reads included.
		/// </para>
		/// </remarks>
		private bool HoldsEndingLevel(int participantLevels, string participantKind, string participantName)
		{
			// The pieces of the message rather than the message: AssertFail formats only when the assertion fails, and this runs
			// once per participant per level ended.
			Error.AssertFail
			(
				participantLevels <= _transactions.Count,
				"The {0} for \"{1}\" has {2} transaction level(s) open where this process has {3}.",
				participantKind,
				participantName,
				participantLevels,
				_transactions.Count
			);
			return participantLevels == _transactions.Count;
		}

		private bool HoldsEndingLevel(RemoteSession remoteSession)
		{
			return HoldsEndingLevel(remoteSession.TransactionCount, "connection", remoteSession.ServerLink.Name);
		}

		private bool HoldsEndingLevel(Schema.DeviceSession deviceSession)
		{
			return HoldsEndingLevel(deviceSession.Transactions.Count, "device session", deviceSession.Device.Name);
		}

		protected internal void InternalRollbackTransaction()
		{
			CheckInTransaction();
			try
			{
				_transactions.CurrentTransaction().InRollback = true;
				try
				{
					CleanupErrors errors = new CleanupErrors();
					
					foreach (RemoteSession remoteSession in RemoteSessions)
					{
						try
						{
							if (HoldsEndingLevel(remoteSession))
								remoteSession.RollbackTransaction();
						}
						catch (Exception E)
						{
							errors.Add(E);
							ServerSession.Server.LogError(E);
						}
					}
					
					Schema.DeviceSession catalogDeviceSession = null;
					List<Schema.DeviceSession> rolledBackDeviceSessions = new List<Schema.DeviceSession>();
					foreach (Schema.DeviceSession deviceSession in DeviceSessions)
					{
						try
						{
							if (deviceSession is CatalogDeviceSession)
								catalogDeviceSession = deviceSession;
							else
								if (HoldsEndingLevel(deviceSession))
								{
									// Before the call, so that a session whose rollback fails is still told the definition has
									// been put back: the catalog undo below happens whatever this one did.
									rolledBackDeviceSessions.Add(deviceSession);
									deviceSession.RollbackTransaction();
								}
						}
						catch (Exception E)
						{
							errors.Add(E);
							this.ServerSession.Server.LogError(E);
						}
					}
					
					try
					{
						// Catalog device session transaction must be rolled back last
						// Well, it's not really correct to roll it back last, or first, or in any particular order,
						// but I don't have another option unless I start managing all transaction logging for
						// all devices, so rolling it back last seems like the best option (even at that I have
						// to ignore errors that occur during the rollback - see CatalogDeviceSession.InternalRollbackTransaction).
						if ((catalogDeviceSession != null) && HoldsEndingLevel(catalogDeviceSession))
							catalogDeviceSession.RollbackTransaction();
					}
					catch (Exception E)
					{
						errors.Add(E);
						this.ServerSession.Server.LogError(E);
					}

					// Only now is the definition of everything the level altered back as it was, so this is where a device
					// that derives state from it brings that state back into step (see Schema.DeviceSession.AfterCatalogRollback).
					// Called whether or not the catalog device session held the level: a device that finds its state already
					// matching the definition has nothing to do. A session no longer in DeviceSessions was disposed by the catalog's
					// undo, which stops a device the level created: that device is gone, and has no state to bring into step.
					foreach (Schema.DeviceSession deviceSession in rolledBackDeviceSessions)
					{
						try
						{
							if (DeviceSessions.Contains(deviceSession))
								deviceSession.AfterCatalogRollback();
						}
						catch (Exception E)
						{
							errors.Add(E);
							this.ServerSession.Server.LogError(E);
						}
					}

					errors.ThrowIfAny();
				}
				finally
				{
					_transactions.CurrentTransaction().InRollback = false;
				}
			}
			finally
			{
				_transactions.EndTransaction(false);
			}
		}
		
		// Application Transactions
		private Guid _applicationTransactionID = Guid.Empty;
		public Guid ApplicationTransactionID { get { return _applicationTransactionID; } }
		
		private bool _isInsert;
		/// <summary>Indicates whether this process is an insert participant in an application transaction.</summary>
		public bool IsInsert 
		{ 
			get { return _isInsert; } 
			set { _isInsert = value; }
		}
		
		private bool _isOpeningInsertCursor;
		/// <summary>Indicates whether this process is currently opening an insert cursor.</summary>
		/// <remarks>
		/// This flag is used to implement an optimization to the insert process to prevent the actual
		/// opening of cursors unnecessarily. This flag is used by the devices involved in an expression
		/// to determine whether or not to issue the cursor open, or simply return an empty cursor.
		/// The optimization is valid because the insert cursor expression always has a contradictory
		/// restriction appended. In theory, the optimizers for the target systems should recognize the
		/// contradiction and the insert cursor open should not take any time, but in reality, it
		/// does take time with some complex cursors, and there is also the unnecessary network or RPC hit
		/// for extra-process devices.
		/// </remarks>
		public bool IsOpeningInsertCursor
		{
			get { return _isOpeningInsertCursor; }
			set { _isOpeningInsertCursor = value; }
		}
		
		// AddingTableVar
		private int _addingTableVar;
		/// <summary>Indicates whether the current process is adding an A/T table map.</summary>
		/// <remarks>This is used to prevent the resolution process from attempting to add a table map for the table variable being created before the table map is done.</remarks>
		public bool InAddingTableVar { get { return _addingTableVar > 0; } }
		
		public void PushAddingTableVar()
		{
			_addingTableVar++;
		}
		
		public void PopAddingTableVar()
		{
			_addingTableVar--;
		}
		
		public ApplicationTransaction GetApplicationTransaction()
		{
			return ApplicationTransactionUtility.GetTransaction(this, _applicationTransactionID);
		}
		
		// BeginApplicationTransaction
		public Guid BeginApplicationTransaction(bool shouldJoin, bool isInsert)
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				Guid aTID = ApplicationTransactionUtility.BeginApplicationTransaction(this);
				
				if (shouldJoin)
					JoinApplicationTransaction(aTID, isInsert);

				return aTID;
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}
		
		// PrepareApplicationTransaction
		public void PrepareApplicationTransaction(Guid iD)
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				ApplicationTransactionUtility.PrepareApplicationTransaction(this, iD);
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}
		
		// CommitApplicationTransaction
		public void CommitApplicationTransaction(Guid iD)
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				ApplicationTransactionUtility.CommitApplicationTransaction(this, iD);
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}
		
		// RollbackApplicationTransaction
		public void RollbackApplicationTransaction(Guid iD)
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				ApplicationTransactionUtility.RollbackApplicationTransaction(this, iD);
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}

		public void JoinApplicationTransaction(Guid iD, bool isInsert)
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				ApplicationTransactionUtility.JoinApplicationTransaction(this, iD);
				_applicationTransactionID = iD;
				_isInsert = isInsert;
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}
		
		/// <summary>Leaves the application transaction the process has joined. Raises ApplicationTransactionException 125111, and stays joined, when that would discard work: see ApplicationTransactionUtility.CheckCanLeaveApplicationTransaction.</summary>
		public void LeaveApplicationTransaction()
		{
			// The check runs before this call's own transactional call begins, so that the implicit transaction the enclosing statement began (or none, for a call from a client) is the one it may ignore
			BeginCall();
			try
			{
				try
				{
					ApplicationTransactionUtility.CheckCanLeaveApplicationTransaction(this);
				}
				catch (Exception E)
				{
					throw WrapException(E);
				}
				InternalLeaveApplicationTransaction();
			}
			finally
			{
				EndCall();
			}
		}
		
		/// <summary>Leaves the application transaction without the check LeaveApplicationTransaction makes, rolling back the process's transactions on the application transaction's device session. For the engine's own leaves: disposing the process, ending the application transaction, and the temporary join that prepares it.</summary>
		internal void InternalLeaveApplicationTransaction()
		{
			Exception exception = null;
			int nestingLevel = BeginTransactionalCall();
			try
			{
				try
				{
					ApplicationTransactionUtility.LeaveApplicationTransaction(this);
				}
				finally
				{
					_applicationTransactionID = Guid.Empty;
					_isInsert = false;
				}
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				EndTransactionalCall(nestingLevel, exception);
			}
		}

		// HandlerDepth
		protected int _handlerDepth;
		/// <summary>Indicates whether the process has entered an event handler.</summary>
		public bool InHandler { get { return _handlerDepth > 0; } }
		
		public void PushHandler()
		{
			lock (this)
			{
				_handlerDepth++;
			}
		}
		
		public void PopHandler()
		{
			lock (this)
			{
				_handlerDepth--;
			}
		}
        
		protected int _timeStampCount = 0;
		/// <summary>Indicates whether time stamps should be affected by alter and drop table variable and operator statements.</summary>
		public bool ShouldAffectTimeStamp { get { return _timeStampCount == 0; } }
		
		public void EnterTimeStampSafeContext()
		{
			_timeStampCount++;
		}
		
		public void ExitTimeStampSafeContext()
		{
			_timeStampCount--;
		}
		
		private Programs _executingPrograms;
		internal Programs ExecutingPrograms { get { return _executingPrograms; } }
		
		internal Program ExecutingProgram
		{
			get
			{
				if (_executingPrograms.Count == 0)
					throw new ServerException(ServerException.Codes.NoExecutingProgram);
				return _executingPrograms[_executingPrograms.Count - 1];
			}
		}
		
		// Locked against TryGetStackLimits, which reads the top of this list from another thread.
		internal void PushExecutingProgram(Program program)
		{
			lock (_executingPrograms)
			{
				_executingPrograms.Add(program);
			}
		}

		internal void PopExecutingProgram(Program program)
		{
			lock (_executingPrograms)
			{
				if (ExecutingProgram.ID != program.ID)
					throw new ServerException(ServerException.Codes.ProgramNotExecuting, program.ID.ToString());
				_executingPrograms.RemoveAt(_executingPrograms.Count - 1);
			}
		}

		/// <summary>
		/// MaxStackDepth and MaxCallDepth as another thread reads them (the catalog device's System.Processes), while this
		/// process's own thread pushes and pops executing programs and its Dispose, or its session's, clears the fields read
		/// here. False if the process or its session is being disposed.
		/// </summary>
		internal bool TryGetStackLimits(out int maxStackDepth, out int maxCallDepth)
		{
			maxStackDepth = 0;
			maxCallDepth = 0;
			Programs programs = _executingPrograms;
			ServerSession session = _serverSession;
			SessionInfo sessionInfo = session == null ? null : session.SessionInfo;
			if ((programs == null) || (sessionInfo == null))
				return false;

			lock (programs)
			{
				if (programs.Count == 0)
				{
					maxStackDepth = sessionInfo.DefaultMaxStackDepth;
					maxCallDepth = sessionInfo.DefaultMaxCallDepth;
				}
				else
				{
					Program program = programs[programs.Count - 1];
					maxStackDepth = program.Stack.MaxStackDepth;
					maxCallDepth = program.Stack.MaxCallDepth;
				}
			}
			return true;
		}
		
		// Execution
		private System.Threading.Thread _executingThread;
		public System.Threading.Thread ExecutingThread { get { return _executingThread; } }
		
		private int _executingThreadCount = 0;
		
		// SyncHandle is used to synchronize CLI calls to the process, ensuring that only one call originating in the CLI is allowed to run through the process at a time
		private object _syncHandle = new System.Object();
		public object SyncHandle { get { return _syncHandle; } }

		// ExecutionSyncHandle is used to synchronize server-level execution management services involving the executing thread of the process
		private object _executionSyncHandle = new System.Object();
		public object ExecutionSyncHandle { get { return _executionSyncHandle; } }
		
		// StopError is used to indicate that a system level stop error has occurred on the process, and all transactions should be rolled back
		private bool _stopError = false;
		public bool StopError 
		{ 
			get { return _stopError; } 
			set 
			{ 
				if (value)
					_stopErrorCallDepth = _transactionalCallDepth;
				_stopError = value; 
				if (!value)
					_stopErrorCause = null;
			} 
		}

		// The depth of the transactional call that was running when StopError was last set, which is the one that acts on it. A call
		// an error handler makes before that one ends, and which meets no failure of its own, must not: it would roll every level
		// back in the middle of the program around it, or of the engine's own work, since logging and validating a deferred check
		// are nested calls too.
		private int _stopErrorCallDepth;

		// The device failure that set StopError; null while it is clear, and where it was set through the property
		private Exception _stopErrorCause;

		/// <summary>Sets <see cref="StopError"/> and keeps the failure behind it, for the process to report once the rollback has happened.</summary>
		/// <remarks>The first of several is kept: once a transaction is lost, what follows on that device is refused because of the loss.</remarks>
		internal void SetStopError(Exception cause)
		{
			StopError = true;
			if (_stopErrorCause == null)
				_stopErrorCause = cause;
			if (InTransaction && (RootTransaction.LossCause == null))
				RootTransaction.LossCause = cause;
		}

		// The device failure over which EndTransactionalCall rolled back every transaction of the process; null if it has not, or
		// if that is over with because another has been begun (see InternalBeginTransaction). Kept over calls that run with no
		// transaction, so that a client which ends the lost one some statements later is still told what became of it.
		private Exception _transactionLossCause;

		// The same failure for as long as the calls around the one that met it are running, which is how long it refuses their work.
		// The transaction that carried it (ServerTransaction.LossCause) went with the rollback.
		// NOTE: with implicit transactions off, a program can leave its transaction open, lose it in an Execute and end without an
		// error, and the client's next statement then runs with no transaction. That looks the same from here as a program that
		// ended its transaction on purpose, so nothing refuses it; the client is told at its commit, by _transactionLossCause.
		private Exception _callLossCause;

		// Whether the outermost transactional call had a transaction, its own implicit one or the client's, when it began
		private bool _outermostCallHadTransaction;
		
		private bool _isAborted = false;
		public bool IsAborted
		{
			get { return _isAborted; }
			set { lock (_executionSyncHandle) { _isAborted = value; } }
		}
		
		public void CheckAborted()
		{
			if (_isAborted)
				throw new ServerException(ServerException.Codes.ProcessAborted);
		}
		
		public bool IsRunning { get { return _executingThreadCount > 0; } }
		
		internal void BeginCall()
		{
			Monitor.Enter(_syncHandle);
			try
			{
				if ((_executingThreadCount == 0) && !ServerSession.User.IsAdminUser())
					ServerSession.Server.BeginProcessCall(this);
				Monitor.Enter(_executionSyncHandle);
				try
				{
					_executingThreadCount++;
					if (_executingThreadCount == 1)
					{
						_executingThread = System.Threading.Thread.CurrentThread;
						_isAborted = false;
						//FExecutingThread.ApartmentState = ApartmentState.STA; // This had no effect, the ADO thread lock is still occurring
						ThreadUtility.SetThreadName(_executingThread, String.Format("ServerProcess {0}", _processID.ToString()));
					}
				}
				finally
				{
					Monitor.Exit(_executionSyncHandle);
				}
			}
			catch
			{
				try
				{
					if (_executingThreadCount > 0)
					{
						Monitor.Enter(_executionSyncHandle);
						try
						{
							_executingThreadCount--;
							if (_executingThreadCount == 0)
							{
								ThreadUtility.SetThreadName(_executingThread, null);
								_executingThread = null;
							}
						}
						finally
						{
							Monitor.Exit(_executionSyncHandle);
						}
					}
				}
				finally
				{
					Monitor.Exit(_syncHandle);
				}
                throw;
            }
		}
		
		internal void EndCall()
		{
			try
			{
				if ((_executingThreadCount == 1) && !ServerSession.User.IsAdminUser())
					ServerSession.Server.EndProcessCall(this);
			}
			finally
			{
				try
				{
					Monitor.Enter(_executionSyncHandle);
					try
					{
						_executingThreadCount--;
						if (_executingThreadCount == 0)
						{
							ThreadUtility.SetThreadName(_executingThread, null);
							_executingThread = null;
						}
					}
					finally
					{
						Monitor.Exit(_executionSyncHandle);
					}
				}
				finally
				{
					Monitor.Exit(_syncHandle);
				}
			}
		}
		
		// The number of transactional calls (statements, expressions, cursor calls and process calls such as LeaveApplicationTransaction) running on the process
		private int _transactionalCallDepth;
		
		internal int BeginTransactionalCall()
		{
			BeginCall();
			try
			{
				// Only for the outermost call, here and below: a stop error or a loss met by a nested one is for the calls around it to
				// act on and report. Clearing it here at every depth let an error handler's next Execute hide both.
				if (_transactionalCallDepth == 0)
					StopError = false;
				int nestingLevel = _transactions.Count;
				if ((_transactions.Count == 0) && UseImplicitTransactions)
				{
					InternalBeginTransaction(DefaultIsolationLevel);
					_transactions.CurrentTransaction().ImplicitCallDepth = _transactionalCallDepth + 1;
				}
				if (_transactions.Count > 0)
					_transactions.CurrentTransaction().Prepared = false;
				if (_transactionalCallDepth == 0)
				{
					_outermostCallHadTransaction = _transactions.Count > 0;
					if (_outermostCallHadTransaction)
						_transactionLossCause = null;
				}
				_transactionalCallDepth++;
				return nestingLevel;
			}
			catch
			{
				EndCall();
				throw;
			}
		}
		
		/// <summary>Whether the transaction at the bottom of the stack is the implicit transaction the transactional call now ending began for itself.</summary>
		/// <remarks>
		/// <see cref="BeginTransactionalCall"/> stamps a transaction it begins implicitly with <c>_transactionalCallDepth + 1</c> and
		/// then increments the depth, and <see cref="EndTransactionalCall"/> decrements it only in its finally, so throughout that
		/// method the stamp of a transaction its own call began equals the current depth. The depth is never 0 there - a call that
		/// failed to begin never reaches the end - so a transaction begun explicitly, whose stamp is 0, can never answer this. And an
		/// implicit transaction is begun only when no transaction is open, so it is level 0 and its own call saw a nestingLevel of 0.
		/// </remarks>
		private bool EndingOwnImplicitTransaction(int nestingLevel)
		{
			return (nestingLevel == 0) && (_transactions.Count > 0) && (_transactions[0].ImplicitCallDepth == _transactionalCallDepth);
		}

		/// <summary>Rolls back each level above the given one, whatever the rollback of an inner one threw.</summary>
		/// <remarks>Stops early only if a rollback did not end its level, which would otherwise be tried for ever.</remarks>
		private CleanupErrors RollbackLevelsAbove(int nestingLevel)
		{
			CleanupErrors errors = new CleanupErrors();
			int lastCount = _transactions.Count + 1;
			while ((_transactions.Count > nestingLevel) && (_transactions.Count < lastCount))
			{
				lastCount = _transactions.Count;
				errors.Run(InternalRollbackTransaction);
			}
			return errors;
		}

		/// <summary>Rolls back every level after a loss. A failure is only logged, because the loss is what is reported.</summary>
		private void RollbackLostLevels()
		{
			CleanupErrors errors = RollbackLevelsAbove(0);
			if (errors.Exception != null)
				ServerSession.Server.LogError(errors.Exception);
		}

		internal void EndTransactionalCall(int nestingLevel, Exception exception)
		{
			try
			{
				// Whether this call has a transaction to answer for: one it began with, or one its program began and left open, which
				// is found lost just below
				bool answersForTransaction = _outermostCallHadTransaction;
				if (StopError && (_transactionalCallDepth <= _stopErrorCallDepth))
				{
					if (_transactions.Count > 0)
					{
						answersForTransaction = true;
						if (_transactionLossCause == null)
							_transactionLossCause = _stopErrorCause;
						if (_callLossCause == null)
							_callLossCause = _stopErrorCause;
					}

					RollbackLostLevels();

					// Acted on. After the rollbacks, because a device whose rollback fails can set it again.
					StopError = false;
				}

				// A level open now was begun by a program that had already lost the transaction it ran in, and could do no work.
				// nestingLevel counts levels that are gone, so it would pass for the client's own and be left open.
				if ((_transactionalCallDepth == 1) && (_callLossCause != null))
					RollbackLostLevels();

				// The error this call reports although its own work raised none. A program that handled the failure that lost its
				// transaction would otherwise be told that its work is stored.
				Exception callFailure = null;
				if ((exception == null) && (_transactionalCallDepth == 1) && answersForTransaction)
					callFailure = _transactionLossCause;
				
				// The flag is read at the end of the call, so the statement that switches implicit transactions off used to abandon
				// the transaction it had itself begun: it stayed open with nobody to commit it, and every later write on the
				// process was rolled back when the process was disposed. A call ends the transaction it began, whatever the flag
				// now says.
				// NOTE: the loop commits every level above nestingLevel, so a compound statement that both switches the flag off
				// and opens a transaction of its own - begin SetUseImplicitTransactions(false); BeginTransaction(); end; - has both
				// levels committed rather than only the one it began implicitly. Level 0 cannot be ended without ending what is
				// stacked on it, and committing is what the flag-on path does with the same shape; leaving level 0 open instead is
				// the defect this guard fixes.
				if (UseImplicitTransactions || EndingOwnImplicitTransaction(nestingLevel))
				{
					while ((_transactions.Count > nestingLevel) && (exception == null) && (callFailure == null))
						try
						{
							InternalPrepareTransaction();
							InternalCommitTransaction();
						}
						catch (Exception localException)
						{
							callFailure = localException;
						}

					// After a failed commit or a lost transaction, that failure is the error this call reports, with a rollback's attached
					// to it rather than in its place.
					CleanupErrors rollbackErrors = RollbackLevelsAbove(nestingLevel);
					if (callFailure == null)
						rollbackErrors.ThrowIfAny();
					else if (rollbackErrors.Exception != null)
						ExceptionUtility.AttachCleanupFailure(callFailure, rollbackErrors.Exception);
				}

				if (callFailure != null)
					ExceptionDispatchInfo.Throw(callFailure);
			}
			catch (Exception E)
			{
				if (exception != null)
					// NOTE: accepted tradeoff - a rollback that fails after a failed call is reported as RollbackError, with the call's own
					// error as its inner exception, rather than as that error with the rollback's attached to it: the original stays
					// reachable, and the error code is what applications see and catch. Revisit only under a ticket that approves
					// changing the error code this failure raises.
					throw new ServerException(ServerException.Codes.RollbackError, exception, E.ToString());
				else
					throw;
			}
			finally
			{
				// Residual path: a call always ends the transaction it began, so one is still standing here only if a rollback above
				// failed without ending its level, which InternalRollbackTransaction does in a finally. Nobody will end what is left
				// on its own call's behalf again, so it becomes an ordinary open transaction, the session's to commit or roll back.
				if (EndingOwnImplicitTransaction(nestingLevel))
					_transactions[0].ImplicitCallDepth = 0;
				_transactionalCallDepth--;
				if (_transactionalCallDepth == 0)
					_callLossCause = null;
				EndCall();
			}
		}
		
		/// <summary>Whether a transaction is open on the process other than the implicit transaction of the transactional call now running (for a call from a client, no call is running, so any open transaction counts).</summary>
		internal bool InTransactionBeyondCurrentCall
		{
			get
			{
				for (int index = 0; index < _transactions.Count; index++)
				{
					int implicitCallDepth = _transactions[index].ImplicitCallDepth;
					if ((implicitCallDepth == 0) || (implicitCallDepth != _transactionalCallDepth))
						return true;
				}
				return false;
			}
		}
		
		private Exception WrapException(Exception exception)
		{
			return _serverSession.WrapException(exception);
		}
		
		// Debugging
		
		private Debugger _debuggedBy;
		public Debugger DebuggedBy { get { return _debuggedBy; } }
		
		internal void SetDebuggedBy(Debugger debuggedBy)
		{
			if ((_debuggedBy != null) && (debuggedBy != null))
				throw new ServerException(ServerException.Codes.DebuggerAlreadyAttached, _processID);
			_debuggedBy = debuggedBy;
		}
		
		private bool _breakNext;
		private int _breakOnProgramDepth;
		private int _breakOnCallDepth;
		
		internal void SetStepOver()
		{
			_breakOnProgramDepth = ExecutingPrograms.Count;
			_breakOnCallDepth = ExecutingProgram.Stack.CallDepth;
		}
		
		internal void SetStepInto()
		{
			_breakNext = true;
		}
		
		internal void ClearBreakInfo()
		{
			_breakNext = false;
			_breakOnProgramDepth = -1;
			_breakOnCallDepth = -1;
		}
		
		private bool InternalShouldBreak()
		{
			if (_breakNext)
				return true;
				
			if (ExecutingPrograms.Count < _breakOnProgramDepth)
			{
				_breakOnProgramDepth = ExecutingPrograms.Count;
				_breakOnCallDepth = ExecutingProgram.Stack.CallDepth;
			}
			
			if (ExecutingProgram.Stack.CallDepth < _breakOnCallDepth)
			{
				_breakOnCallDepth = ExecutingProgram.Stack.CallDepth;
			}
				
			if ((_breakOnProgramDepth == ExecutingPrograms.Count) && (_breakOnCallDepth == ExecutingProgram.Stack.CallDepth))
				return true;
				
			return false;
		}
		
		internal bool ShouldBreak()
		{
			if (InternalShouldBreak())
			{
				ClearBreakInfo();
				return true;
			}
			
			return false;
		}
		
		// Catalog
		public Schema.Catalog Catalog { get { return _serverSession.Server.Catalog; } }
		
		public Schema.DataTypes DataTypes { get { return _serverSession.Server.Catalog.DataTypes; } }

		// Loading
		private LoadingContexts _loadingContexts;
		
		public void PushLoadingContext(LoadingContext context)
		{
			if (_loadingContexts == null)
				_loadingContexts = new LoadingContexts();
				
			// Checked before anything is changed, because a context that is refused is never popped
			if (!context.IsLoadingContext)
			{
				LoadingContext currentLoadingContext = CurrentLoadingContext();
				if ((currentLoadingContext != null) && currentLoadingContext.IsLoadingContext && !currentLoadingContext.IsInternalContext)
					throw new Schema.SchemaException(Schema.SchemaException.Codes.InvalidLoadingContext, ErrorSeverity.System);
			}

			if (context.LibraryName != String.Empty)
			{
				context._currentLibrary = ServerSession.CurrentLibrary;
				ServerSession.CurrentLibrary = ServerSession.Server.Catalog.LoadedLibraries[context.LibraryName];
			}
			
			context._suppressWarnings = SuppressWarnings;
			SuppressWarnings = true;

			_loadingContexts.Add(context);
		}
		
		public void PopLoadingContext()
		{
			LoadingContext context = _loadingContexts[_loadingContexts.Count - 1];
			_loadingContexts.RemoveAt(_loadingContexts.Count - 1);
			if (context.LibraryName != String.Empty)
				ServerSession.CurrentLibrary = context._currentLibrary;
			SuppressWarnings = context._suppressWarnings;
		}
		
		/// <summary>Returns true if the Server-level loading flag is set, or this process is in a loading context</summary>
		public bool IsLoading()
		{
			return InLoadingContext();
		}
		
		/// <summary>Returns true if this process is in a loading context.</summary>
		public bool InLoadingContext()
		{
			return (_loadingContexts != null) && (_loadingContexts.Count > 0) && (_loadingContexts[_loadingContexts.Count - 1].IsLoadingContext);
		}
		
		public LoadingContext CurrentLoadingContext()
		{
			if ((_loadingContexts != null) && _loadingContexts.Count > 0)
				return _loadingContexts[_loadingContexts.Count - 1];
			return null;
		}

		// Global Context
		private System.Collections.Generic.Stack<ApplicationTransaction> _applicationTransactions = new System.Collections.Generic.Stack<ApplicationTransaction>();
		public void PushGlobalContext()
		{
			ApplicationTransaction transaction = null;
			if (ApplicationTransactionID != Guid.Empty)
			{
				transaction = GetApplicationTransaction();
				transaction.PushGlobalContext();
				_applicationTransactions.Push(transaction);
			}
		}

		public void PopGlobalContext()
		{
			if (_applicationTransactions.Count > 0)
			{
				ApplicationTransaction transaction = _applicationTransactions.Pop();
				transaction.PopGlobalContext();
				Monitor.Exit(transaction);
			}
		}

		private int _reconciliationDisabledCount = 0;
		public void DisableReconciliation()
		{
			_reconciliationDisabledCount++;
		}
		
		public void EnableReconciliation()
		{
			_reconciliationDisabledCount--;
		}
		
		public bool IsReconciliationEnabled()
		{
			return _reconciliationDisabledCount <= 0;
		}
		
		public int SuspendReconciliationState()
		{
			int result = _reconciliationDisabledCount;
			_reconciliationDisabledCount = 0;
			return result;
		}
		
		public void ResumeReconciliationState(int reconciliationDisabledCount)
		{
			_reconciliationDisabledCount = reconciliationDisabledCount;
		}
	}

	// ServerProcesses
	public class ServerProcesses : ServerChildObjects
	{		
		protected override void Validate(ServerChildObject objectValue)
		{
			if (!(objectValue is ServerProcess))
				throw new ServerException(ServerException.Codes.ServerProcessContainer);
		}
		
		public new ServerProcess this[int index]
		{
			get { return (ServerProcess)base[index]; } 
			set { base[index] = value; } 
		}
		
		public ServerProcess GetProcess(int processID)
		{
			foreach (ServerProcess process in this)
				if (process.ProcessID == processID)
					return process;
			throw new ServerException(ServerException.Codes.ProcessNotFound, processID);
		}
	}
}
