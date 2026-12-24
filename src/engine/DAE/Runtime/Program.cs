/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

//#define USEPROCESSDISPOSED // Determines whether or not the plan and program listen to the process disposed event

using System;
using System.Collections.Generic;
using System.Text;

namespace Alphora.Dataphor.DAE.Runtime
{
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Debug;
	using Alphora.Dataphor.DAE.Device.Catalog;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Streams;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;

	/// <summary>
	/// Represents the run-time aspects of a compiled D4 program.
	/// </summary>
	public class Program
	{
		public Program(ServerProcess process) : this(process, Guid.NewGuid()) { }
		public Program(ServerProcess process, Guid iD)
		{
			SetServerProcess(process);
			_iD = iD;
			_stack = new Stack(_serverProcess.MaxStackDepth, _serverProcess.MaxCallDepth);
		}
		
		private ServerProcess _serverProcess;
		public ServerProcess ServerProcess { get { return _serverProcess; } }
		 
		private void SetServerProcess(ServerProcess serverProcess)
		{
			#if USEPROCESSDISPOSED 
			if (FServerProcess != null)
				FServerProcess.Disposed -= new EventHandler(ServerProcessDisposed);
			#endif
			
			_serverProcess = serverProcess;
			
			#if USEPROCESSDISPOSED
			if (FServerProcess != null)
				FServerProcess.Disposed += new EventHandler(ServerProcessDisposed);
			#endif
		}
		
		private void ServerProcessDisposed(object sender, EventArgs args)
		{
			SetServerProcess(null);
		}
		
		private bool _isCached;
		public bool IsCached
		{
			get { return _isCached; }
			set { _isCached = value; }
		}
		
		public void BindToProcess(ServerProcess process, Plan plan)
		{
			SetServerProcess(process);
			
			if (_code != null)
				_code.BindToProcess(plan);

			if (_plan != null)
				_plan.BindToProcess(_serverProcess);
			
			// Reset execution time
			_statistics.ExecuteTime = TimeSpan.Zero;
			_statistics.DeviceExecuteTime = TimeSpan.Zero;
		}
		
		public void UnbindFromProcess()
		{
			#if USEPROCESSUNBIND
			SetServerProcess(null);
			if (_plan != null)
				_plan.UnbindFromProcess();
			#endif
		}
		
		private Guid _iD;
		public Guid ID { get { return _iD; } }
		
		public int DefaultMaxStackDepth
		{
			get { return _serverProcess.ServerSession.SessionInfo.DefaultMaxStackDepth; }
			set { _serverProcess.ServerSession.SessionInfo.DefaultMaxStackDepth = value; }
		}
		
		public int DefaultMaxCallDepth
		{
			get { return _serverProcess.ServerSession.SessionInfo.DefaultMaxCallDepth; }
			set { _serverProcess.ServerSession.SessionInfo.DefaultMaxCallDepth = value; }
		}
		
		private Stack _stack;
		public Stack Stack { get { return _stack; } }
		
		public Stack SwitchContext(Stack context)
		{
			Stack localContext = _stack;
			_stack = context;
			return localContext;
		}

		private ProgramStatistics _statistics = new ProgramStatistics();
		public ProgramStatistics Statistics { get { return _statistics; } }

		// Code
		protected PlanNode _code;
		public PlanNode Code
		{
			get { return _code; }
			set { _code = value; }
		}
		
		// DataType
		protected Schema.IDataType _dataType;
		public Schema.IDataType DataType 
		{ 
			get { return _dataType; }
			set { _dataType = value; } 
		}
		
		// ProcessLocals - New local variables declared by allocation statements in the program
		private DataParams _processLocals = new DataParams();
		public DataParams ProcessLocals { get { return _processLocals; } }
		
		private bool _shouldPushLocals;
		/// <summary>
		/// Indicates whether or not process local variables should be pushed onto the program's stack.
		/// </summary>
		public bool ShouldPushLocals
		{
			get { return _shouldPushLocals; }
			set { _shouldPushLocals = value; }
		}
		
		// Used to track the set of process local variables pushed when the program was started.
		private DataParams _localParams;
		
		// Source
		protected string _source;
		/// <summary>
		/// Contains the source text for the program. Only present if no debug locator is provided.
		/// </summary>
		public string Source
		{ 
			get 
			{
				if (_source != null) 
					return _source;
					
				if (_code != null)
					return _code.SafeEmitStatementAsString(false);
					
				return "<Program has no source>";
			} 
		}
		
		/// <summary>The source text set for this program, or null where it has none; never the emission of its own code.</summary>
		/// <remarks>
		/// What <see cref="Source"/> answers before its fallbacks, and the form the error path reads: a program that has a script
		/// of its own - which is to say one executed dynamically or ad hoc, whose source context carried no locator - gives that
		/// script, and every other program gives null rather than emitting the whole of its compiled code, which on an error path
		/// would be an unbounded cost paid to describe a single failing line.
		/// </remarks>
		public string SourceText { get { return _source; } }
		
		// Locator
		protected DebugLocator _locator;
		/// <summary>
		/// Provides a reference for identifying the source text for the program. May be null for dynamic or ad-hoc execution.
		/// </summary>
		public DebugLocator Locator 
		{ 
			get 
			{ 
				if (_locator == null)
					_locator = new DebugLocator(DebugLocator.ProgramLocator(_iD), -1, -1);
				return _locator; 
			} 
		}
		
		/// <summary>
		/// Sets the source context for the program.
		/// </summary>
		public void SetSourceContext(SourceContext sourceContext)
		{
			// Clear existing context
			_source = null;
			_locator = null;
			
			if (sourceContext.Locator != null)
				_locator = sourceContext.Locator;
			else
			{
				_locator = new DebugLocator(DebugLocator.ProgramLocator(this.ID), 1, 1);
				_source = sourceContext.Script;
			}
		}
		
		// Devices
		public Schema.DeviceSession DeviceConnect(Schema.Device device)
		{
			return _serverProcess.DeviceConnect(device);
		}

		private void EnsurePrepared(PlanNode planNode)
		{
			// The determine device visitor clears prepared device nodes to reduce memory footprint
			// (The resulting optimization is significant, on the order of 100MB for a large Dataphor application)
			// However, since there are cases where subnodes are executed independently (e.g. during a default),
			// we need to check that the node to be executed is prepared and prepare it if necessary.
			if (planNode.DeviceNode == null)
			{
				_serverProcess.EnsureDeviceStarted(planNode.Device);
				planNode.Device.Prepare(Plan, planNode);
			}
		}
		
		public object DeviceExecute(Schema.Device device, PlanNode planNode)
		{	
			if (_serverProcess.IsReconciliationEnabled() || (planNode.DataType != null))
			{
				long startTicks = TimingUtility.CurrentTicks;
				try
				{
					EnsurePrepared(planNode);
					return DeviceConnect(device).Execute(this, planNode);
				}
				finally
				{
					_statistics.DeviceExecuteTime += TimingUtility.TimeSpanFromTicks(startTicks);
				}
			}

			return null;
		}
		
		// Remote Sessions
		public RemoteSession RemoteConnect(Schema.ServerLink link)
		{
			return _serverProcess.RemoteConnect(link);
		}
		
		// Plan
		private Plan _plan;
		public Plan Plan 
		{ 
			get 
			{ 
				if (_plan == null)
					_plan = new Plan(_serverProcess);
				return _plan;
			}
		}
		
		public Schema.LoadedLibrary CurrentLibrary { get { return _serverProcess.ServerSession.CurrentLibrary; } }
		
		public Schema.User User { get { return Plan.User; } }
		
		// Catalog
		public Schema.Catalog Catalog { get { return _serverProcess.Catalog; } }
		
		public CatalogDeviceSession CatalogDeviceSession { get { return _serverProcess.CatalogDeviceSession; } }
		
		public Schema.DataTypes DataTypes { get { return _serverProcess.DataTypes; } }
		
		public Schema.Device TempDevice { get { return _serverProcess.ServerSession.Server.TempDevice; } }
		
		// Values
		public IValueManager ValueManager { get { return _serverProcess.ValueManager; } }
		
		// Streams
		public IStreamManager StreamManager { get { return _serverProcess.StreamManager; } }
		
		// Cursors
		public CursorManager CursorManager { get { return _serverProcess.ServerSession.CursorManager; } }

		// Execution
		public void Start(DataParams paramsValue)
		{
			_stack.PushWindow(0, null, Locator);
			try
			{
				_serverProcess.PushExecutingProgram(this);
				try
				{
					_localParams = new DataParams();
					DataParams localParamsValue = new DataParams();
					if (_shouldPushLocals)
						foreach (DataParam param in _serverProcess.ProcessLocals)
							if (!ProcessLocals.Contains(param.Name))
							{
								_localParams.Add(param);
								localParamsValue.Add(param);
							}
					
					if (paramsValue != null)
						foreach (DataParam param in paramsValue)
							localParamsValue.Add(param);
							
					foreach (DataParam param in localParamsValue)
						_stack.Push(param.Modifier == Modifier.In ? DataValue.CopyValue(ValueManager, param.Value) : param.Value);
						
					// Set the BreakNext flag for the process if the debugger is set to Break On Start
					ReportStart();
				}
				catch
				{
					_serverProcess.PopExecutingProgram(this);
					throw;
				}
			}
			catch
			{
				_stack.PopWindow();
				throw;
			}
		}
		
		// NOTE: a DEBUG-only check here that the server is holding the same number of streams as it was when this
		// program started would catch a whole class of defect - a value the engine leaks because nothing released it -
		// at the moment it reappeared, and the count is already readable (ServerStreamManager.StreamCount, which the
		// D4 operator Diagnostics.StreamCount() reports). It is deliberately not here yet, because one leak measured
		// since would still fire it rather than anything new: row equality copying both of its rows and releasing
		// neither (bug-row-equality-leaks-the-rows-it-compares), which a transition constraint or a key comparison
		// reaches, so an ordinary program hits it. Add the check once that has landed. A second would fire only for a
		// foreach over a const parameter, which no ordinary program contains
		// (bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument), so it need not block the check
		// unless a coverage script grows such a loop. Three that used to be on that list are fixed: the loop variable
		// left marked borrowed after its loop (bug-a-loop-variable-stays-borrowed-after-the-loop), IfNil releasing
		// nothing for the value it copies (bug-ifnil-leaks-the-value-it-copies), and a cursor never giving back its
		// copy of the stack (bug-a-cursor-copies-the-stack-and-never-gives-it-back). Another candidate, a
		// stream-backed value written into a table column, was measured and is not a leak: the holder is the device
		// session's undo log, and it is released when the transaction ends, so an ordinary statement is already
		// balanced (see Schema.DeviceSession.InsertRow and the Documents/StreamValues.d4 coverage script).
		public void Stop(DataParams paramsValue)
		{
			try
			{
				try
				{
					DataParams localParamsValue = new DataParams();
					foreach (DataParam param in _localParams)
						localParamsValue.Add(param);
						
					if (paramsValue != null)
						foreach (DataParam param in paramsValue)
							localParamsValue.Add(param);
							
					for (int index = ProcessLocals.Count - 1; index >= 0; index--)
					{
						ProcessLocals[index].Value = _stack.Pop();
						_serverProcess.AddProcessLocal(ProcessLocals[index]);
					}
							
					for (int index = localParamsValue.Count - 1; index >= 0; index--)
					{
						object tempValue = _stack.Pop();
						if (localParamsValue[index].Modifier != Modifier.In)
							localParamsValue[index].Value = tempValue;
					}
				}
				finally
				{
					_serverProcess.PopExecutingProgram(this);
				}
			}
			finally
			{
				_stack.PopWindow();
			}
		}
		
		public object Execute(DataParams paramsValue)
		{	
			object result;
			Start(paramsValue);
			try
			{
				long startTicks = TimingUtility.CurrentTicks;
				result = _code.Execute(this);
				_statistics.ExecuteTime = TimingUtility.TimeSpanFromTicks(startTicks);
			}
			finally
			{
				Stop(paramsValue);
			}
			return result;
		}
		
		private PlanNode _currentNode;
		public PlanNode CurrentNode { get { return _currentNode; } }
		
		private bool _afterNode;
		public bool AfterNode { get { return _afterNode; } }
		
		public void ReportStart()
		{
			Debugger debugger = _serverProcess.DebuggedBy;
			if ((debugger != null) && debugger.BreakOnStart)
				_serverProcess.SetStepInto();
		}
		
		public void ReportThrow()
		{
			Debugger debugger = _serverProcess.DebuggedBy;
			if ((debugger != null) && debugger.BreakOnException)
				_serverProcess.SetStepInto();
		}
		
		public void Yield(PlanNode planNode, bool afterNode)
		{
			if (_serverProcess.IsAborted)
				throw new ServerException(ServerException.Codes.ProcessAborted);

			// Double-check debugger here to optimize for the case that there is no debugger
			// With this check first, if there is no debugger we've saved an assignment
			if (_serverProcess.DebuggedBy != null)
			{
				Debugger debugger = _serverProcess.DebuggedBy;
				if (debugger != null)
				{
					_currentNode = planNode;
					_afterNode = afterNode;
					debugger.Yield(_serverProcess, planNode);
				}
			}
		}
		
		public void CheckAborted()
		{
			if (_serverProcess.IsAborted)
				throw new ServerException(ServerException.Codes.ProcessAborted);
		}
		
		/// <summary>Where to report an error raised under the given node: the node's line and position, against the locator of the innermost stack window that carries one.</summary>
		/// <remarks>
		/// Resolved by walking outward (Stack.CurrentLocator) rather than read off the current window, because several
		/// run-time windows carry no locator at all - Stack.PushWindow(int) names them. Walking is also what names the right
		/// source rather than merely a non-null one: a node in an operator body belongs to that operator's text, which the
		/// operator's own window locator names, and not to the text of whatever program is calling it. The program's own
		/// locator is the fallback for a stack whose windows all lack one, and Program.Locator builds one rather than
		/// returning null.
		/// </remarks>
		public DebugLocator GetLocation(PlanNode planNode, bool afterNode)
		{
			try
			{
				// Current location is the line/linepos of the current node, with the locator as the current locator on the call stack.
				return 
					new DebugLocator
					(
						_stack.CurrentLocator ?? Locator, 
						planNode == null ? -1 : (afterNode && planNode.EndLine >= 0 ? planNode.EndLine : planNode.Line), 
						planNode == null ? -1 : ((afterNode && planNode.Line != planNode.EndLine && planNode.EndLinePos >= 0) ? planNode.EndLinePos : planNode.LinePos)
					);
			}
			catch
			{
				// This is called to *place* the error being reported, so a failure here must never replace it: every caller is
				// already handling an error, and one that threw from here reported "Could not determine the current location"
				// in place of the error and everything under it. A locator with no line costs precision in the reported
				// position, which is what Program.Locator itself falls back to; throwing costs the error.
				return new DebugLocator(DebugLocator.ProgramLocator(_iD), -1, -1);
			}
		}
		
		/// <summary>The source around an error raised under the given node, as text to show with it; null where none is available.</summary>
		/// <remarks>
		/// <para>
		/// Three sources, nearest first. The operator the error is inside, where the stack is inside one and that operator kept
		/// the text it was written with: the lines around the position the error reports, under the operator's first line, or the
		/// whole of it where that position is not in it; failing that the program's own script, which is the dynamic or ad-hoc case - a statement
		/// the program built and ran, the one a position alone says least about - windowed round the failing line, and only where
		/// the stack is still inside that script rather than inside a text of its own; failing that nothing, which leaves whatever
		/// RuntimeException.SetContext already put there.
		/// </para>
		/// <para>
		/// Total, like GetLocation above it and for the same reason: it is called to describe an error, so a failure in it must
		/// never replace the error it was describing.
		/// </para>
		/// </remarks>
		public string GetSourceContext(PlanNode planNode, ILocatorException error)
		{
			try
			{
				Schema.Operator originatingOperator = _stack.CurrentOriginatingOperator;
				if (originatingOperator != null)
				{
					string operatorSource = GetOperatorSourceContext(originatingOperator, error);
					if (operatorSource != null)
						return operatorSource;
				}

				// The program's script only where the innermost window's locator is the program's own. A plan node's line indexes
				// the text that window's locator names, and the stack can be running nodes of another text entirely while this
				// program has a script: the private stack a cursor runs its operations on carries the locator current where the
				// cursor was created and no originator, so for a cursor created in an operator body the walk above finds no
				// operator and the node's line is a line of that operator. Windowing the script at it showed lines of the calling script under a
				// location naming the document the operator was created from - two different sources on one error, measured
				// 2026-12-18, and worse than showing none. Answering null here does not cost the error its source: the Context
				// stays empty, so the first enclosing frame that is back on the program's own stack fills it, and for the cursor
				// case that frame is inside the operator the cursor was created in - whose text is what its locator names.
				DebugLocator currentLocator = _stack.CurrentLocator;
				if ((currentLocator != null) && (currentLocator.Locator != Locator.Locator))
					return null;

				return SourceUtility.CopyContext(SourceText, planNode == null ? -1 : planNode.Line);
			}
			catch
			{
				return null;
			}
		}
		
		/// <summary>The part of an operator's text to show with an error raised inside it; null for an operator that kept no text.</summary>
		/// <remarks>
		/// Placed by the position the error reports and not by the node being executed, which need not be the one that failed: an
		/// error inside a cursor's operation gets its source from the first enclosing frame back in the operator, and that frame's
		/// node is on a later line. Another operator, or the script calling this one, can come from the same document, so a
		/// position in the same document is still not one in this text until its line is found to be. The start of the declaration
		/// is where GetLocation puts a node that has no line, such as one out of a view the operator reads, and nothing in a body
		/// can be there, so it is taken as no position rather than as a failure on the first line.
		/// </remarks>
		private static string GetOperatorSourceContext(Schema.Operator operatorValue, ILocatorException error)
		{
			DebugLocator locator = operatorValue.Locator;
			if 
			(
				(error != null) && (locator != null) && (error.Locator == locator.Locator) 
					&& ((error.Line != locator.Line) || (error.LinePos != locator.LinePos))
			)
			{
				int firstLine = Math.Max(locator.Line, 1);
				string window = SourceUtility.CopyDeclarationContext(operatorValue.SourceText, error.Line - firstLine + 1, firstLine);
				if (window != null)
					return window;
			}
			
			return SourceUtility.CopySource(operatorValue.SourceText);
		}
		
		public DebugLocator GetCurrentLocation()
		{
			return GetLocation(_currentNode, _afterNode);
		}
		
		public DebugLocator SafeGetCurrentLocation()
		{
			try
			{
				return GetCurrentLocation();
			}
			catch (Exception E)
			{
				return new DebugLocator(E.Message, -1, -1);
			}
		}
		
		// Run-time Compilation
		public void EnsureKey(Schema.TableVar tableVar)
		{
			Compiler.EnsureKey(Plan, tableVar);
		}
		
		public Schema.Key FindKey(Schema.TableVar tableVar, KeyDefinitionBase keyDefinition)
		{
			return Compiler.FindKey(Plan, tableVar, keyDefinition);
		}
		
		public Schema.Key FindClusteringKey(Schema.TableVar tableVar)
		{
			return Compiler.FindClusteringKey(Plan, tableVar);
		}
		
		public Schema.Order OrderFromKey(Schema.Key key)
		{
			return Compiler.OrderFromKey(Plan, key);
		}
		
		public Schema.Order FindClusteringOrder(Schema.TableVar tableVar)
		{
			return Compiler.FindClusteringOrder(Plan, tableVar);
		}
		
		public Schema.Object ResolveCatalogObjectSpecifier(string specifier)
		{
			return Compiler.ResolveCatalogObjectSpecifier(Plan, specifier);
		}
		
		public Schema.Object ResolveCatalogObjectSpecifier(string specifier, bool mustResolve)
		{
			return Compiler.ResolveCatalogObjectSpecifier(Plan, specifier, mustResolve);
		}
		
		public Schema.Object ResolveCatalogIdentifier(string identifier)
		{
			return Compiler.ResolveCatalogIdentifier(Plan, identifier);
		}

		public Schema.Object ResolveCatalogIdentifier(string identifier, bool mustResolve)
		{
			return Compiler.ResolveCatalogIdentifier(Plan, identifier, mustResolve);
		}
	}
	
	public class Programs : List<Program> { }
}
