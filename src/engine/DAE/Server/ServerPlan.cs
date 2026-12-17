/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text;
using System.Collections.Generic;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Debug;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;

namespace Alphora.Dataphor.DAE.Server
{
	public abstract class ServerPlan : ServerChildObject, IServerPlanBase, IServerPlan
	{        
		protected internal ServerPlan(ServerProcess process) : base()
		{
			_process = process;
			_plan = new Plan(process);
			_program = new Program(process, _iD);
			_program.ShouldPushLocals = true;
		}
		
		private bool _disposed;
		
		protected override void Dispose(bool disposing)
		{
			try
			{
				try
				{
					if (_activeCursor != null)
						_activeCursor.Dispose();
				}
				finally
				{
					if (_plan != null)
					{
						_plan.Dispose();
						_plan = null;
					}
					
					if (!_disposed)
						_disposed = true;
				}
			}
			finally
			{
				_program = null;
				_process = null;
	            
				base.Dispose(disposing);
			}
		}

		// ID		
		private Guid _iD = Guid.NewGuid();
		public Guid ID { get { return _iD; } }
		
		// CachedPlanHeader
		private CachedPlanHeader _header;
		public CachedPlanHeader Header
		{ 
			get { return _header; } 
			set { _header = value; }
		}
		
		// PlanCacheTimeStamp
		public long PlanCacheTimeStamp; // Server.PlanCacheTimeStamp when the plan was compiled

		// IsStale
		/// <summary>True if the catalog has changed since this plan was compiled, so that what the compilation resolved may no longer be what its statement means.</summary>
		/// <remarks>
		/// The one place the two counters are compared. Every statement that changes the catalog advances
		/// Catalog.PlanCacheTimeStamp, and a plan carries the value it had when the plan was compiled
		/// (ServerProcess.CompileStatement and CompileExpression, and PlanCache.Add again at admission), so a plan whose stamp
		/// is behind the catalog's was compiled against a catalog that has since moved. Greater-than rather than not-equal
		/// because the counter only ever goes up (Schema.Catalog.UpdatePlanCacheTimeStamp). This is the same question
		/// PlanCache.Get asks of a plan it is about to hand out of the shared memo; what nothing asked it of until K49 is a
		/// plan the caller is already holding, which is what the callers of this property are for.
		/// </remarks>
		public bool IsStale { get { return _process.Catalog.PlanCacheTimeStamp > PlanCacheTimeStamp; } }

		// NOTE: both setters below are internal because nothing outside this assembly sets either one, and a plan is a type a
		// custom extension can see; widen them if an extension ever needs to build a plan of its own.

		// SourceStatement
		/// <summary>The parsed statement this plan was compiled from; null for a plan whose node tree was assigned directly.</summary>
		/// <remarks>
		/// Kept so that a plan whose statement changes the catalog can be compiled afresh before it is executed again (see
		/// ServerStatementPlan.Execute). The parsed statement and not the source text: a plan prepared through
		/// ServerBatch.PrepareStatement is given the whole script's source context rather than that one batch's text, so
		/// recompiling such a plan from its text would compile the entire script.
		/// </remarks>
		private Statement _sourceStatement;
		public Statement SourceStatement
		{
			get { return _sourceStatement; }
			internal set { _sourceStatement = value; }
		}

		// SourceContext
		/// <summary>The source context the plan's program was last given, so a recompilation can give the new program the same one.</summary>
		private SourceContext _sourceContext;
		public SourceContext SourceContext
		{
			get { return _sourceContext; }
			internal set { _sourceContext = value; }
		}

		// Plan
		protected Plan _plan;
		public Plan Plan { get { return _plan; } }
		
		// Program
		protected Program _program;
		public Program Program { get { return _program; } }
		
		/// <summary>Replaces this plan's compilation with the given one, and hands the Plan it displaced to the caller to dispose.</summary>
		/// <remarks>
		/// Only called with a pair that has compiled without errors, so that a failed recompilation leaves the plan as
		/// executable as it was. Nothing here can throw, which is what lets the caller own the disposal of whichever
		/// compilation is left over (ServerProcess.RecompileStatementPlan); the old Program needs no disposal, it is not
		/// IDisposable and goes with the reference. The plan's ID, Header and source context stay as they are: a remote client
		/// holds a PlanDescriptor carrying the ID, and the statement text, library, context and application-transaction flag
		/// the header records belong to the same statement. What the caller does see afterwards is the new compilation's
		/// Messages, PlanStatistics and ProgramStatistics, which are this plan's by way of the pair.
		/// Virtual so that a derived plan can drop whatever it has cached out of the compilation being displaced
		/// (ServerExpressionPlan.SwapCompilation); an override must not throw either, for the reason above.
		/// </remarks>
		protected internal virtual Plan SwapCompilation(Plan plan, Program program)
		{
			Plan displacedPlan = _plan;
			_plan = plan;
			_program = program;
			return displacedPlan;
		}
		
		// Statistics
		public PlanStatistics PlanStatistics { get { return _plan.Statistics; } }
		public ProgramStatistics ProgramStatistics { get { return _program.Statistics; } }
		
		// Process        
		protected ServerProcess _process;
		public ServerProcess ServerProcess { get { return _process; } }
		
		public IServerProcess Process  { get { return (IServerProcess)_process; } }
		
		public CompilerMessages Messages { get { return _plan.Messages; } }

		public void BindToProcess(ServerProcess process)
		{
			_process = process;
			_plan.BindToProcess(process);
			_program.BindToProcess(process, _plan);
		}
		
		public void UnbindFromProcess()
		{
			_process = null;
			_plan.UnbindFromProcess();
			_program.UnbindFromProcess();
		}
		
		// Released
		/// <summary>
		/// Used to indicate that the plan has been released back to the cache and should be considered disposed for anything looking at the plan external to the server.
		/// </summary>
		public event EventHandler Released;
		
		protected void DoReleased()
		{
			if (Released != null)
				Released(this, EventArgs.Empty);
		}
		
		public void NotifyReleased()
		{
			DoReleased();
		}

		// ActiveCursor
		protected ServerCursor _activeCursor;
		public ServerCursor ActiveCursor { get { return _activeCursor; } }
		
		public void SetActiveCursor(ServerCursor activeCursor)
		{
			if (_activeCursor != null)
				throw new ServerException(ServerException.Codes.PlanCursorActive);
			_activeCursor = activeCursor;
			//FProcess.SetActiveCursor(FActiveCursor);
		}
		
		public void ClearActiveCursor()
		{
			_activeCursor = null;
			//FProcess.ClearActiveCursor();
		}
		
		public virtual Statement EmitStatement()
		{
			CheckCompiled();
			return _program.Code.EmitStatement(EmitMode.ForCopy);
		}

		public void WritePlan(System.Xml.XmlWriter writer)
		{
			CheckCompiled();
			_program.Code.WritePlan(writer);
		}
		
		protected Exception WrapException(Exception exception)
		{
			return _process.ServerSession.WrapException(exception);
		}
		
		public void CheckCompiled()
		{
			_plan.CheckCompiled();
		}
	}
	
	// ServerPlans    
	public class ServerPlans : ServerChildObjects
	{		
		protected override void Validate(ServerChildObject objectValue)
		{
			if (!(objectValue is ServerPlan))
				throw new ServerException(ServerException.Codes.ServerPlanContainer);
		}
		
		public new ServerPlan this[int index]
		{
			get { return (ServerPlan)base[index]; }
			set { base[index] = value; }
		}
		
		public int IndexOf(Guid planID)
		{
			for (int index = 0; index < Count; index++)
				if (this[index].ID == planID)
					return index;
			return -1;
		}
		
		public bool Contains(Guid planID)
		{
			return IndexOf(planID) >= 0;
		}
		
		public ServerPlan this[Guid planID]
		{
			get
			{
				int index = IndexOf(planID);
				if (index >= 0)
					return this[index];
				throw new ServerException(ServerException.Codes.PlanNotFound, planID);
			}
		}
	}

	// ServerStatementPlan	
	public class ServerStatementPlan : ServerPlan, IServerStatementPlan
	{
		public ServerStatementPlan(ServerProcess process) : base(process) {}
		
		/// <summary>True once this compilation has been executed; a compilation that changes the catalog is good for one execution.</summary>
		private bool _compilationExecuted;
		
		// StatementSnapshot
		/// <summary>The snapshot <see cref="StatementChangeCheck"/> took of this plan's statement before it was compiled; null unless the check is on.</summary>
		private StatementSnapshot _statementSnapshot;
		internal StatementSnapshot StatementSnapshot
		{
			get { return _statementSnapshot; }
			set { _statementSnapshot = value; }
		}
		
		/// <summary>True if executing this plan now has to compile its statement afresh first.</summary>
		/// <remarks>
		/// Two arms, and either one is enough. A plan with no statement keeps the single-compilation behaviour it has always
		/// had: the only plans built that way assign Program.Code and execute the program directly
		/// (ServerSession.DropSessionObjects), never through here, and refusing such a plan would be a new error for no caller.
		/// </remarks>
		private bool NeedsRecompilation()
		{
			if (SourceStatement == null)
				return false;
				
			// K49: the catalog has moved since this compilation, so what it resolved - which operator overload a call takes,
			// which conversion path a value follows, the sort a scalar type orders by, which parts of the plan a storage device
			// said it can run - may no longer be what the statement means. On the *first* execution as much as a later one: a
			// held insert whose better operator overload arrived between the prepare and the execution wrote the worse
			// overload's answer, which is why this arm's trigger is the timestamp and not an execution count.
			if (IsStale)
				return true;
				
			// K46: a compiled statement that changes the catalog is good for one execution whether or not anything else has
			// moved the catalog since - Execute below says what a second execution of such a plan would otherwise put back.
			return _compilationExecuted && ContainsDDL();
		}
		
		// Null until the first execution asks, and then kept: a recompilation compiles the same statement, so a tree that
		// holds a statement changing the catalog holds one again.
		private bool? _containsDDL;
		
		/// <summary>True if this plan's node tree holds a statement that changes the catalog.</summary>
		/// <remarks>
		/// DDLNode is the engine's own name for that set - what InternalBeforeExecute already relies on - so no list of node
		/// kinds has to be drawn up here and no statement added later can be left off one.
		/// </remarks>
		private bool ContainsDDL()
		{
			if (_containsDDL == null)
				_containsDDL = (_program.Code != null) && DDLNode.ContainsDDL(_program.Code);
			return _containsDDL.Value;
		}
		
		public void Execute(DataParams paramsValue)
		{
			Exception exception = null;
			int nestingLevel = _process.BeginTransactionalCall();
			try
			{
				CheckCompiled();
				
				// A compiled statement that changes the catalog is good for one execution. The compiled form of a create
				// statement does not hold the statement: the compiler builds the catalog object while compiling and the node
				// keeps it, so executing that node again would put the same object back - same identity, same object id, and
				// carrying whatever an alter had made of it since - rather than building what the statement describes. A
				// compiled drop holds the object the compiler resolved, with the same consequence once that object has been
				// dropped and created afresh. And a plan compiled before a catalog change of any kind holds whatever the
				// catalog said then, however ordinary its own statement. Compiling the statement again is what makes such an
				// execution mean what the statement says. The recompilation runs inside the transactional call, which is
				// ordinary: every ExecuteScript and every library registration compiles inside a running program.
				// A statement plan publishes no result, so there is no equivalence gate here as there is for a query plan
				// (ServerExpressionPlan.CheckRecompilationPublishesTheSameResult): nothing about it was promised to a caller.
				if (NeedsRecompilation())
					_process.RecompileStatementPlan(this, paramsValue);
				
				// Marked before the execution and not after: a statement that threw half-way may already have registered its
				// object, and the next execution must not reuse the node that built it.
				_compilationExecuted = true;
				_program.Execute(paramsValue);
				
				// After the execution and not only after the compilation: a node that holds its statement may write into it
				// while it runs - AlterDeviceNode holds the parsed "alter device" statement and builds its operator maps from
				// InternalExecute - and an execution that recompiled above is covered by this same comparison. Off in every
				// configuration, so this is a read of one null field unless a test run has turned the check on.
				StatementChangeCheck.Verify(SourceStatement, StatementSnapshot, "executing", SourceContext);
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				_process.EndTransactionalCall(nestingLevel, exception);
			}
		}
	}
	
	// ServerExpressionPlan
	public class ServerExpressionPlan : ServerPlan, IServerExpressionPlan
	{
		protected internal ServerExpressionPlan(ServerProcess process) : base(process) {}
		
		public Schema.IDataType DataType
		{
			get
			{
				CheckCompiled();
				return _program.DataType;
			}
		}
		
		public Schema.IDataType ActualDataType
		{
			get
			{
				CheckCompiled();
				return _program.Code.DataType;
			}
		}
		
		public IDataValue Evaluate(DataParams paramsValue)
		{
			Exception exception = null;
			int nestingLevel = _process.BeginTransactionalCall();
			try
			{
				CheckCompiled();
				RecompileIfStale(paramsValue);
				object result = _program.Execute(paramsValue);
				DataValue dataValue = result as DataValue;
				if (dataValue != null)
					return dataValue;

				return DataValue.FromNative(_program.ValueManager, _program.DataType, result);
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(exception);
			}
			finally
			{
				_process.EndTransactionalCall(nestingLevel, exception);
			}
		}

		public IServerCursor Open(DataParams paramsValue)
		{
			IServerCursor serverCursor;
			//ServerProcess.RaiseTraceEvent(TraceCodes.BeginOpenCursor, "Begin Open Cursor");
			Exception exception = null;
			int nestingLevel = _process.BeginTransactionalCall();
			try
			{
				CheckCompiled();
				RecompileIfStale(paramsValue);

				#if TIMING
				DateTime startTime = DateTime.Now;
				System.Diagnostics.Debug.WriteLine(String.Format("{0} -- ServerExpressionPlan.Open", DateTime.Now.ToString("hh:mm:ss.ffff")));
				#endif
				ServerCursor cursor = new ServerCursor(this, _program, paramsValue);
				try
				{
					cursor.Open();
					#if TIMING
					System.Diagnostics.Debug.WriteLine(String.Format("{0} -- ServerExpressionPlan.Open -- Open Time: {1}", DateTime.Now.ToString("hh:mm:ss.ffff"), (DateTime.Now - startTime).ToString()));
					#endif
					serverCursor = (IServerCursor)cursor;
				}
				catch
				{
					Close((IServerCursor)cursor);
					throw;
				}
			}
			catch (Exception E)
			{
				if (Header != null)
					Header.IsInvalidPlan = true;

				exception = E;
				throw WrapException(E);
			}
			finally
			{
				_process.EndTransactionalCall(nestingLevel, exception);
			}
			//ServerProcess.RaiseTraceEvent(TraceCodes.EndOpenCursor, "End Open Cursor");
			return serverCursor;
		}
		
		/// <summary>Compiles this plan's expression afresh if the catalog has changed since the compilation it holds.</summary>
		/// <remarks>
		/// <para>
		/// A plan the caller is holding answers as often as the caller likes, and a compilation captures a great deal of the
		/// catalog as it stood: a scalar type's ordering resolved into the plan's order and key columns, which parts of the plan
		/// a storage device said it can run and how it translates them, which operator overload a call resolves to, which
		/// conversion path a value takes. Nothing consulted the timestamp for a held plan before K49, so every answer after a
		/// catalog change was worked out from a catalog that was gone, with no error and nothing to tell the caller.
		/// </para>
		/// <para>
		/// NOTE: skipped while a cursor from this plan is open, because ServerCursor reads _plan.SourceNode and
		/// _plan.CursorNode live rather than copying them, so swapping the compilation would move the tree out from under it.
		/// That is the invariant being protected; Open cannot reach that state anyway, since SetActiveCursor refuses a second
		/// cursor from one plan (ServerException.Codes.PlanCursorActive), so the guard is Evaluate's.
		/// </para>
		/// <para>
		/// Skipped too for a plan marked <see cref="IsServerInternal"/>; that property says why.
		/// </para>
		/// </remarks>
		private void RecompileIfStale(DataParams paramsValue)
		{
			if (!IsServerInternal && (ActiveCursor == null) && (SourceStatement != null) && IsStale)
				_process.RecompileExpressionPlan(this, paramsValue);
		}

		// IsServerInternal
		/// <summary>True for a plan the server prepares over a session table of its own; such a plan is never recompiled as stale.</summary>
		/// <remarks>
		/// The deferred-constraint check tables (ServerCheckTable) are the case: their plans select from a session table the
		/// server created with a fixed shape, and are prepared in the global context, which RecompileExpressionPlan does not
		/// reproduce - it compiles in the process's context at the time of use. A recompilation therefore has nothing to bring
		/// up to date and can only fail, and it does: those plans are last opened while a process is being disposed, after
		/// the rollback of a failed library registration has taken the library's types out of the catalog, and the error
		/// the recompilation raised escaped ServerProcess.Dispose and replaced the error the registration had raised.
		/// </remarks>
		internal bool IsServerInternal { get; set; }
		
		/// <summary>Raises error 106214 unless the given compilation describes the same result as the one this plan has published.</summary>
		/// <remarks>
		/// <para>
		/// The gate a query plan's recompilation has to pass and a statement plan's does not. A caller that has read DataType,
		/// TableVar, Capabilities, CursorType, Isolation or Order has been told the shape of the result, and a remote caller was
		/// sent a whole PlanDescriptor and a copy of the plan's catalog at prepare time (RemoteServerProcess.GetPlanDescriptor);
		/// none of that can be allowed to change underneath it. So the new compilation is accepted only where every published
		/// part agrees, and otherwise the plan is left exactly as it was and the caller told to prepare the expression again.
		/// </para>
		/// <para>
		/// The data type by Schema.IDataType.Equivalent, which for a table type is "the same columns, same types, left to
		/// right" - the right notion here because it is what a row buffer and the wire format are sized from (the comment at
		/// Schema.Columns.Equivalent says as much). The order by its *name*, which is the whole order definition and is what
		/// the descriptor sends a remote caller, rather than by Schema.Order.Equals: a name carries the column names, their
		/// directions and any sort the order definition itself named, and leaves out a default sort the compiler filled in from
		/// the column's type - which is exactly what a create sort changes and what this recompilation exists to put right, so
		/// comparing that would refuse the case the fix is for.
		/// </para>
		/// <para>
		/// NOTE: the plan table variable's keys, orders and references are *not* compared, and a remote caller's copy of the
		/// plan's catalog - which carries them - is sent once at prepare time and not again after a recompilation
		/// (RemoteServerExpressionPlan.GetCatalog is reached from the prepare only). Nothing here reproduces as a defect:
		/// the data type comparison already pins the columns a client sizes its row buffer from, and a catalog change also
		/// moves Catalog.CacheTimeStamp, which is what the client's own staleness mechanism reads (LocalPlan.IsSchemaCurrent)
		/// - but that mechanism gates only the three row proposals, not LocalCursor's key seek. If a client is ever seen
		/// seeking or proposing against a key the server no longer has, this is the comparison to widen, and re-sending the
		/// plan's catalog after a swap is the alternative.
		/// </para>
		/// </remarks>
		private void CheckRecompilationPublishesTheSameResult(Program program)
		{
			bool isCursor = _program.Code.DataType is Schema.ICursorType;
			if (((program.Code.DataType is Schema.ICursorType) != isCursor) || !_program.DataType.Equivalent(program.DataType))
				throw new ServerException(ServerException.Codes.RecompiledPlanResultChanged);
				
			if (isCursor)
			{
				TableNode replacement = (TableNode)program.Code.Nodes[0];
				if 
				(
					(SourceNode.CursorCapabilities != replacement.CursorCapabilities)
						|| (SourceNode.CursorType != replacement.CursorType)
						|| (SourceNode.CursorIsolation != replacement.CursorIsolation)
						|| (OrderName(SourceNode.Order) != OrderName(replacement.Order))
				)
					throw new ServerException(ServerException.Codes.RecompiledPlanResultChanged);
			}
		}
		
		/// <summary>The order's whole definition, or the empty string where there is no order, as a plan descriptor reports it.</summary>
		private static string OrderName(Schema.Order order)
		{
			return order == null ? String.Empty : order.Name;
		}
		
		/// <summary>Checks the given compilation against what this plan has published and then swaps it in.</summary>
		/// <remarks>Called only by ServerProcess.RecompileExpressionPlan, which owns the disposal of whichever compilation is left over.</remarks>
		protected internal Plan CheckAndSwapCompilation(Plan plan, Program program)
		{
			CheckRecompilationPublishesTheSameResult(program);
			return SwapCompilation(plan, program);
		}
		
		protected internal override Plan SwapCompilation(Plan plan, Program program)
		{
			// The table variable the getter below caches is this plan's entry in the displaced compilation's plan catalog and
			// goes with it; the new compilation has one of its own, under the same name.
			_tableVar = null;
			return base.SwapCompilation(plan, program);
		}
		
		public void Close(IServerCursor cursor)
		{
			Exception exception = null;
			int nestingLevel = _process.BeginTransactionalCall();
			try
			{
				((ServerCursor)cursor).Dispose();
			}
			catch (Exception E)
			{
				exception = E;
				throw WrapException(E);
			}
			finally
			{
				_process.EndTransactionalCall(nestingLevel, exception);
			}
		}
		
		private Schema.TableVar _tableVar;
		Schema.TableVar IServerExpressionPlan.TableVar 
		{ 
			get 
			{ 
				CheckCompiled();
				if (_tableVar == null)
					_tableVar = (Schema.TableVar)_plan.PlanCatalog[Schema.Object.NameFromGuid(ID)];
				return _tableVar; 
			} 
		}
		
		Schema.Catalog IServerExpressionPlan.Catalog { get { return _plan.PlanCatalog; } }
		
		public IRow RequestRow()
		{
			CheckCompiled();
			return new Row(_process.ValueManager, SourceNode.DataType.RowType);
		}
		
		public void ReleaseRow(IRow row)
		{
			CheckCompiled();
			row.Dispose();
		}
		
		public override Statement EmitStatement()
		{
			CheckCompiled();
			return _program.Code.EmitStatement(EmitMode.ForRemote);
		}

		// SourceNode
		internal TableNode SourceNode { get { return (TableNode)_program.Code.Nodes[0]; } }
		
		internal CursorNode CursorNode { get { return (CursorNode)_program.Code; } }
        
		// Isolation
		public CursorIsolation Isolation 
		{
			get 
			{ 
				CheckCompiled();
				return SourceNode.CursorIsolation; 
			}
		}
		
		// CursorType
		public CursorType CursorType 
		{ 
			get 
			{ 
				CheckCompiled();
				return SourceNode.CursorType; 
			} 
		}

		// Capabilities		
		public CursorCapability Capabilities 
		{ 
			get 
			{ 
				CheckCompiled();
				return SourceNode.CursorCapabilities; 
			} 
		}

		public bool Supports(CursorCapability capability)
		{
			return (Capabilities & capability) != 0;
		}
		
		// Order
		public Schema.Order Order
		{
			get
			{
				CheckCompiled();
				return SourceNode.Order;
			}
		}
	}
}
