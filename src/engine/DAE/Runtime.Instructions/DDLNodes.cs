/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Device.Catalog;
	using Schema = Alphora.Dataphor.DAE.Schema;

	public abstract class DDLNode : PlanNode 
	{
		/// <summary>True if the given node tree contains a statement that changes the catalog.</summary>
		/// <remarks>
		/// What a caller needs this for is that such a statement's compiled form holds catalog state the compiler built or
		/// resolved - a create node holds the object it built, a drop node the object it resolved - so the compilation is good
		/// for one execution (ServerStatementPlan.Execute). This class is the engine's own name for that set, which
		/// InternalBeforeExecute below already relies on, so the answer needs no list of node kinds that a statement added
		/// later could be left off. The whole tree is walked, so a statement nested inside a block, an if or a loop counts.
		/// </remarks>
		public static bool ContainsDDL(PlanNode node)
		{
			if (node is DDLNode)
				return true;
			// NodeCount rather than Nodes.Count: reading Nodes allocates the collection for a node that has none.
			for (int index = 0; index < node.NodeCount; index++)
				if (ContainsDDL(node.Nodes[index]))
					return true;
			return false;
		}

		// Takes the catalog store's write lock before the node takes the catalog's lock (many drops and alters write the store
		// inside lock (program.Catalog)): waiting for it inside would deadlock with a session that holds the store's write lock
		// and waits for the catalog's lock, until the store's busy timeout. Loading an object runs its DDL without writing the
		// store, and a read must not take the write lock. A DDL statement already inside the catalog's lock, such as an
		// application transaction's copy of a table, does not begin it (see the server's BeginStoreWriteTransaction).
		protected override void InternalBeforeExecute(Program program)
		{
			// Every statement that changes the catalog is a DDLNode, so invalidating here needs no per-statement discipline and
			// no statement added later can be forgotten about; this and CatalogDeviceSession.InvalidateCachesAfterUndo are the
			// whole set of places that bump this timestamp. Outside the loading guard below on purpose: a bump while a library
			// loads costs one recompute per table variable and is harmless.
			// NOTE: one counter for the whole catalog, so any DDL makes every table variable recompute its proposal summary once
			// on its next read. A recompute walks the table's columns, measured at 5.65 us on a 21-column table against 59.6 us
			// for the whole-row Default proposal that reads it, and it is paid once per table variable after a bump rather than
			// per proposal. Do not read that as "DDL is rare": beginning an application transaction creates its copy of each
			// table by executing a create-table statement and ending it drops them (ApplicationTransactionDevice.AddTableVar),
			// so a form's own edit cycle passes through here. If a workload that interleaves DDL with editing ever shows the
			// cost, narrow the counter to the objects a statement actually touched.
			// NOTE: this bump is before the statement's own mutation, so a proposal from another session that lands between the
			// two recomputes from the not-yet-changed definition and records the new stamp over it - that one summary then stays
			// stale until the next catalog change. The window is one statement wide and needs a concurrent editing session to
			// fall inside it; closing it means bumping again once the statement has finished, and PlanNode.Execute offers only a
			// before hook (adding an after hook puts a call on the hot path of every node, which is why the before hook carries
			// the TODO it does). Left as it is while DDL and in-flight plans are unguarded against each other anyway - every
			// AcquireCatalogLock call in Compiler.cs is commented out. If the window is ever seen, give DDLNode its own
			// after-execute hook rather than moving this bump, which would reopen the compile-inside-a-statement case that
			// Schema.TableVar.DetermineShouldCallProposables's remarks describe.
			program.Catalog.UpdateShouldCallProposablesTimeStamp();

			if (!program.ServerProcess.InLoadingContext())
				program.CatalogDeviceSession.BeginStoreWriteTransaction();
		}

		/// <summary>Throws away the cached answers that the attach, reorder or detach of an event handler has made wrong.</summary>
		/// <remarks>
		/// <para>
		/// The engine itself needs no eviction: firing a handler reads the live handler list of the table variable, column or
		/// type as the modification runs. A client outside the server is the reason for both bumps, because a client never
		/// reads that list - a handler is never remotable (Schema.EventHandler.DetermineRemotable) so it is deliberately left
		/// out of the catalog a client is sent (Schema.TableVar.IncludeHandlers). What a client gets instead, with every
		/// prepared plan, is a description that says for each column whether it may answer a Change, Default or Validate
		/// proposal out of its own copy or has to call the server (ServerProcess.CopyDataType emits those as DAE.Is*Remotable
		/// tags), and attaching or detaching a handler flips that answer.
		/// </para>
		/// <para>
		/// PlanCacheTimeStamp is the one that fixes a client re-preparing: the description is built when the plan is compiled
		/// and kept with the plan in the plan cache, which is keyed by statement text, so without the bump a client that had
		/// prepared that text before the attach is handed the pre-attach description and answers the proposal itself out of a
		/// copy with no handler. CacheTimeStamp is for a plan the client still holds open, which no eviction can reach
		/// because nothing re-sends an open plan its description: the client keeps the highest value it has heard of and each
		/// plan carries the value it was prepared at, so a plan that is behind can be recognized on the client.
		/// bug-remote-form-is-never-told-about-a-type-change is what teaches the proposal calls to consult it, and names this
		/// as its prerequisite. DerivationTimeStamp deliberately stays put: a handler contributes nothing to a form the
		/// Frontend derives, which reads column metadata, keys and references and never a handler list.
		/// </para>
		/// <para>
		/// Gated, and read at execution rather than captured while compiling as the neighbouring drop nodes capture theirs:
		/// these same three nodes are how the server attaches and drops the handlers it generates on the copy an application
		/// transaction makes of each table it joins, and every such caller holds a time-stamp-safe context across both the
		/// change and this call (ApplicationTransactionDevice.AddTableVar, ServerSession.DropSessionObjects), as does loading
		/// a stored handler from the catalog (ServerCatalogDeviceSession.LoadPersistentObject). A form's edit cycle is made of
		/// application transactions, so an ungated bump would flush every session's plans and make every connected client
		/// refetch its catalog on every edit.
		/// </para>
		/// <para>
		/// NOTE: the CacheTimeStamp half is the expensive one and nothing consults it yet. A client whose cache is behind does
		/// not refetch one object: LocalServer.EnsureCacheConsistent clears its whole internal catalog, drops every session's
		/// session objects and disconnects each process from the catalog device, and the next prepare rebuilds from what the
		/// server re-sends. Every alter and drop of a table, view, type or operator already pays that, and attach and detach
		/// are schema definition rather than anything on an edit path, so the cost is in line - but if attaching handlers in
		/// bulk (a library's registration script, say) ever shows up as slow for connected clients, this half is what to look
		/// at, and PlanCacheTimeStamp alone is what the measured defect needed.
		/// </para>
		/// </remarks>
		protected static void InvalidateCachesForHandlerChange(Program program, string change, Schema.EventHandler eventHandler, Schema.Object eventSource)
		{
			if (program.ServerProcess.ShouldAffectTimeStamp)
			{
				program.Catalog.UpdatePlanCacheTimeStamp();
				program.Catalog.UpdateCacheTimeStamp();
				program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: {1} handler {2} on {3}", program.Catalog.CacheTimeStamp.ToString(), change, eventHandler.Name, eventSource.Name));
			}
		}

		protected void DropDeviceMaps(Program program, Schema.Device device)
		{
			List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(device.ID, false);
			List<string> dependents = new List<string>();
			for (int index = 0; index < headers.Count; index++)
			{
				if ((headers[index].ObjectType == "DeviceScalarType") || (headers[index].ObjectType == "DeviceOperator"))
					dependents.Add(headers[index].Name);
			}
			
			if (dependents.Count > 0)
			{
				string[] dependentNames = new string[dependents.Count];
				dependents.CopyTo(dependentNames, 0);
				Compiler.Compile(program.Plan, program.Catalog.EmitDropStatement(program.CatalogDeviceSession, dependentNames, String.Empty, false, true, false, true)).Execute(program);
			}
		}
		
		protected void DropGeneratedObjects(Program program, Schema.Object objectValue)
		{
			List<Schema.CatalogObjectHeader> headers = program.CatalogDeviceSession.SelectGeneratedObjects(objectValue.ID);
			
			if (headers.Count > 0)
			{
				string[] objectNames = new string[headers.Count];
				for (int index = 0; index < headers.Count; index++)
					objectNames[index] = headers[index].Name;
					
				Compiler.Compile(program.Plan, program.Catalog.EmitDropStatement(program.CatalogDeviceSession, objectNames, String.Empty, false, true, false, true)).Execute(program);
			}
		}
		
		protected void DropGeneratedDependents(Program program, Schema.Object objectValue)
		{
			List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(objectValue.ID, false);
			List<string> deviceMaps = new List<string>(); // Device maps need to be dropped first, because the dependency of a device map on a generated operator will be reported as a dependency on the generator, not the operator
			List<string> dependents = new List<string>();
			for (int index = 0; index < headers.Count; index++)
			{
				if (headers[index].IsATObject || headers[index].IsSessionObject || headers[index].IsGenerated)
				{
					if (headers[index].ResolveObject(program.CatalogDeviceSession) is Schema.DeviceObject)
						deviceMaps.Add(headers[index].Name);
					else
						dependents.Add(headers[index].Name);
				}
			}
			
			if (deviceMaps.Count > 0)
			{
				string[] deviceMapNames = new string[deviceMaps.Count];
				deviceMaps.CopyTo(deviceMapNames, 0);
				PlanNode node = Compiler.Compile(program.Plan, program.Catalog.EmitDropStatement(program.CatalogDeviceSession, deviceMapNames, String.Empty, false, true, true, true));
				DropOperatorNode.MarkOwnerIsChanging(node);
				node.Execute(program);
			}
						
			if (dependents.Count > 0)
			{
				string[] dependentNames = new string[dependents.Count];
				dependents.CopyTo(dependentNames, 0);
				PlanNode node = Compiler.Compile(program.Plan, program.Catalog.EmitDropStatement(program.CatalogDeviceSession, dependentNames, String.Empty, false, true, true, true));
				DropOperatorNode.MarkOwnerIsChanging(node);
				node.Execute(program);
			}
		}
		
		protected void DropGeneratedSorts(Program program, Schema.Object objectValue)
		{
			List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(objectValue.ID, false);
			List<string> dependents = new List<string>();
			for (int index = 0; index < headers.Count; index++)
			{
				if ((headers[index].IsATObject || headers[index].IsSessionObject || headers[index].IsGenerated) && (headers[index].ObjectType == "Sort"))
					dependents.Add(headers[index].Name);
			}
						
			if (dependents.Count > 0)
			{
				string[] dependentNames = new string[dependents.Count];
				dependents.CopyTo(dependentNames, 0);
				Compiler.Compile(program.Plan, program.Catalog.EmitDropStatement(program.CatalogDeviceSession, dependentNames, String.Empty, false, true, false, true)).Execute(program);
			}
		}
		
		protected void CheckNoDependents(Program program, Schema.Object objectValue)
		{
			if (!program.ServerProcess.IsLoading())
			{
				List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(objectValue.ID, false);
				List<string> dependents = new List<string>();
				for (int index = 0; index < headers.Count; index++)
				{
					dependents.Add(headers[index].Description);
					if (dependents.Count >= 5)
						break;
				}

				if (dependents.Count > 0)
					throw new CompilerException(CompilerException.Codes.ObjectHasDependents, objectValue.Name, ExceptionUtility.StringsToCommaList(dependents));
			}
		}
		
		protected void CheckNoBaseTableVarDependents(Program program, Schema.Object objectValue)
		{
			if (!program.ServerProcess.IsLoading())
			{
				List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(objectValue.ID, false);
				List<string> baseTableVarDependents = new List<string>();
				for (int index = 0; index < headers.Count; index++)
				{
					Schema.DependentObjectHeader header = headers[index];
					if (header.ObjectType == "BaseTableVar")
					{
						baseTableVarDependents.Add(header.Description);
						if (baseTableVarDependents.Count >= 5)
							break;
					}
				}

				if (baseTableVarDependents.Count > 0)
					throw new CompilerException(CompilerException.Codes.ObjectHasDependents, objectValue.Name, ExceptionUtility.StringsToCommaList(baseTableVarDependents));
			}
		}

		protected void CheckNoOperatorDependents(Program program, Schema.Object objectValue)
		{
			if (!program.ServerProcess.IsLoading())
			{
				List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(objectValue.ID, false);
				List<string> operatorDependents = new List<string>();
				for (int index = 0; index < headers.Count; index++)
				{
					Schema.DependentObjectHeader header = headers[index];
					if ((header.ObjectType == "Operator") || (header.ObjectType == "AggregateOperator"))
					{
						operatorDependents.Add(header.Description);
						if (operatorDependents.Count >= 5)
							break;
					}
				}

				if (operatorDependents.Count > 0)
					throw new CompilerException(CompilerException.Codes.ObjectHasDependents, objectValue.Name, ExceptionUtility.StringsToCommaList(operatorDependents));
			}
		}
	}
	
	public abstract class CreateObjectNode : DDLNode {}
	
	public abstract class CreateTableVarBaseNode : CreateObjectNode
	{
		public abstract Schema.TableVar TableVar { get; }

		public Schema.TableVar GetTableVar()
		{
			return TableVar;
		}
	}

	public abstract class CreateTableVarNode : CreateTableVarBaseNode { }
	
    public class CreateTableNode : CreateTableVarNode
    {
		public CreateTableNode() : base(){}
		public CreateTableNode(Schema.BaseTableVar table) : base()
		{
			_table = table;
			//_device = _table.Device;
			//_deviceSupported = false;
		}
		
		// Table
		protected Schema.BaseTableVar _table;
		public Schema.BaseTableVar Table
		{
			get { return _table; }
			set { _table = value; }
		}
		
		public override Schema.TableVar TableVar { get { return _table; } }
		
		public override void DeterminePotentialDevice(Plan plan)
		{
			_potentialDevice = _table.Device;
		}

		public override void DetermineDevice(Plan plan)
		{
			base.DetermineDevice(plan);
			DeviceSupported = false;
		}

		public override void BindToProcess(Plan plan)
		{
			if (_device != null)
				plan.CheckRight(_device.GetRight(Schema.RightNames.CreateStore));
			plan.CheckRight(Schema.RightNames.CreateTable);
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.CreateTable(_table);
			return null;
		}
    }
    
    public class CreateViewNode : CreateTableVarNode
    {
		// View
		protected Schema.DerivedTableVar _view;
		public Schema.DerivedTableVar View
		{
			get { return _view; }
			set { _view = value; }
		}
		
		public override Schema.TableVar TableVar { get { return _view; } }
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateView);
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			if (_view.InvocationExpression == null)
				Error.Fail("Derived table variable invocation expression reference is null");
				
			program.CatalogDeviceSession.CreateView(_view);
			return null;
		}

		protected override void WritePlanAttributes(System.Xml.XmlWriter writer)
		{
			base.WritePlanAttributes(writer);
			#if USEORIGINALEXPRESSION
			AWriter.WriteAttributeString("Expression", new D4TextEmitter().Emit(FView.OriginalExpression));
			#else
			writer.WriteAttributeString("Expression", new D4TextEmitter().Emit(_view.InvocationExpression));
			#endif
		}
    }
    
    /*
		The following create scalar type statement
		
			create type System.String
			{
				representation System.String
				{
					AsString : System.String
				}
			};
			
		Will create the following operators to manipulate values of this type:
		
			operator System.String(AAsString: System.String): System.String; // default selector
			operator System.String.GetAsString(AValue: System.String): System.String; // AsString get accessor
			operator System.String.SetAsString(AValue: System.String; AAsString: System.String): System.String; // AsString set accessor
    */
    
    public class CreateConversionNode : DDLNode
    {
		public CreateConversionNode(Schema.Conversion conversion) : base()
		{
			Conversion = conversion;
		}
		
		public Schema.Conversion Conversion;
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.CreateConversion(Conversion);
			// NOTE: flushes every cached plan (also for the sibling bumps in DropConversionNode and CreateOperatorNode), measured as no slower for library registration; if a workload mixing these DDL statements with repeated statements shows plan-cache churn, invalidate only plans that traced a path through these types or resolved the affected operator name.
			program.Catalog.UpdatePlanCacheTimeStamp();
			return null;
		}
    }
    
    public class DropConversionNode : DropObjectNode
    {
		public Schema.ScalarType SourceScalarType;
		public Schema.ScalarType TargetScalarType;
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				foreach (Schema.Conversion conversion in SourceScalarType.ImplicitConversions)
					if (conversion.TargetScalarType.Equals(TargetScalarType))
					{
						CheckNotSystem(program, conversion);
						DropGeneratedSorts(program, conversion);
						CheckNoDependents(program, conversion);
						
						program.CatalogDeviceSession.DropConversion(conversion);
						program.Catalog.UpdatePlanCacheTimeStamp();
						break;
					}
				
			}
			return null;
		}
    }
    
    public class CreateSortNode : DDLNode
    {
		private Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}
		
		private Schema.Sort _sort;
		public Schema.Sort Sort
		{
			get { return _sort; }
			set { _sort = value; }
		}
		
		private bool _isUnique;
		public bool IsUnique
		{
			get { return _isUnique; }
			set { _isUnique = value; }
		}

		private bool _isEquality;
		public bool IsEquality
		{
			get { return _isEquality; }
			set { _isEquality = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				program.CatalogDeviceSession.CreateSort(_sort);
				program.CatalogDeviceSession.AttachSort(_scalarType, _sort, _isUnique, _isEquality);
				program.CatalogDeviceSession.UpdateCatalogObject(_scalarType);
				// As in AlterSortNode: compiling resolves a scalar type's sort into the plan's order and key columns, so a plan
				// compiled before this statement goes on comparing with the sort this one displaces - where the type had no sort of
				// its own, the generated unique sort GetSort falls back to. Not in a loading context: there the compiler is executing
				// this node itself to fill in a type's missing unique or equality sort (Compiler.GetUniqueSort, GetEqualitySort), or
				// the catalog is loading a stored one, and neither can displace an answer an earlier plan captured - the first sort a
				// type gets is the one every plan compiled before it resolved to as well.
				if (!program.ServerProcess.InLoadingContext())
					program.Catalog.UpdatePlanCacheTimeStamp();
				return null;
			}
		}
    }
    
    public class AlterSortNode : DDLNode
    {
		private Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}
		
		private Schema.Sort _sort;
		public Schema.Sort Sort
		{
			get { return _sort; }
			set { _sort = value; }
		}

		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				if (_scalarType.Sort != null)
				{
					Schema.Sort sort = _scalarType.Sort;
					program.CatalogDeviceSession.DetachSort(_scalarType, sort, false, false);
					program.CatalogDeviceSession.DropSort(sort);
				}
				program.CatalogDeviceSession.CreateSort(_sort);
				program.CatalogDeviceSession.AttachSort(_scalarType, _sort, false, false);
				program.CatalogDeviceSession.UpdateCatalogObject(_scalarType);
				// Compiling resolves a scalar type's sort and keeps it in the plan's order and key columns (Compiler.GetSort and
				// GetUniqueSort, assigned to column.Sort and orderColumn.Sort), so without this a plan compiled before this
				// statement goes on comparing values with the sort this one replaced.
				program.Catalog.UpdatePlanCacheTimeStamp();
				return null;
			}
		}
    }
    
    public class DropSortNode : DropObjectNode
    {
		private Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}
		
		private bool _isUnique;
		public bool IsUnique
		{
			get { return _isUnique; }
			set { _isUnique = value; }
		}
		
		private bool _isEquality;
		public bool IsEquality
		{
			get { return _isEquality; }
			set { _isEquality = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				Schema.Sort sort = _isEquality ? _scalarType.EqualitySort : (_isUnique ? _scalarType.UniqueSort : _scalarType.Sort);
				if (sort != null)
				{
					CheckNotSystem(program, sort);
					CheckNoDependents(program, sort);
					
					program.CatalogDeviceSession.DetachSort(_scalarType, sort, _isUnique, _isEquality);
					program.CatalogDeviceSession.DropSort(sort);
				}
				program.CatalogDeviceSession.UpdateCatalogObject(_scalarType);
				// As in AlterSortNode, for the sort this statement removes; and as in DropDeviceNode, for the cached create sort
				// plan, which holds the Schema.Sort the compiler built and would otherwise re-attach the one just dropped.
				program.Catalog.UpdatePlanCacheTimeStamp();
				return null;
			}
		}
    }
    
    public class CreateRoleNode : DDLNode
    {
		private Schema.Role _role;
		public Schema.Role Role
		{
			get { return _role; }
			set { _role = value; }
		}

		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.InsertRole(_role);
			return null;
		}
    }
    
    public class AlterRoleNode : AlterNode
    {
		private Schema.Role _role;
		public Schema.Role Role
		{
			get { return _role; }
			set { _role = value; }
		}
		
		private AlterRoleStatement _statement;
		public AlterRoleStatement Statement
		{
			get { return _statement; }
			set { _statement = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.AlterMetaData(_role, _statement.AlterMetaData);
			program.CatalogDeviceSession.UpdateCatalogObject(_role);
			return null;
		}
    }
    
    public class DropRoleNode : DropObjectNode
    {
		private Schema.Role _role;
		public Schema.Role Role
		{
			get { return _role; }
			set { _role = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.DeleteRole(_role);
			// As in DropDeviceNode: a cached create role plan holds the Schema.Role the compiler built, so without this the next
			// run of that text re-registers the role just dropped, with its object ID and its altered metadata.
			program.Catalog.UpdatePlanCacheTimeStamp();
			return null;
		}
    }
    
    public class CreateRightNode : DDLNode
    {
		private string _rightName;
		public string RightName
		{
			get { return _rightName; }
			set { _rightName = value; }
		}

		public static void CreateRight(Program program, string rightName, string userID)
		{
			Schema.User user = program.CatalogDeviceSession.ResolveUser(userID);
			if (user.ID != program.Plan.User.ID)
				program.Plan.CheckRight(Schema.RightNames.AlterUser);
			
			if (program.CatalogDeviceSession.RightExists(rightName))
				throw new Schema.SchemaException(Schema.SchemaException.Codes.DuplicateRightName, rightName);
				
			program.CatalogDeviceSession.InsertRight(rightName, user.ID);
		}

		public override object InternalExecute(Program program)
		{
			CreateRight(program, _rightName, program.User.ID);
			return null;
		}
    }
    
    public class DropRightNode : DDLNode
    {
		private string _rightName;
		public string RightName
		{
			get { return _rightName; }
			set { _rightName = value; }
		}

		public static void DropRight(Program program, string rightName)
		{
			Schema.Right right = program.CatalogDeviceSession.ResolveRight(rightName);
			if (right.OwnerID != program.Plan.User.ID)
				if ((right.OwnerID == Server.Engine.SystemUserID) || (program.Plan.User.ID != Server.Engine.AdminUserID))
					throw new ServerException(ServerException.Codes.UnauthorizedUser, ErrorSeverity.Environment, program.Plan.User.ID);
			if (right.IsGenerated)
				throw new ServerException(ServerException.Codes.CannotDropGeneratedRight, right.Name);
				
			program.CatalogDeviceSession.DeleteRight(rightName);
		}
		
		public override object InternalExecute(Program program)
		{
			DropRight(program, _rightName);
			return null;
		}
    }

    public class CreateScalarTypeNode : CreateObjectNode
    {
		// ScalarType
		protected Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}

		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateType);

			if ((_scalarType.ClassDefinition != null) && !_scalarType.IsDefaultConveyor)
				plan.CheckRight(Schema.RightNames.HostImplementation);

			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.CreateScalarType(_scalarType);
			return null;
		}
    }
    
    public class CreateOperatorNode : CreateObjectNode
    {
		public CreateOperatorNode() : base(){}
		public CreateOperatorNode(Schema.Operator operatorValue) : base()
		{
			_createOperator = operatorValue;
		}
		
		// Operator
		protected Schema.Operator _createOperator;
		public Schema.Operator CreateOperator
		{
			get { return _createOperator; }
			set { _createOperator = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateOperator);
			
			// Only check host implementation rights for non-generated operators
			if (!_createOperator.IsGenerated)
			{
				Schema.AggregateOperator aggregateOperator = _createOperator as Schema.AggregateOperator;
				if (aggregateOperator != null)
				{
					if (aggregateOperator.Initialization.ClassDefinition != null)
						plan.CheckRight(Schema.RightNames.HostImplementation);

					if (aggregateOperator.Aggregation.ClassDefinition != null)
						plan.CheckRight(Schema.RightNames.HostImplementation);

					if (aggregateOperator.Finalization.ClassDefinition != null)
						plan.CheckRight(Schema.RightNames.HostImplementation);
				}
				else
				{
					if (_createOperator.Block.ClassDefinition != null)
						plan.CheckRight(Schema.RightNames.HostImplementation);
				}
			}

			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.CreateOperator(_createOperator);
			program.Catalog.UpdatePlanCacheTimeStamp();
			return null;
		}
    }
    
    public class CreateConstraintNode : CreateObjectNode
    {		
		protected Schema.CatalogConstraint _constraint;
		public Schema.CatalogConstraint Constraint
		{
			get { return _constraint; }
			set { _constraint = value; }
		}
		
		// For each retrieve in the constraint,
		//		add the constraint to the list of catalog constraints to be checked
		//		when the table being retrieved is affected.
		public static void AttachConstraint(Schema.CatalogConstraint constraint, PlanNode node)
		{
			BaseTableVarNode baseTableVarNode = node as BaseTableVarNode;
			if ((baseTableVarNode != null) && !baseTableVarNode.TableVar.CatalogConstraints.ContainsName(constraint.Name))
				baseTableVarNode.TableVar.CatalogConstraints.Add(constraint);
			else
			{
				foreach (PlanNode localNode in node.Nodes)
					AttachConstraint(constraint, localNode);
			}
		}
		
		public static void DetachConstraint(Schema.CatalogConstraint constraint, PlanNode node)
		{
			BaseTableVarNode baseTableVarNode = node as BaseTableVarNode;
			if (baseTableVarNode != null)
				baseTableVarNode.TableVar.CatalogConstraints.SafeRemove(constraint);
			else
			{
				foreach (PlanNode localNode in node.Nodes)
					DetachConstraint(constraint, localNode);
			}
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateConstraint);
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			if (_constraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
			{
				object objectValue;

				try
				{
					objectValue = _constraint.Node.Execute(program);
				}
				catch (Exception E)
				{
					throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, _constraint.Name);
				}
				
				if ((objectValue != null) && !(bool)objectValue)
					throw new RuntimeException(RuntimeException.Codes.ConstraintViolation, _constraint.Name);
			}
			
			program.CatalogDeviceSession.CreateConstraint(_constraint);
			return null;
		}
    }
    
    public class CreateReferenceNode : CreateObjectNode
    {		
		public CreateReferenceNode() : base(){}
		public CreateReferenceNode(Schema.Reference reference) : base()
		{
			_reference = reference;
		}
		
		protected Schema.Reference _reference;
		public Schema.Reference Reference
		{
			get { return _reference; }
			set { _reference = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateReference);
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			// Validate the catalog level enforcement constraint
			if (!program.ServerProcess.ServerSession.Server.IsEngine && _reference.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
			{
				object objectValue;

				try
				{
					objectValue = _reference.CatalogConstraint.Node.Execute(program);
				}
				catch (Exception E)
				{
					throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, _reference.Name);
				}
				
				if ((objectValue != null) && !(bool)objectValue)
					throw new RuntimeException(RuntimeException.Codes.ReferenceConstraintViolation, _reference.Name);
			}
			
			program.CatalogDeviceSession.CreateReference(_reference);
			program.Catalog.UpdatePlanCacheTimeStamp();
			program.Catalog.UpdateDerivationTimeStamp();
			
			return null;
		}
    }

    public class CreateServerNode : CreateObjectNode
    {
		protected Schema.ServerLink _serverLink;
		public Schema.ServerLink ServerLink
		{
			get { return _serverLink; }
			set { _serverLink = value; }
		}

		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateServer);
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			_serverLink.ApplyMetaData();
			program.CatalogDeviceSession.InsertCatalogObject(_serverLink);
			return null;
		}
    }
    
    public class CreateDeviceNode : CreateObjectNode
    {
		private Schema.Device _newDevice;
		public Schema.Device NewDevice
		{
			get { return _newDevice; }
			set { _newDevice = value; }
		}

		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(Schema.RightNames.CreateDevice);
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			program.CatalogDeviceSession.CreateDevice(_newDevice);
			return null;
		}
    }
    
    public class CreateEventHandlerNode : CreateObjectNode
    {
		private Schema.EventHandler _eventHandler;
		public Schema.EventHandler EventHandler
		{
			get { return _eventHandler; }
			set { _eventHandler = value; }
		}
		
		private Schema.Object _eventSource;
		public Schema.Object EventSource
		{
			get { return _eventSource; }
			set { _eventSource = value; }
		}
		
		private int _eventSourceColumnIndex = -1;
		public int EventSourceColumnIndex
		{
			get { return _eventSourceColumnIndex; }
			set { _eventSourceColumnIndex = value; }
		}

		private List<string> _beforeOperatorNames;
		public List<string> BeforeOperatorNames
		{
			get { return _beforeOperatorNames; }
			set { _beforeOperatorNames = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			Schema.TableVar tableVar = _eventSource as Schema.TableVar;
			if ((tableVar != null) && (!program.ServerProcess.InLoadingContext()))
				program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, tableVar);
			program.CatalogDeviceSession.CreateEventHandler(_eventHandler, _eventSource, _eventSourceColumnIndex, _beforeOperatorNames);
			// The attach is the arm this defect was measured on: a client that had prepared the statement text before it went
			// on answering the proposal itself, out of a copy with no handler, so the handler never ran for that user.
			InvalidateCachesForHandlerChange(program, "attach", _eventHandler, _eventSource);
			return null;
		}
    }
    
    public class AlterEventHandlerNode : DDLNode
    {
		public AlterEventHandlerNode() : base(){}
		public AlterEventHandlerNode(Schema.EventHandler eventHandler, Schema.Object eventSource, int eventSourceColumnIndex) : base()
		{
			_eventHandler = eventHandler;
			_eventSource = eventSource;
			_eventSourceColumnIndex = eventSourceColumnIndex;
		}
		
		private Schema.EventHandler _eventHandler;
		public Schema.EventHandler EventHandler
		{
			get { return _eventHandler; }
			set { _eventHandler = value; }
		}
		
		private Schema.Object _eventSource;
		public Schema.Object EventSource
		{
			get { return _eventSource; }
			set { _eventSource = value; }
		}
		
		private int _eventSourceColumnIndex = -1;
		public int EventSourceColumnIndex
		{
			get { return _eventSourceColumnIndex; }
			set { _eventSourceColumnIndex = value; }
		}

		private List<string> _beforeOperatorNames;
		public List<string> BeforeOperatorNames
		{
			get { return _beforeOperatorNames; }
			set { _beforeOperatorNames = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			Schema.TableVar tableVar = _eventSource as Schema.TableVar;
			if ((tableVar != null) && (!program.ServerProcess.InLoadingContext()))
				program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, tableVar);
			program.CatalogDeviceSession.AlterEventHandler(_eventHandler, _eventSource, _eventSourceColumnIndex, _beforeOperatorNames);
			program.CatalogDeviceSession.UpdateCatalogObject(_eventHandler);
			// NOTE: conservative, and known to be so. `invoke` only reorders the handlers of one event, and nothing a client is
			// told can differ afterwards: each DAE.Is*Remotable answer is an and-reduction over the handlers of that event
			// (Schema.TableVar.DetermineRemotable, Schema.TableVarColumn.SetIsChangeRemotable and siblings) and each Should*
			// flag an or-reduction over the same set, so recomputing them over a reordered list - which
			// CatalogDeviceSession.MoveEventHandler does - gives back what was there. The firing order a reorder does change
			// is read live from the catalog as the modification runs, by the server, for a client and a local caller alike
			// (TableNode.ExecuteChangeHandlers and siblings), and EventHandlers.d4's TestFiringSequence covers it. The bump
			// is here so that the three statements that change a handler list behave alike, which is the asymmetry this
			// defect was; if its cost ever matters it is the one of the three that can go.
			InvalidateCachesForHandlerChange(program, "invoke", _eventHandler, _eventSource);
			return null;
		}
    }
    
    public class DropEventHandlerNode : DDLNode
    {
		public DropEventHandlerNode() : base(){}
		public DropEventHandlerNode(Schema.EventHandler eventHandler, Schema.Object eventSource, int eventSourceColumnIndex) : base()
		{
			_eventHandler = eventHandler;
			_eventSource = eventSource;
			_eventSourceColumnIndex = eventSourceColumnIndex;
		}
		
		private Schema.EventHandler _eventHandler;
		public Schema.EventHandler EventHandler
		{
			get { return _eventHandler; }
			set { _eventHandler = value; }
		}
		
		private Schema.Object _eventSource;
		public Schema.Object EventSource
		{
			get { return _eventSource; }
			set { _eventSource = value; }
		}
		
		private int _eventSourceColumnIndex = -1;
		public int EventSourceColumnIndex
		{
			get { return _eventSourceColumnIndex; }
			set { _eventSourceColumnIndex = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			Schema.TableVar tableVar = _eventSource as Schema.TableVar;
			if ((tableVar != null) && (!program.ServerProcess.InLoadingContext()))
				program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, tableVar);

			if (_eventHandler.IsDeferred)
				program.ServerProcess.ServerSession.Server.RemoveDeferredHandlers(_eventHandler);

			program.CatalogDeviceSession.DropEventHandler(_eventHandler, _eventSource, _eventSourceColumnIndex);

			// This one has a second, older reason of its own, which is why its bump predates the other two: as in DropDeviceNode,
			// a cached create handler plan holds the Schema.EventHandler the compiler built, so without the plan-cache bump the
			// next run of that create text re-attaches the handler just dropped.
			InvalidateCachesForHandlerChange(program, "detach", _eventHandler, _eventSource);
			return null;
		}
    }
    
    public abstract class AlterNode : DDLNode
    {
		protected virtual Schema.Object FindObject(Plan plan, string objectName)
		{
			return Compiler.ResolveCatalogIdentifier(plan, objectName, true);
		}

		public static void AlterMetaData(Schema.Object objectValue, AlterMetaData alterMetaData)
		{
			AlterMetaData(objectValue, alterMetaData, false);
		}
		
		public static void AlterMetaData(Schema.Object objectValue, AlterMetaData alterMetaData, bool optimistic)
		{
			if (alterMetaData != null)
			{
				if (objectValue.MetaData == null)
					objectValue.MetaData = new MetaData();
					
				if (optimistic)
				{
					objectValue.MetaData.Tags.SafeRemoveRange(alterMetaData.DropTags);
					objectValue.MetaData.Tags.AddOrUpdateRange(alterMetaData.AlterTags);
					objectValue.MetaData.Tags.AddOrUpdateRange(alterMetaData.CreateTags);
				}
				else
				{
					objectValue.MetaData.Tags.RemoveRange(alterMetaData.DropTags);
					objectValue.MetaData.Tags.UpdateRange(alterMetaData.AlterTags);
					objectValue.MetaData.Tags.AddRange(alterMetaData.CreateTags);
				}
			}
		}
		
		public static void AlterClassDefinition(ClassDefinition classDefinition, AlterClassDefinition alterClassDefinition)
		{
			AlterClassDefinition(classDefinition, alterClassDefinition, null);
		}
		
		public static void AlterClassDefinition(ClassDefinition classDefinition, AlterClassDefinition alterClassDefinition, object instance)
		{
			if (alterClassDefinition != null)
			{
				if (alterClassDefinition.ClassName != String.Empty)
				{
					if (instance != null)
						throw new RuntimeException(RuntimeException.Codes.UnimplementedAlterCommand, String.Format("Class name for objects of type {0}", instance.GetType().Name));

					classDefinition.ClassName = alterClassDefinition.ClassName;
				}
					
				// A drop is refused outright where the definition has a live instance, because the attribute's value has already been
				// applied to that instance as a property and removing the attribute leaves no value to put the property back to: the
				// running object would go on enforcing a setting the catalog no longer holds, until the server was restarted. The
				// refusal is before every loop below, so a statement mixing a drop with creates or alters changes neither the definition
				// nor the instance and there is nothing for CatalogDeviceSession's alter-class instruction to undo.
				// NOTE: accepted tradeoff - every caller in this repository passes a Schema.Device, a Schema.DeviceScalarType or a
				// Schema.DeviceOperator, so the fallback below that names the type where there is no object name reads as
				// MemoryDevice "MemoryDevice" and is reachable only from a custom C# extension calling this method with something
				// else. Kept rather than given a message of its own, which nothing here could exercise; revisit if a caller inside
				// the engine ever passes an instance that is not a Schema.Object.
				if ((instance != null) && (alterClassDefinition.DropAttributes.Count > 0))
				{
					Schema.Object instanceObject = instance as Schema.Object;
					throw new RuntimeException
					(
						RuntimeException.Codes.ClassAttributeCannotBeDropped,
						alterClassDefinition.DropAttributes[0].AttributeName,
						instance.GetType().Name,
						instanceObject == null ? instance.GetType().Name : instanceObject.Name
					);
				}

				// Reached only for a definition with no live instance, the refusal above having taken the rest. The attribute is read
				// through the indexer, which raises ClassAttributeNotFound for a name this definition does not carry - the same error the
				// alter arm below raises for it - so a removal that tolerated a missing name would put the old array failure back. A
				// statement whose later drop fails is undone by CatalogDeviceSession's alter-class instruction.
				foreach (ClassAttributeDefinition attributeDefinition in alterClassDefinition.DropAttributes)
					classDefinition.Attributes.Remove(classDefinition.Attributes[attributeDefinition.AttributeName]);
					
				foreach (ClassAttributeDefinition attributeDefinition in alterClassDefinition.AlterAttributes)
				{
					if (instance != null)
						ClassLoader.SetProperty(instance, attributeDefinition.AttributeName, attributeDefinition.AttributeValue);
					
					classDefinition.Attributes[attributeDefinition.AttributeName].AttributeValue = attributeDefinition.AttributeValue;
				}
					
				foreach (ClassAttributeDefinition attributeDefinition in alterClassDefinition.CreateAttributes)
				{
					if (instance != null)
						ClassLoader.SetProperty(instance, attributeDefinition.AttributeName, attributeDefinition.AttributeValue);

					// A clone, because the live definition's attributes belong to the catalog object: the alter loop above writes a new
					// value straight into them, and a statement the caller may run again - one the plan cache kept, or a plan the caller
					// prepared and executes twice - must still carry the value it was written with.
					classDefinition.Attributes.Add(attributeDefinition.Clone());
				}
			}
		}
    }
    
    public abstract class AlterTableVarNode : AlterNode
    {		
		// AlterTableVarStatement
		protected AlterTableVarStatement _alterTableVarStatement;
		public virtual AlterTableVarStatement AlterTableVarStatement
		{
			get { return _alterTableVarStatement; }
			set { _alterTableVarStatement = value; }
		}
		
		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		protected void DropKeys(Plan plan, Program program, Schema.TableVar tableVar, DropKeyDefinitions dropKeys)
		{
			if (dropKeys.Count > 0)
				CheckNoDependents(program, tableVar);

			foreach (DropKeyDefinition keyDefinition in dropKeys)
			{
				Schema.Key oldKey = Compiler.FindKey(plan, tableVar, keyDefinition);

				if (oldKey.IsInherited)
					throw new CompilerException(CompilerException.Codes.InheritedObject, oldKey.Name);
				
				plan.CatalogDeviceSession.DropKey(tableVar, oldKey);
			}
		}
		
		protected void AlterKeys(Plan plan, Program program, Schema.TableVar tableVar, AlterKeyDefinitions alterKeys)
		{
			foreach (AlterKeyDefinition keyDefinition in alterKeys)
			{
				Schema.Key oldKey = Compiler.FindKey(plan, tableVar, keyDefinition);
					
				program.CatalogDeviceSession.AlterMetaData(oldKey, keyDefinition.AlterMetaData);
			}
		}

		protected void CreateKeys(Plan plan, Program program, Schema.TableVar tableVar, KeyDefinitions createKeys)
		{
			foreach (KeyDefinition keyDefinition in createKeys)
			{
				Schema.Key newKey = Compiler.CompileKeyDefinition(plan, tableVar, keyDefinition);
				if (!tableVar.Keys.Contains(newKey))
				{
					if (newKey.Enforced)
						newKey.Constraint = CompileKeyConstraint(plan, program, tableVar, newKey, true);
					program.CatalogDeviceSession.CreateKey(tableVar, newKey);
				}
				else
					throw new Schema.SchemaException(Schema.SchemaException.Codes.DuplicateObjectName, newKey.Name);
			}
		}
		
		/// <summary>Compiles the transition constraint that polices a key and points the key at it, first checking the rows the
		/// table already holds where <paramref name="validateRows"/> asks for it.</summary>
		/// <remarks>
		/// <para>
		/// The table is pushed as the plan's creation object for the compilation and for nothing else. Compiler.CompileKeyConstraint
		/// ends by attaching the constraint's dependencies to whatever object the plan has pushed, and attaching nothing is what
		/// Plan.AttachDependency does where none is - which left the table stored with a definition its own dependency record could
		/// not recompile, and so unreadable from the next server start on.
		/// </para>
		/// <para>
		/// The row check is deliberately outside that push: its plan answers once and is thrown away, and with the table pushed
		/// every operator of the Count(T over { key columns }) = Count(T) it is built from would become a permanent dependency of
		/// the table. Measured 2026-12-14 with the push covering both: 18 dependencies where the same table written with the key
		/// declared from the start records 12.
		/// </para>
		/// </remarks>
		protected Schema.TransitionConstraint CompileKeyConstraint(Plan plan, Program program, Schema.TableVar tableVar, Schema.Key key, bool validateRows)
		{
			if (validateRows)
				Compiler.CompileCatalogConstraintForKey(plan, tableVar, key).Validate(program);

			plan.PushCreationObject(tableVar);
			try
			{
				return Compiler.CompileKeyConstraint(plan, tableVar, key);
			}
			finally
			{
				plan.PopCreationObject();
			}
		}
		
		protected void DropOrders(Plan plan, Program program, Schema.TableVar tableVar, DropOrderDefinitions dropOrders)
		{
			if (dropOrders.Count > 0)
				CheckNoDependents(program, tableVar);

			foreach (DropOrderDefinition orderDefinition in dropOrders)
			{
				
				Schema.Order oldOrder = Compiler.FindOrder(plan, tableVar, orderDefinition);
				if (oldOrder.IsInherited)
					throw new CompilerException(CompilerException.Codes.InheritedObject, oldOrder.Name);
					
				program.CatalogDeviceSession.DropOrder(tableVar, oldOrder);
			}
		}
		
		protected void AlterOrders(Plan plan, Program program, Schema.TableVar tableVar, AlterOrderDefinitions alterOrders)
		{
			foreach (AlterOrderDefinition orderDefinition in alterOrders)
				program.CatalogDeviceSession.AlterMetaData(Compiler.FindOrder(plan, tableVar, orderDefinition), orderDefinition.AlterMetaData);
		}

		protected void CreateOrders(Plan plan, Program program, Schema.TableVar tableVar, OrderDefinitions createOrders)
		{
			foreach (OrderDefinition orderDefinition in createOrders)
			{
				Schema.Order newOrder;
				// Pushed for the compilation, as in CompileKeyConstraint above: an order column carries a sort, and
				// Compiler.CompileOrderColumnDefinitions records that sort - or, for a sort the writer defined, what its definition
				// is built from - as a dependency of whatever the plan has pushed. Without this an order added to a stored table
				// named a sort operator the table did not record, and the next server start could not recompile its definition.
				plan.PushCreationObject(tableVar);
				try
				{
					newOrder = Compiler.CompileOrderDefinition(plan, tableVar, orderDefinition, false);
				}
				finally
				{
					plan.PopCreationObject();
				}
				if (!tableVar.Orders.Contains(newOrder))
					program.CatalogDeviceSession.CreateOrder(tableVar, newOrder);
				else
					throw new Schema.SchemaException(Schema.SchemaException.Codes.DuplicateObjectName, newOrder.Name);
			}
		}

		/// <summary>The table's dependency list as it stands, for <see cref="RecordDependencyChange"/> to put back on a
		/// rollback.</summary>
		protected static Schema.ObjectList SnapshotDependencies(Schema.TableVar tableVar)
		{
			Schema.ObjectList dependencies = new Schema.ObjectList();
			if (tableVar.HasDependencies())
				tableVar.Dependencies.CopyTo(dependencies);
			return dependencies;
		}
		
		/// <summary>Records whatever the statement's compilations attached to the table, so that a rollback leaves its dependency
		/// list as the statement found it.</summary>
		/// <remarks>
		/// NOTE: called once the statement has finished, so a statement refused part-way through - <see cref="ValidateKeyOverExistingRows"/>
		/// is what refuses - leaves what its earlier compilations attached recorded against the table with nothing to take it off
		/// again. The same residue the NOTE in <see cref="ReDeriveKeys"/> describes, and harmless for the same reason: add-only
		/// cannot lose a dependency the stored definition needs, which is the failure that matters.
		/// </remarks>
		protected static void RecordDependencyChange(Program program, Schema.TableVar tableVar, Schema.ObjectList originalDependencies)
		{
			// The list is only ever added to here, so a count that has not moved is a list that has not moved.
			if ((tableVar.HasDependencies() ? tableVar.Dependencies.Count : 0) != originalDependencies.Count)
				program.CatalogDeviceSession.RecordAttachedDependencies(tableVar, originalDependencies);
		}
		
		/// <summary>Brings the table's key flags, key constraints and dependency record back into step with the definition the
		/// statement has just written.</summary>
		/// <remarks>
		/// <para>
		/// An alter statement rewrites the table's stored definition and, before this, re-derived nothing that definition needs.
		/// Two kinds of thing fell out of step. A key carries DAE.Enforced and DAE.IsSparse as tags the engine reads once, when
		/// the key is compiled (Compiler.CompileKeyDefinition), and then keeps as Schema.Key.Enforced and Schema.Key.IsSparse;
		/// AlterKeys writes the tag and touches neither field nor the key constraint the engine compiles from Enforced, so the
		/// tag and what the engine does disagreed until the next server start read the tag out of the stored definition and they
		/// swapped over. And a stored definition is recompiled against its recorded dependencies alone - the invariant
		/// docs/architecture/catalog-and-store.md states - so a definition that needs one operator more than the table records
		/// cannot be compiled at all, and every statement naming the table fails from the next server start for the life of the
		/// instance while its rows sit in the store with nothing able to reach them.
		/// </para>
		/// <para>
		/// Run once per statement, after its key, order and tag work and before the device is asked to bring its own storage into
		/// step, so that a flag changed here is one the device sees (NativeTable.AccessPaths reads both of them).
		/// </para>
		/// <para>
		/// NOTE: dependencies are added and never cleared, so switching a check off leaves the operators its constraint needed
		/// recorded and they cannot be dropped while the table exists. That is not new - drop key and drop order already leave
		/// exactly the same residue - and the alternative is recompiling the whole emitted definition in the middle of an alter.
		/// What add-only cannot do is lose a dependency, which is the failure that matters: nothing recompiled here is a column,
		/// a type, a default or a row constraint.
		/// </para>
		/// </remarks>
		/// <param name="clusteringOrderBefore">The order the table's rows were physically kept in before the statement's key and
		/// order work, from Compiler.FindClusteringOrder.</param>
		protected void ReDeriveKeys(Plan plan, Program program, Schema.TableVar tableVar, Schema.Order clusteringOrderBefore)
		{
			int count = tableVar.Keys.Count;
			bool[] enforced = new bool[count];
			bool[] isSparse = new bool[count];
			bool[] reSparsed = new bool[count];
			bool[] narrowed = new bool[count];
			for (int index = 0; index < count; index++)
			{
				Schema.Key key = tableVar.Keys[index];
				enforced[index] = key.Enforced;
				isSparse[index] = key.IsSparse;
				// An inherited key is the source table variable's and is policed there: Compiler.CompileTableVarKeyConstraints
				// compiles no constraint for one, so there is nothing of it to put in step here either.
				if (key.IsInherited)
					continue;

				// DAE.IsClustered beside the two below, because which key the rows are kept in is read from the tag every time
				// (Compiler.FindClusteringOrder) and the deprecated spelling is not read at all: measured 2026-12-14, alter key
				// ... alter tags { create Storage.IsClustered = "true" } left the table unreadable from the next server start -
				// "Unable to resolve operator reference \"iOrder\"" - because clustering moved only once the next start translated
				// the tag, by which time nothing recompiled the key constraints the move needs. An order carrying the deprecated
				// spelling needs nothing: measured the same way, a table whose declared order is tagged that way loads either way.
				Compiler.ProcessIsClusteredTag(plan, key.MetaData);

				// Compiler.GetEnforced and GetIsSparse rather than a plain read of the tag, because they also translate the
				// deprecated Storage.Enforced and Storage.IsSparse spellings - which an alter statement can have just written -
				// into the current ones. They edit the metadata to do so, and that edit is covered: the only place the old
				// spelling can be is what this statement's AlterMetaData wrote, which logged the whole collection as it was.
				enforced[index] = Compiler.GetEnforced(plan, key.MetaData);
				isSparse[index] = Compiler.GetIsSparse(plan, key.MetaData);
				reSparsed[index] = isSparse[index] != key.IsSparse;
				// Narrowed: the engine is being asked to police rows it was not policing - the key gains its constraint, or it
				// keeps one and stops ignoring the rows that carry a nil in its columns.
				narrowed[index] = enforced[index] && (!key.Enforced || (key.IsSparse && !isSparse[index]));
			}

			// An engine compiles no key constraint at all (Compiler.CompileCreateTableVarStatement), so there is none to put in
			// step and the work below would be adding what a create statement there does not. The flags are still re-derived.
			if (plan.IsEngine)
			{
				SetKeyFlags(program, tableVar, enforced, isSparse);
				return;
			}

			// The rows are checked before any flag moves, so that a statement the check refuses leaves the table described
			// exactly as it was: the key gains its constraint below, and this check is what decides whether it may. What keeps
			// the check from reading the table in the very key it is checking is ValidateKeyOverExistingRows taking that key
			// out where it can - see HasAnotherNonSparseKey for the one shape where it cannot, and why a blind check is sound
			// there - rather than the order of these statements: the compiler may read a table in any non-sparse key of it,
			// policed or not (Compiler.IsOrderUnique), and the rows that break such a key are exactly the ones that read cannot
			// buffer, SortTableBase.InternalOpen refusing the second row sharing a value. alter table ... create key has the
			// same ordering for the same reason: it checks the rows before the key is part of the table.
			for (int index = 0; index < count; index++)
				if (narrowed[index])
					ValidateKeyOverExistingRows(plan, program, tableVar, index, isSparse[index]);

			SetKeyFlags(program, tableVar, enforced, isSparse);

			// A key constraint is a restriction of the table in the key's columns, so which key the rows are physically kept in
			// decides whether the plan for it needs an order over the table. That is the one thing alter table ... alter tags
			// { create DAE.IsClustered = "true" } makes necessary while compiling nothing of its own, which is why re-deriving
			// here subsumes attaching dependencies at each compilation site. Asked after the flags have moved, because DAE.IsSparse
			// decides which keys are candidates (Compiler.FindClusteringKey).
			bool clusteringMoved = !clusteringOrderBefore.Equals(Compiler.FindClusteringOrder(plan, tableVar));

			for (int index = 0; index < count; index++)
			{
				Schema.Key key = tableVar.Keys[index];
				if (key.IsInherited)
					continue;

				if (!key.Enforced)
				{
					if (key.Constraint != null)
						program.CatalogDeviceSession.DropKeyConstraint(tableVar, key);
				}
				else if (key.Constraint == null)
					program.CatalogDeviceSession.SetKeyConstraint(tableVar, key, CompileKeyConstraint(plan, program, tableVar, key, false));
				else if (clusteringMoved || reSparsed[index])
				{
					// The constraint this key already has was compiled against a definition that has moved under it: a sparse key
					// and a strict one are policed by different expressions, and a clustering move changes the access path the
					// restriction is read through. Clearing it is what makes the compile re-derive.
					program.CatalogDeviceSession.DropKeyConstraint(tableVar, key);
					program.CatalogDeviceSession.SetKeyConstraint(tableVar, key, CompileKeyConstraint(plan, program, tableVar, key, false));
				}
			}
		}
		
		/// <summary>Puts each key's derived flags where <see cref="ReDeriveKeys"/> worked out they belong.</summary>
		private static void SetKeyFlags(Program program, Schema.TableVar tableVar, bool[] enforced, bool[] isSparse)
		{
			for (int index = 0; index < enforced.Length; index++)
			{
				Schema.Key key = tableVar.Keys[index];
				if ((key.Enforced != enforced[index]) || (key.IsSparse != isSparse[index]))
					program.CatalogDeviceSession.SetKeyFlags(key, enforced[index], isSparse[index]);
			}
		}
		
		/// <summary>Checks the rows the table already holds against a key that is about to be policed, or policed more strictly,
		/// and refuses the statement - naming the table and the key - where they break it.</summary>
		/// <remarks>
		/// <para>
		/// The key leaves the table variable for the length of the check and goes back at the position it held, where the table
		/// has another key the engine can keep its rows in - <see cref="HasAnotherNonSparseKey"/> is where it does not. The check is
		/// Count(T over { the key's columns }) = Count(T), and a projection onto the columns of a key the table variable claims
		/// is read as one result row per source row whatever the storage holds - so with the key in place the check cannot see a
		/// duplicate at all. Measured 2026-12-14 over two rows sharing a value: 2 against 2 with the key in place, 1 against 2
		/// with it out. alter table ... create key is honest for exactly this reason, its key not being part of the table yet,
		/// and taking the key out is what makes switching a check on the same question as creating it. The finally is what the
		/// rollback of this needs: nothing else records the removal, because nothing else may see it.
		/// </para>
		/// <para>
		/// NOTE: accepted tradeoff - another session compiling against this table while the check runs sees one key fewer, and the
		/// removal is not a logged instruction, so nothing but the finally puts it back. Weighed and kept: DDL and in-flight plans
		/// are unguarded against each other throughout this file - every AcquireCatalogLock call in Compiler.cs is commented out, as
		/// DDLNode.InternalBeforeExecute's own NOTE records - and one alter statement already leaves the table without a key between
		/// its DropKeys and its CreateKeys. Revisit with whatever introduces catalog locking, which would own this window too.
		/// </para>
		/// <para>
		/// NOTE: where the key being policed is the one the rows are kept in, the removal moves the physical ordering for the length
		/// of the check, so the read could in principle be planned against an access path the device does not keep. Measured
		/// 2026-12-14 on the in-memory device and not reachable there: it keys the clustered tree on the clustering key whether or
		/// not the engine polices it, so the two rows that would exercise the moved path cannot be inserted in the first place - they
		/// are refused by the tree itself (NativeTable.DuplicateKeyError, error 104241 naming the table and the key; it was the tree's
		/// own Internal Index Error when this was measured). A SQL device keeps no unique index for an unpoliced key
		/// and so can hold them; if one ever shows this, the check needs the ordering pinned rather than left to re-derive.
		/// </para>
		/// <para>
		/// The stand-in key carries the sparseness the key is about to have rather than the one it has, so that a key becoming
		/// strict is checked as a strict one. It enters no catalog - it is the argument of one compilation and is thrown away
		/// with the plan built from it - but it is numbered, because Schema.Key says to number a key wherever a plan is in reach.
		/// </para>
		/// </remarks>
		private static void ValidateKeyOverExistingRows(Plan plan, Program program, Schema.TableVar tableVar, int index, bool isSparse)
		{
			Schema.Key key = tableVar.Keys[index];
			Schema.Key standIn = new Schema.Key(plan.GetNextObjectID(), key.MetaData == null ? null : key.MetaData.Copy());
			foreach (Schema.TableVarColumn column in key.Columns)
				standIn.Columns.Add(column);
			standIn.IsSparse = isSparse;

			// Only where the table has another key the engine can keep its rows in - see HasAnotherNonSparseKey.
			bool takeTheKeyOut = HasAnotherNonSparseKey(tableVar, index);
			if (takeTheKeyOut)
				tableVar.Keys.RemoveAt(index);
			try
			{
				Compiler.CompileCatalogConstraintForKey(plan, tableVar, standIn).Validate(program);
			}
			finally
			{
				if (takeTheKeyOut)
					tableVar.Keys.Insert(index, key);
			}
		}
		
		/// <summary>Whether the table variable has a non-sparse key other than the one at <paramref name="index"/> - which is what
		/// decides whether that key can be taken out for the length of the row check.</summary>
		/// <remarks>
		/// <para>
		/// Taking out the table's only non-sparse key leaves a table variable no plan can read: the check's projection has to tell
		/// its own rows apart, and the order that needs is completed from the clustering key (Compiler.EnsureOrderUnique), which a
		/// table variable with no non-sparse key does not have. Measured 2026-12-14 with the key taken out regardless, over a table
		/// of one key tagged DAE.Enforced = "false" - the ordinary shape of a table whose device polices its own key, and the shape
		/// of Frontend.DocumentTypes - switching the check on failed with "Unable to determine a clustering order for table variable
		/// &lt;intermediate result&gt; because it has no non-sparse keys defined", over no rows at all.
		/// </para>
		/// <para>
		/// Leaving it in makes the check blind, as the remarks above describe, and that is sound for exactly this case: the key the
		/// rows are physically kept in is read from the key set whether or not the engine polices it (Compiler.FindClusteringKey),
		/// so a table whose only non-sparse key is this one has its rows kept in that key and its storage refuses a duplicate of its
		/// own accord. Measured the same day, two rows sharing A over create table T { A : Integer, B : Integer, key { A } tags
		/// { DAE.Enforced = "false" } } are refused on insert by that storage, with error 104241 naming the table and the key since
		/// name-the-key-a-duplicate-row-breaks and with the tree's own Internal Index Error when this was measured. A SQL device
		/// keeps no unique index for an unpoliced key and so can hold such rows, which leaves the check passing over data that
		/// breaks the key - the state a key declared that way from the start already leaves, and unmeasured here, no SQL device
		/// having been exercised by this work.
		/// </para>
		/// <para>
		/// A cover key over the table's other columns was tried in place of this and does not work: the check's read is then planned
		/// against an order over those columns, and the in-memory device refused it with Table "General.T" keeps no access path that
		/// can be read in order { A asc include nil, B asc include nil }.
		/// </para>
		/// </remarks>
		private static bool HasAnotherNonSparseKey(Schema.TableVar tableVar, int index)
		{
			for (int keyIndex = 0; keyIndex < tableVar.Keys.Count; keyIndex++)
				if ((keyIndex != index) && !tableVar.Keys[keyIndex].IsSparse)
					return true;
			return false;
		}
		
		protected void DropConstraints(Plan plan, Program program, Schema.TableVar tableVar, DropConstraintDefinitions dropConstraints)
		{
			foreach (DropConstraintDefinition constraintDefinition in dropConstraints)
			{
				Schema.TableVarConstraint constraint = tableVar.Constraints[constraintDefinition.ConstraintName];
					
				if (constraintDefinition.IsTransition && (!(constraint is Schema.TransitionConstraint)))
					throw new Schema.SchemaException(Schema.SchemaException.Codes.ConstraintIsNotTransitionConstraint, constraint.Name);
					
				if (!constraintDefinition.IsTransition && !(constraint is Schema.RowConstraint))
					throw new Schema.SchemaException(Schema.SchemaException.Codes.ConstraintIsTransitionConstraint, constraint.Name);
					
				program.CatalogDeviceSession.DropTableVarConstraint(tableVar, constraint);
			}
		}
		
		protected void ValidateConstraint(Plan plan, Program program, Schema.TableVar tableVar, Schema.TableVarConstraint constraint)
		{
			Schema.RowConstraint rowConstraint = constraint as Schema.RowConstraint;
			if (rowConstraint != null)
			{
				// Ensure that all data in the given table var satisfies the new constraint
				// if exists (table rename new where not (expression)) then raise
				var planNode = 
					Compiler.Compile
					(
						plan, 
						new UnaryExpression
						(
							Instructions.Exists, 
							new RestrictExpression
							(
								new IdentifierExpression(tableVar.Name), 
								new UnaryExpression(Instructions.Not, (Expression)rowConstraint.Node.EmitStatement(EmitMode.ForCopy))
							)
						)
					);

				object objectValue;
				try
				{
					objectValue = planNode.Execute(program);
				}
				catch (Exception E)
				{
					throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, constraint.Name);
				}
				
				if ((objectValue != null) && (bool)objectValue)
					throw new RuntimeException(RuntimeException.Codes.ConstraintViolation, constraint.Name);
			}
		}
		
		protected void AlterConstraints(Plan plan, Program program, Schema.TableVar tableVar, AlterConstraintDefinitions alterConstraints)
		{
			foreach (AlterConstraintDefinitionBase constraintDefinition in alterConstraints)
			{
				Schema.TableVarConstraint oldConstraint = tableVar.Constraints[constraintDefinition.ConstraintName];
				
				if (constraintDefinition is AlterConstraintDefinition)
				{
					if (!(oldConstraint is Schema.RowConstraint))
						throw new Schema.SchemaException(Schema.SchemaException.Codes.ConstraintIsTransitionConstraint, oldConstraint.Name);
						
					AlterConstraintDefinition alterConstraintDefinition = (AlterConstraintDefinition)constraintDefinition;

					if (alterConstraintDefinition.Expression != null)
					{
						ConstraintDefinition newConstraintDefinition = new ConstraintDefinition();
						newConstraintDefinition.ConstraintName = alterConstraintDefinition.ConstraintName;
						// A constraint written without tags has no MetaData at all, so the copy is guarded here as it is at
						// the sibling site, AlterColumnConstraints: unguarded, this threw NullReferenceException for every
						// alter of a constraint that carried no tags, which is how they are usually written.
						newConstraintDefinition.MetaData = oldConstraint.MetaData == null ? null : oldConstraint.MetaData.Copy();
						newConstraintDefinition.Expression = alterConstraintDefinition.Expression;
						Schema.TableVarConstraint newConstraint = Compiler.CompileTableVarConstraint(plan, tableVar, newConstraintDefinition);
							
						// Validate LNewConstraint
						if (newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
							ValidateConstraint(plan, program, tableVar, newConstraint);
							
						program.CatalogDeviceSession.DropTableVarConstraint(tableVar, oldConstraint);
						program.CatalogDeviceSession.CreateTableVarConstraint(tableVar, newConstraint);
						oldConstraint = newConstraint;
					}
				}
				else
				{
					if (!(oldConstraint is Schema.TransitionConstraint))
						throw new Schema.SchemaException(Schema.SchemaException.Codes.ConstraintIsNotTransitionConstraint, oldConstraint.Name);
						
					AlterTransitionConstraintDefinition alterConstraintDefinition = (AlterTransitionConstraintDefinition)constraintDefinition;

					if ((alterConstraintDefinition.OnInsert != null) || (alterConstraintDefinition.OnUpdate != null) || (alterConstraintDefinition.OnDelete != null))
					{
						Schema.TransitionConstraint oldTransitionConstraint = (Schema.TransitionConstraint)oldConstraint;
						
						// Compile the new constraint
						TransitionConstraintDefinition newConstraintDefinition = new TransitionConstraintDefinition();

						newConstraintDefinition.ConstraintName = alterConstraintDefinition.ConstraintName;
						newConstraintDefinition.MetaData = oldConstraint.MetaData == null ? null : oldConstraint.MetaData.Copy();

						if (alterConstraintDefinition.OnInsert is AlterTransitionConstraintDefinitionCreateItem)
						{
							if (oldTransitionConstraint.OnInsertNode != null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.InsertTransitionExists, oldTransitionConstraint.Name);
							newConstraintDefinition.OnInsertExpression = ((AlterTransitionConstraintDefinitionCreateItem)alterConstraintDefinition.OnInsert).Expression;
						}
						else if (alterConstraintDefinition.OnInsert is AlterTransitionConstraintDefinitionAlterItem)
						{
							if (oldTransitionConstraint.OnInsertNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoInsertTransition, oldTransitionConstraint.Name);
							newConstraintDefinition.OnInsertExpression = ((AlterTransitionConstraintDefinitionAlterItem)alterConstraintDefinition.OnInsert).Expression;
						}
						else if (alterConstraintDefinition.OnInsert is AlterTransitionConstraintDefinitionDropItem)
						{
							if (oldTransitionConstraint.OnInsertNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoInsertTransition, oldTransitionConstraint.Name);
						}
						
						if (alterConstraintDefinition.OnUpdate is AlterTransitionConstraintDefinitionCreateItem)
						{
							if (oldTransitionConstraint.OnUpdateNode != null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.UpdateTransitionExists, oldTransitionConstraint.Name);
							newConstraintDefinition.OnUpdateExpression = ((AlterTransitionConstraintDefinitionCreateItem)alterConstraintDefinition.OnUpdate).Expression;
						}
						else if (alterConstraintDefinition.OnUpdate is AlterTransitionConstraintDefinitionAlterItem)
						{
							if (oldTransitionConstraint.OnUpdateNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoUpdateTransition, oldTransitionConstraint.Name);
							newConstraintDefinition.OnUpdateExpression = ((AlterTransitionConstraintDefinitionAlterItem)alterConstraintDefinition.OnUpdate).Expression;
						}
						else if (alterConstraintDefinition.OnUpdate is AlterTransitionConstraintDefinitionDropItem)
						{
							if (oldTransitionConstraint.OnUpdateNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoUpdateTransition, oldTransitionConstraint.Name);
						}
						
						if (alterConstraintDefinition.OnDelete is AlterTransitionConstraintDefinitionCreateItem)
						{
							if (oldTransitionConstraint.OnDeleteNode != null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.DeleteTransitionExists, oldTransitionConstraint.Name);
							newConstraintDefinition.OnDeleteExpression = ((AlterTransitionConstraintDefinitionCreateItem)alterConstraintDefinition.OnDelete).Expression;
						}
						else if (alterConstraintDefinition.OnDelete is AlterTransitionConstraintDefinitionAlterItem)
						{
							if (oldTransitionConstraint.OnDeleteNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoDeleteTransition, oldTransitionConstraint.Name);
							newConstraintDefinition.OnDeleteExpression = ((AlterTransitionConstraintDefinitionAlterItem)alterConstraintDefinition.OnDelete).Expression;
						}
						else if (alterConstraintDefinition.OnDelete is AlterTransitionConstraintDefinitionDropItem)
						{
							if (oldTransitionConstraint.OnDeleteNode == null)
								throw new Schema.SchemaException(Schema.SchemaException.Codes.NoDeleteTransition, oldTransitionConstraint.Name);
						}
						
						Schema.TransitionConstraint newConstraint = (Schema.TransitionConstraint)Compiler.CompileTableVarConstraint(plan, tableVar, newConstraintDefinition);
							
						// Validate LNewConstraint
						if ((newConstraint.OnInsertNode != null) && newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
							ValidateConstraint(plan, program, tableVar, newConstraint);
							
						program.CatalogDeviceSession.DropTableVarConstraint(tableVar, oldTransitionConstraint);
						program.CatalogDeviceSession.CreateTableVarConstraint(tableVar, newConstraint);
						oldConstraint = newConstraint;
					}
				}
				
				program.CatalogDeviceSession.AlterMetaData(oldConstraint, constraintDefinition.AlterMetaData);
			}
		}
		
		protected void CreateConstraints(Plan plan, Program program, Schema.TableVar tableVar, CreateConstraintDefinitions createConstraints)
		{
			foreach (CreateConstraintDefinition constraintDefinition in createConstraints)
			{
				Schema.TableVarConstraint newConstraint = Compiler.CompileTableVarConstraint(program.Plan, tableVar, constraintDefinition);
				
				if (((newConstraint is Schema.RowConstraint) || (((Schema.TransitionConstraint)newConstraint).OnInsertNode != null)) && newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
					ValidateConstraint(plan, program, tableVar, newConstraint);
					
				program.CatalogDeviceSession.CreateTableVarConstraint(tableVar, newConstraint);
			}

			// The table derives a ShouldDefault/ShouldValidate/ShouldChange summary from its definition, and a row
			// constraint raises its validate flag; nothing else in this statement recomputes it, so without this a
			// committed create left the table claiming there was nothing to validate until the next compilation over
			// it happened to repair the flag. Found by CatalogRollbackSnapshotTest, whose undo path recomputes (see
			// CatalogDeviceSession.RedetermineRemotable) and so disagreed with the forward path. DetermineRemotable
			// rather than setting the flag, so the whole derived family is what a restart would compute; it walks the
			// columns, hence once after the loop and only when the statement created something.
			// NOTE: the read path now brings this summary up to date for itself, before every proposal
			// (Schema.TableVar.EnsureShouldCallProposables), so no proposal depends on this call any more. It stays because the
			// stored flags have two readers that are not proposals: ServerProcess.CopyDataType builds the remote client's copy
			// of the table variable from them at prepare time, and CatalogRollbackSnapshotTest compares them around a
			// rolled-back statement.
			// NOTE: on a view this raises a flag the undo cannot lower again - Schema.DerivedTableVar.DetermineRemotable
			// recomputes without resetting, as CatalogDeviceSession.RedetermineRemotable's own remarks explain - so a
			// rolled-back "alter view V { create constraint ... }" leaves ShouldValidate raised where before this call it
			// stayed lowered. A raised flag costs a call that finds nothing to do, which that same note calls not a defect,
			// and the alternative is to leave a view with the lowered flag this fixes for a table. It is why the matrix in
			// CatalogRollbackSnapshotTest has no "alter view { create constraint }" case.
			if (createConstraints.Count > 0)
				tableVar.DetermineRemotable(program.CatalogDeviceSession);
		}

		protected void DropReferences(Plan plan, Program program, Schema.TableVar tableVar, DropReferenceDefinitions dropReferences)
		{
			foreach (DropReferenceDefinition referenceDefinition in dropReferences)
			{
				Schema.Reference reference = (Schema.Reference)Compiler.ResolveCatalogIdentifier(program.Plan, referenceDefinition.ReferenceName);
				//AProgram.Plan.AcquireCatalogLock(LReference, LockMode.Exclusive);
				new DropReferenceNode(reference).Execute(program);
			}
		}

		protected void AlterReferences(Plan plan, Program program, Schema.TableVar tableVar, AlterReferenceDefinitions alterReferences)
		{
			foreach (AlterReferenceDefinition referenceDefinition in alterReferences)
			{
				Schema.Reference reference = (Schema.Reference)Compiler.ResolveCatalogIdentifier(program.Plan, referenceDefinition.ReferenceName);
				//AProgram.Plan.AcquireCatalogLock(LReference, LockMode.Exclusive);
				program.CatalogDeviceSession.AlterMetaData(reference, referenceDefinition.AlterMetaData);
			}
		}

		protected void CreateReferences(Plan plan, Program program, Schema.TableVar tableVar, ReferenceDefinitions createReferences)
		{
			foreach (ReferenceDefinition referenceDefinition in createReferences)
			{
				CreateReferenceStatement statement = new CreateReferenceStatement();
				statement.TableVarName = tableVar.Name;
				statement.ReferenceName = referenceDefinition.ReferenceName;
				statement.Columns.AddRange(referenceDefinition.Columns);
				statement.ReferencesDefinition = referenceDefinition.ReferencesDefinition;
				statement.MetaData = referenceDefinition.MetaData;
				Compiler.CompileCreateReferenceStatement(program.Plan, statement).Execute(program);
			}
		}
    }
    
    public class AlterTableNode : AlterTableVarNode
    {
		// AlterTableVarStatement
		public override AlterTableVarStatement AlterTableVarStatement
		{
			get { return _alterTableVarStatement; }
			set
			{
				if (!(value is AlterTableStatement))
					throw new RuntimeException(RuntimeException.Codes.InvalidAlterTableVarStatement);
				_alterTableVarStatement = value;
			}
		}
		
		// AlterTableStatement
		public AlterTableStatement AlterTableStatement
		{
			get { return (AlterTableStatement)_alterTableVarStatement; }
			set { _alterTableVarStatement = value; }
		}
		
		private Schema.BaseTableVar _tableVar;
		public Schema.BaseTableVar TableVar { get { return _tableVar; } }

		protected void DropColumns(Plan plan, Program program, Schema.BaseTableVar table, DropColumnDefinitions dropColumns)
		{
			if (dropColumns.Count > 0)
				CheckNoDependents(program, table);

			foreach (DropColumnDefinition columnDefinition in dropColumns)
			{
				Schema.TableVarColumn column = table.Columns[columnDefinition.ColumnName];

				foreach (Schema.Key key in table.Keys)
					if (key.Columns.ContainsName(column.Name))
						throw new CompilerException(CompilerException.Codes.ObjectIsReferenced, column.Name, key.Name);
						
				foreach (Schema.Order order in table.Orders)
					if (order.Columns.Contains(column.Name))
						throw new CompilerException(CompilerException.Codes.ObjectIsReferenced, column.Name, order.Name);
						
				program.CatalogDeviceSession.DropTableVarColumn(table, column);
			}
		}
		
		public static void ReplaceValueNodes(PlanNode node, List<PlanNode> valueNodes, string columnName)
		{
			if ((node is StackReferenceNode) && (Schema.Object.EnsureUnrooted(((StackReferenceNode)node).Identifier) == Keywords.Value))
			{
				((StackReferenceNode)node).Identifier = columnName;
				valueNodes.Add(node);
			}

			for (int index = 0; index < node.NodeCount; index++)
				ReplaceValueNodes(node.Nodes[index], valueNodes, columnName);
		}
		
		public static void RestoreValueNodes(List<PlanNode> valueNodes)
		{
			for (int index = 0; index < valueNodes.Count; index++)
				((StackReferenceNode)valueNodes[index]).Identifier = Schema.Object.EnsureRooted(Keywords.Value);
		}
		
		protected void ValidateConstraint(Plan plan, Program program, Schema.BaseTableVar table, Schema.TableVarColumn column, Schema.TableVarColumnConstraint constraint)
		{
			// Ensure that all values in the given column of the given base table variable satisfy the new constraint
			List<PlanNode> valueNodes = new List<PlanNode>();
			ReplaceValueNodes(constraint.Node, valueNodes, column.Name);
			Expression constraintExpression = new UnaryExpression(Instructions.Not, (Expression)constraint.Node.EmitStatement(EmitMode.ForCopy));
			RestoreValueNodes(valueNodes);
			PlanNode planNode = 
				Compiler.Compile
				(
					plan,
					new UnaryExpression
					(
						Instructions.Exists,
						new RestrictExpression
						(
							new ProjectExpression
							(
								new IdentifierExpression(table.Name),
								new string[] { column.Name }
							),
							constraintExpression
						)
					)
				);
				
			object objectValue;

			try
			{
				objectValue = planNode.Execute(program);
			}
			catch (Exception E)
			{
				throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, constraint.Name);
			}

			if ((bool)objectValue)
				throw new RuntimeException(RuntimeException.Codes.ConstraintViolation, constraint.Name);
		}
		
		protected void DropColumnConstraints(Plan plan, Program program, Schema.BaseTableVar table, Schema.TableVarColumn column, DropConstraintDefinitions dropConstraints)
		{
			foreach (DropConstraintDefinition constraintDefinition in dropConstraints)
			{
				Schema.Constraint constraint = column.Constraints[constraintDefinition.ConstraintName];
				
				program.CatalogDeviceSession.DropTableVarColumnConstraint(column, (Schema.TableVarColumnConstraint)constraint);
			}
		}
		
		protected void AlterColumnConstraints(Plan plan, Program program, Schema.BaseTableVar table, Schema.TableVarColumn column, AlterConstraintDefinitions alterConstraints)
		{
			foreach (AlterConstraintDefinition constraintDefinition in alterConstraints)
			{
				Schema.TableVarColumnConstraint constraint = column.Constraints[constraintDefinition.ConstraintName];
				
				if (constraintDefinition.Expression != null)
				{
					Schema.TableVarColumnConstraint newConstraint = Compiler.CompileTableVarColumnConstraint(plan, table, column, new ConstraintDefinition(constraintDefinition.ConstraintName, constraintDefinition.Expression, constraint.MetaData == null ? null : constraint.MetaData.Copy()));
					if (newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
						ValidateConstraint(plan, program, table, column, newConstraint);
					program.CatalogDeviceSession.DropTableVarColumnConstraint(column, constraint);
					program.CatalogDeviceSession.CreateTableVarColumnConstraint(column, newConstraint);
					constraint = newConstraint;
				}
					
				AlterMetaData(constraint, constraintDefinition.AlterMetaData);
			}
		}
		
		protected void CreateColumnConstraints(Plan plan, Program program, Schema.BaseTableVar table, Schema.TableVarColumn column, ConstraintDefinitions createConstraints)
		{
			foreach (ConstraintDefinition constraintDefinition in createConstraints)
			{
				Schema.TableVarColumnConstraint newConstraint = Compiler.CompileTableVarColumnConstraint(plan, table, column, constraintDefinition);
				if (newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
					ValidateConstraint(plan, program, table, column, newConstraint);
				program.CatalogDeviceSession.CreateTableVarColumnConstraint(column, newConstraint);
			}
		}
		
		// TODO: Alter table variable column scalar type
		// NOTE: nothing here recomputes the ShouldDefault/ShouldValidate/ShouldChange summary the table derives from its
		// definition when a default or a column constraint changes - and the only expression this method compiles over the
		// table is the non-nilable check, so for a bare drop of a default the recompute is nowhere in sight here. Something
		// in the statement does it: measured 2026-11-23, the summary is already lowered by the time a rollback of the
		// statement runs, and the only thing that lowers it is Schema.TableVar.DetermineRemotable, which outside the catalog
		// undo path is reached by compiling an expression over the table (TableVarNode.DetermineCharacteristics, whose own
		// comment calls that side effect wrong). Which compilation that is was not pinned, so treat the forward path as
		// right by accident rather than by construction: if a stale summary is ever seen after a *committed* alter, call
		// table.DetermineRemotable here, as CreateColumns does. The undo path recomputes for itself, at each instruction
		// that restores part of the definition: CatalogDeviceSession.RedetermineRemotable. One sibling site has since
		// been seen stale after a committed alter and now recomputes - CreateConstraints, for a table-level row
		// constraint - so the precedent for doing the same here exists if the staleness ever shows up. What is no longer
		// at stake is the proposal path: every proposal now brings the summary up to date before reading it
		// (Schema.TableVar.EnsureShouldCallProposables), so a stale summary left here costs only the two readers that are
		// not proposals - the copy of the table variable a remote client is given at prepare time
		// (ServerProcess.CopyDataType) and CatalogRollbackSnapshotTest's comparison around a rolled-back statement.
		protected void AlterColumns(Plan plan, Program program, Schema.BaseTableVar table, AlterColumnDefinitions alterColumns)
		{
			Schema.TableVarColumn column;
			foreach (AlterColumnDefinition columnDefinition in alterColumns)
			{
				column = table.Columns[columnDefinition.ColumnName];
				
				if (columnDefinition.TypeSpecifier != null)
					throw new RuntimeException(RuntimeException.Codes.UnimplementedAlterCommand, "Column type");
					
				if ((columnDefinition.ChangeNilable) && (column.IsNilable != columnDefinition.IsNilable))
				{
					if (column.IsNilable)
					{
						// verify that no data exists in the column that is nil
						PlanNode node = 
							Compiler.Compile
							(
								plan,
								new UnaryExpression
								(
									Instructions.Exists,
									new RestrictExpression
									(
										new IdentifierExpression(table.Name),
										new UnaryExpression("IsNil", new IdentifierExpression(column.Name))
									)
								)
							);
							
						object result;
						try
						{
							result = node.Execute(program);
						}
						catch (Exception E)
						{
							throw new RuntimeException(RuntimeException.Codes.ErrorValidatingColumnConstraint, E, "NotNil", column.Name, table.DisplayName);
						}
						
						if ((result == null) || (bool)result)
							throw new RuntimeException(RuntimeException.Codes.NonNilConstraintViolation, column.Name, table.DisplayName);
					}

					program.CatalogDeviceSession.SetTableVarColumnIsNilable(column, columnDefinition.IsNilable);
				}
					
				if (columnDefinition.Default is DefaultDefinition)
				{
					if (column.Default != null)
						throw new RuntimeException(RuntimeException.Codes.DefaultDefined, column.Name, table.DisplayName);
						
					program.CatalogDeviceSession.SetTableVarColumnDefault(column, Compiler.CompileTableVarColumnDefault(program.Plan, table, column, (DefaultDefinition)columnDefinition.Default));
				}
				else if (columnDefinition.Default is AlterDefaultDefinition)
				{
					if (column.Default == null)
						throw new RuntimeException(RuntimeException.Codes.DefaultNotDefined, column.Name, table.DisplayName);

					AlterDefaultDefinition defaultDefinition = (AlterDefaultDefinition)columnDefinition.Default;
					if (defaultDefinition.Expression != null)
					{
						Schema.TableVarColumnDefault newDefault = Compiler.CompileTableVarColumnDefault(program.Plan, table, column, new DefaultDefinition(defaultDefinition.Expression, column.Default.MetaData == null ? null : column.Default.MetaData.Copy()));
						program.CatalogDeviceSession.SetTableVarColumnDefault(column, newDefault);
					}

					program.CatalogDeviceSession.AlterMetaData(column.Default, defaultDefinition.AlterMetaData);
				}
				else if (columnDefinition.Default is DropDefaultDefinition)
				{
					if (column.Default == null)
						throw new RuntimeException(RuntimeException.Codes.DefaultNotDefined, column.Name, table.DisplayName);
					program.CatalogDeviceSession.SetTableVarColumnDefault(column, null);
				}
				
				DropColumnConstraints(plan, program, table, column, columnDefinition.DropConstraints);
				AlterColumnConstraints(plan, program, table, column, columnDefinition.AlterConstraints);
				CreateColumnConstraints(plan, program, table, column, columnDefinition.CreateConstraints);
				
				program.CatalogDeviceSession.AlterMetaData(column, columnDefinition.AlterMetaData);
			}
		}
		
		protected Schema.Objects<Schema.TableVarColumn> _nonNilableColumns;
		protected Schema.Objects<Schema.TableVarColumn> _defaultColumns;

		protected void CreateColumns(Plan plan, Program program, Schema.BaseTableVar table, ColumnDefinitions createColumns)
		{
			_nonNilableColumns = new Schema.Objects<Schema.TableVarColumn>();
			_defaultColumns = new Schema.Objects<Schema.TableVarColumn>();
			// Pushed as the creation object so the new columns' defaults and constraints attach their dependencies to
			// the stand-in rather than to the table being altered; it never enters a catalog, so it is not numbered.
			Schema.BaseTableVar dummy = new Schema.BaseTableVar(Schema.Object.UnassignedID, table.Name);
			dummy.Library = table.Library;
			dummy.IsGenerated = table.IsGenerated;
			plan.PushCreationObject(dummy);
			try
			{
				if (createColumns.Count > 0)
					CheckNoOperatorDependents(program, table);
				
				foreach (ColumnDefinition columnDefinition in createColumns)
				{
					Schema.TableVarColumn tableVarColumn = Compiler.CompileTableVarColumnDefinition(plan, table, columnDefinition);
					if (tableVarColumn.Default != null)
						_defaultColumns.Add(tableVarColumn);
					if (!tableVarColumn.IsNilable)
					{
						if (tableVarColumn.Default == null)
							throw new Schema.SchemaException(Schema.SchemaException.Codes.InvalidAlterTableVarCreateColumnStatement, tableVarColumn.Name, table.DisplayName);
						tableVarColumn.IsNilable = true;
						_nonNilableColumns.Add(tableVarColumn);
					}
					
					program.CatalogDeviceSession.CreateTableVarColumn(table, tableVarColumn);
				}
				table.DetermineRemotable(program.CatalogDeviceSession);
			}
			finally
			{
				plan.PopCreationObject();
			}
			if (dummy.HasDependencies())
				table.AddDependencies(dummy.Dependencies);
		}

		public override void DeterminePotentialDevice(Plan plan)
		{
			_tableVar = (Schema.BaseTableVar)FindObject(plan, _alterTableVarStatement.TableVarName);
			_potentialDevice = _tableVar.Device;
		}

		public override void DetermineDevice(Plan plan)
		{
			_device = _tableVar.Device;
			DeviceSupported = false;
		}
		
		public override void BindToProcess(Plan plan)
		{
			if (Device != null)
				plan.CheckRight(Device.GetRight(Schema.RightNames.AlterStore));
			plan.CheckRight(_tableVar.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}
		
		private void UpdateDefaultColumns(Program program)
		{
			if (_defaultColumns.Count != 0)
			{
				// Update the data in all columns that have been added
				// update <table name> set { <column name> := <default expression> [, ...] }
				UpdateStatement updateStatement = new UpdateStatement(new IdentifierExpression(_tableVar.Name));
				foreach (Schema.TableVarColumn column in _defaultColumns)
					updateStatement.Columns.Add(new UpdateColumnExpression(new IdentifierExpression(column.Name), (Expression)column.Default.Node.EmitStatement(EmitMode.ForCopy)));
					
				Compiler.Compile(program.Plan, updateStatement).Execute(program);
				
				// Set the nilable for each column that is not nil
				// alter table <table name> { alter column <column name> { not nil } };
				AlterTableStatement alterStatement = new AlterTableStatement();
				alterStatement.TableVarName = _tableVar.Name;
				foreach (Schema.TableVarColumn column in _nonNilableColumns)
				{
					AlterColumnDefinition alterColumn = new AlterColumnDefinition();
					alterColumn.ColumnName = column.Name;
					alterColumn.ChangeNilable = true;
					alterColumn.IsNilable = false;
					alterStatement.AlterColumns.Add(alterColumn);
				}
				
				Compiler.Compile(program.Plan, alterStatement).Execute(program);
			}
		}
		
		public override object InternalExecute(Program program)
		{
			using (var plan = new Plan(program.ServerProcess))
			{
				_tableVar = (Schema.BaseTableVar)FindObject(plan, _alterTableVarStatement.TableVarName);
				if (!program.ServerProcess.InLoadingContext())
					program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, _tableVar);

				// Taken before anything is compiled against the table, and committed below: every compilation this statement makes
				// that becomes part of the definition attaches its dependencies straight to the table, and a rollback has to leave
				// the list as it was. See ReDeriveKeys.
				Schema.ObjectList originalDependencies = SnapshotDependencies(_tableVar);

				DropColumns(plan, program, _tableVar, AlterTableStatement.DropColumns);
				AlterColumns(plan, program, _tableVar, AlterTableStatement.AlterColumns);
				CreateColumns(plan, program, _tableVar, AlterTableStatement.CreateColumns);

				// Change columns in the device			
				AlterTableStatement statement = new AlterTableStatement();
				statement.TableVarName = AlterTableStatement.TableVarName;
				statement.DropColumns.AddRange(AlterTableStatement.DropColumns);
				statement.AlterColumns.AddRange(AlterTableStatement.AlterColumns);
				statement.CreateColumns.AddRange(AlterTableStatement.CreateColumns);
				AlterTableNode node = new AlterTableNode();
				node.AlterTableStatement = statement;
				node.DeterminePotentialDevice(plan);
				node.DetermineDevice(plan);
				node.DetermineAccessPath(plan);
				_tableVar.Device.Prepare(plan, node);
				program.DeviceExecute(_tableVar.Device, node);
				UpdateDefaultColumns(program);

				// Drop keys and orders
				statement = new AlterTableStatement();
				statement.TableVarName = AlterTableStatement.TableVarName;
				statement.DropKeys.AddRange(AlterTableStatement.DropKeys);
				statement.DropOrders.AddRange(AlterTableStatement.DropOrders);
				node = new AlterTableNode();
				node.AlterTableStatement = statement;
				node.DeterminePotentialDevice(plan);
				node.DetermineDevice(plan);
				node.DetermineAccessPath(plan);
				_tableVar.Device.Prepare(plan, node);
				program.DeviceExecute(_tableVar.Device, node);
				Schema.Order clusteringOrderBefore = Compiler.FindClusteringOrder(plan, _tableVar);
				DropKeys(plan, program, _tableVar, _alterTableVarStatement.DropKeys);
				DropOrders(plan, program, _tableVar, _alterTableVarStatement.DropOrders);

				AlterKeys(plan, program, _tableVar, _alterTableVarStatement.AlterKeys);
				AlterOrders(plan, program, _tableVar, _alterTableVarStatement.AlterOrders);
				CreateKeys(plan, program, _tableVar, _alterTableVarStatement.CreateKeys);
				CreateOrders(plan, program, _tableVar, _alterTableVarStatement.CreateOrders);
				ReDeriveKeys(plan, program, _tableVar, clusteringOrderBefore);

				// After ReDeriveKeys, so that the device brings its own storage into step with the flags it left behind: the
				// in-memory device derives the trees a table keeps from Schema.Key.Enforced and Schema.Key.IsSparse, and this is
				// the last of the three calls this statement makes into the device.
				// NOTE: accepted tradeoff - a refusal from here on leaves the definition changed. The catalog already holds the dropped
				// and created keys and orders, a failed statement is not undone in D4, as in 3.1, and so a program that catches the
				// error and commits keeps a definition its storage does not match; rolling the transaction back restores both. Undoing
				// the statement was weighed (owner, December 2026) and not taken, because it changes what a caught error leaves behind
				// on every device. Revisit if an application is seen to hit it; the change is described in the backlog ticket
				// feat-a-failed-alter-table-undoes-its-own-changes.
				statement = new AlterTableStatement();
				statement.TableVarName = AlterTableStatement.TableVarName;
				statement.CreateKeys.AddRange(AlterTableStatement.CreateKeys);
				statement.CreateOrders.AddRange(AlterTableStatement.CreateOrders);
				node = new AlterTableNode();
				node.AlterTableStatement = statement;
				node.DeterminePotentialDevice(plan);
				node.DetermineDevice(plan);
				node.DetermineAccessPath(plan);
				_tableVar.Device.Prepare(plan, node);
				program.DeviceExecute(_tableVar.Device, node);

				DropReferences(plan, program, _tableVar, _alterTableVarStatement.DropReferences);
				AlterReferences(plan, program, _tableVar, _alterTableVarStatement.AlterReferences);
				CreateReferences(plan, program, _tableVar, _alterTableVarStatement.CreateReferences);
				DropConstraints(plan, program, _tableVar, _alterTableVarStatement.DropConstraints);
				AlterConstraints(plan, program, _tableVar, _alterTableVarStatement.AlterConstraints);
				CreateConstraints(plan, program, _tableVar, _alterTableVarStatement.CreateConstraints);
				program.CatalogDeviceSession.AlterMetaData(_tableVar, _alterTableVarStatement.AlterMetaData);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
					program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: alter table {1}", program.Catalog.CacheTimeStamp.ToString(), _alterTableVarStatement.TableVarName));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}

				RecordDependencyChange(program, _tableVar, originalDependencies);
				program.CatalogDeviceSession.UpdateCatalogObject(_tableVar);
			
				return null;
			}
		}
    }
    
    public class AlterViewNode : AlterTableVarNode
    {
		// AlterTableVarStatement
		public override AlterTableVarStatement AlterTableVarStatement
		{
			get { return _alterTableVarStatement; }
			set
			{
				if (!(value is AlterViewStatement))
					throw new RuntimeException(RuntimeException.Codes.InvalidAlterTableVarStatement);
				_alterTableVarStatement = value;
			}
		}

		// AlterViewStatement
		public AlterViewStatement AlterViewStatement
		{
			get { return (AlterViewStatement)_alterTableVarStatement; }
			set { _alterTableVarStatement = value; }
		}

		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.DerivedTableVar))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotView, objectName);
			return objectValue;
		}

		public override void BindToProcess(Plan plan)
		{
			Schema.DerivedTableVar view = (Schema.DerivedTableVar)FindObject(plan, _alterTableVarStatement.TableVarName);
			plan.CheckRight(view.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			using (var plan = new Plan(program.ServerProcess))
			{
				Schema.DerivedTableVar view = (Schema.DerivedTableVar)FindObject(plan, _alterTableVarStatement.TableVarName);
				if (!program.ServerProcess.InLoadingContext())
					program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, view);

				// As in AlterTableNode above.
				Schema.ObjectList originalDependencies = SnapshotDependencies(view);
				Schema.Order clusteringOrderBefore = Compiler.FindClusteringOrder(plan, view);

				DropKeys(plan, program, view, _alterTableVarStatement.DropKeys);
				AlterKeys(plan, program, view, _alterTableVarStatement.AlterKeys);
				CreateKeys(plan, program, view, _alterTableVarStatement.CreateKeys);
				DropOrders(plan, program, view, _alterTableVarStatement.DropOrders);
				AlterOrders(plan, program, view, _alterTableVarStatement.AlterOrders);
				CreateOrders(plan, program, view, _alterTableVarStatement.CreateOrders);
				ReDeriveKeys(plan, program, view, clusteringOrderBefore);
				DropReferences(plan, program, view, _alterTableVarStatement.DropReferences);
				AlterReferences(plan, program, view, _alterTableVarStatement.AlterReferences);
				CreateReferences(plan, program, view, _alterTableVarStatement.CreateReferences);
				DropConstraints(plan, program, view, _alterTableVarStatement.DropConstraints);
				AlterConstraints(plan, program, view, _alterTableVarStatement.AlterConstraints);
				CreateConstraints(plan, program, view, _alterTableVarStatement.CreateConstraints);
				program.CatalogDeviceSession.AlterMetaData(view, _alterTableVarStatement.AlterMetaData);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
					program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: alter view {1}", program.Catalog.CacheTimeStamp.ToString(), _alterTableVarStatement.TableVarName));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}
			
				RecordDependencyChange(program, view, originalDependencies);
				program.CatalogDeviceSession.UpdateCatalogObject(view);
			
				return null;
			}
		}
    }
    
    public class AlterScalarTypeNode : AlterNode
    {		
		// AlterScalarTypeStatement
		protected AlterScalarTypeStatement _alterScalarTypeStatement;
		public AlterScalarTypeStatement AlterScalarTypeStatement
		{
			get { return _alterScalarTypeStatement; }
			set { _alterScalarTypeStatement = value; }
		}

		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.ScalarType))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotScalarType, objectName);
			return objectValue;
		}
		
		protected void DropConstraints(Program program, Schema.ScalarType scalarType, DropConstraintDefinitions dropConstraints)
		{
			foreach (DropConstraintDefinition constraintDefinition in dropConstraints)
			{
				Schema.Constraint constraint = scalarType.Constraints[constraintDefinition.ConstraintName];
				program.CatalogDeviceSession.DropScalarTypeConstraint(scalarType, (Schema.ScalarTypeConstraint)constraint);
			}
		}
		
		protected void ValidateConstraint(Program program, Schema.ScalarType scalarType, Schema.ScalarTypeConstraint constraint)
		{
			// Ensure that all base table vars in the catalog with columns defined on this scalar type, or descendents of this scalar type, satisfy the new constraint
			List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(scalarType.ID, false);
			for (int index = 0; index < headers.Count; index++)
			{
				if (headers[index].ObjectType == "ScalarType")
				{
					// This is a descendent scalar type
					ValidateConstraint(program, (Schema.ScalarType)program.CatalogDeviceSession.ResolveObject(headers[index].ID), constraint);
				}
				else if ((headers[index].ObjectType == "BaseTableVar") && !headers[index].IsATObject)
				{
					// This is a tablevar with columns defined on this scalar type
					// Open a cursor on the expression <tablevar> over { <columns defined on this scalar type> }
					Schema.BaseTableVar baseTableVar = (Schema.BaseTableVar)program.CatalogDeviceSession.ResolveObject(headers[index].ID);
					foreach (Schema.Column column in baseTableVar.DataType.Columns)
						if (column.DataType.Equals(scalarType))
						{
							// if exists (table over { column } where not (constraint expression))) then raise
							List<PlanNode> valueNodes = new List<PlanNode>();
							AlterTableNode.ReplaceValueNodes(constraint.Node, valueNodes, column.Name);
							Expression constraintExpression = new UnaryExpression(Instructions.Not, (Expression)constraint.Node.EmitStatement(EmitMode.ForCopy));
							AlterTableNode.RestoreValueNodes(valueNodes);

							var planNode = 
								Compiler.Compile
								(
									program.Plan, 
									new UnaryExpression
									(
										Instructions.Exists, 
										new RestrictExpression
										(
											new ProjectExpression
											(
												new IdentifierExpression(baseTableVar.Name), 
												new string[] { column.Name }
											), 
											constraintExpression
										)
									)
								);

							object result;
							try
							{
								result = planNode.Execute(program);
							}
							catch (Exception E)
							{
								throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, constraint.Name);
							}
							
							if ((bool)result)
								throw new RuntimeException(RuntimeException.Codes.ConstraintViolation, constraint.Name);
						}
				}
			}
		}
		
		protected void AlterConstraints(Program program, Schema.ScalarType scalarType, AlterConstraintDefinitions alterConstraints)
		{
			Schema.ScalarTypeConstraint constraint;
			foreach (AlterConstraintDefinition constraintDefinition in alterConstraints)
			{
				constraint = scalarType.Constraints[constraintDefinition.ConstraintName];
				
				if (constraintDefinition.Expression != null)
				{
					Schema.ScalarTypeConstraint newConstraint = Compiler.CompileScalarTypeConstraint(program.Plan, scalarType, new ConstraintDefinition(constraintDefinition.ConstraintName, constraintDefinition.Expression, constraint.MetaData == null ? null : constraint.MetaData.Copy()));
					if (newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
						ValidateConstraint(program, scalarType, newConstraint);
					
					program.CatalogDeviceSession.DropScalarTypeConstraint(scalarType, constraint);
					program.CatalogDeviceSession.CreateScalarTypeConstraint(scalarType, newConstraint);
					constraint = newConstraint;
				}
					
				program.CatalogDeviceSession.AlterMetaData(constraint, constraintDefinition.AlterMetaData);
			}
		}
		
		protected void CreateConstraints(Program program, Schema.ScalarType scalarType, ConstraintDefinitions createConstraints)
		{
			foreach (ConstraintDefinition constraintDefinition in createConstraints)
			{
				Schema.ScalarTypeConstraint newConstraint = Compiler.CompileScalarTypeConstraint(program.Plan, scalarType, constraintDefinition);

				if (newConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
					ValidateConstraint(program, scalarType, newConstraint);

				program.CatalogDeviceSession.CreateScalarTypeConstraint(scalarType, newConstraint);
			}
		}
		
		/// <summary>Drops an operator of the type being altered, as a part of altering it.</summary>
		private static void DropOwnedOperator(Program program, Schema.Operator operatorValue)
		{
			new DropOperatorNode(operatorValue) { IsOwnerChanging = true }.Execute(program);
		}
		
		protected void DropSpecials(Program program, Schema.ScalarType scalarType, DropSpecialDefinitions dropSpecials)
		{
			foreach (DropSpecialDefinition specialDefinition in dropSpecials)
			{
				if (scalarType.IsSpecialOperator != null)
				{
					DropOwnedOperator(program, scalarType.IsSpecialOperator);
					program.CatalogDeviceSession.SetScalarTypeIsSpecialOperator(scalarType, null);
				}
				
				// Dropping a special
				Schema.Special special = scalarType.Specials[specialDefinition.Name];

				// drop operator ScalarTypeNameSpecialName()
				DropOwnedOperator(program, special.Comparer);
				// drop operator IsSpecialName(ScalarType)
				DropOwnedOperator(program, special.Selector);

				program.CatalogDeviceSession.DropSpecial(scalarType, special);
			}
		}
		
		protected void AlterSpecials(Program program, Schema.ScalarType scalarType, AlterSpecialDefinitions alterSpecials)
		{
			Schema.Special special;
			foreach (AlterSpecialDefinition specialDefinition in alterSpecials)
			{
				special = scalarType.Specials[specialDefinition.Name];

				if (specialDefinition.Value != null)
				{
					if (scalarType.IsSpecialOperator != null)
					{
						DropOwnedOperator(program, scalarType.IsSpecialOperator);
						program.CatalogDeviceSession.SetScalarTypeIsSpecialOperator(scalarType, null);
					}
					
					Schema.Special newSpecial = new Schema.Special(program.Plan.GetNextObjectID(), special.Name);
					newSpecial.Library = scalarType.Library == null ? null : program.Plan.CurrentLibrary;
					program.Plan.PushCreationObject(newSpecial);
					try
					{
						newSpecial.ValueNode = Compiler.CompileTypedExpression(program.Plan, specialDefinition.Value, scalarType);

						// Recompilation of the comparer and selector for the special
						Schema.Operator newSelector = Compiler.CompileSpecialSelector(program.Plan, scalarType, newSpecial, specialDefinition.Name, newSpecial.ValueNode);
						if (newSpecial.HasDependencies())
							newSelector.AddDependencies(newSpecial.Dependencies);
						newSelector.DetermineRemotable(program.CatalogDeviceSession);

						Schema.Operator newComparer = Compiler.CompileSpecialComparer(program.Plan, scalarType, newSpecial, specialDefinition.Name, newSpecial.ValueNode);
						if (newSpecial.HasDependencies())
							newComparer.AddDependencies(newSpecial.Dependencies);
						newComparer.DetermineRemotable(program.CatalogDeviceSession);

						DropOwnedOperator(program, special.Selector);
						new CreateOperatorNode(newSelector).Execute(program);
						newSpecial.Selector = newSelector;

						DropOwnedOperator(program, special.Comparer);
						new CreateOperatorNode(newComparer).Execute(program);
						newSpecial.Comparer = newComparer;
						
						program.CatalogDeviceSession.DropSpecial(scalarType, special);
						program.CatalogDeviceSession.CreateSpecial(scalarType, newSpecial);
						special = newSpecial;
					}
					finally
					{
						program.Plan.PopCreationObject();
					}
				}

				program.CatalogDeviceSession.AlterMetaData(special, specialDefinition.AlterMetaData);
			}
		}
		
		protected void EnsureIsSpecialOperator(Program program, Schema.ScalarType scalarType)
		{
			if (scalarType.IsSpecialOperator == null)
			{
				OperatorBindingContext context = new OperatorBindingContext(null, "IsSpecial", program.Plan.NameResolutionPath, new Schema.Signature(new Schema.SignatureElement[]{new Schema.SignatureElement(scalarType)}), true);
				Compiler.ResolveOperator(program.Plan, context);
				if (context.Operator == null)
				{
					program.CatalogDeviceSession.SetScalarTypeIsSpecialOperator(scalarType, Compiler.CompileSpecialOperator(program.Plan, scalarType));
					new CreateOperatorNode(scalarType.IsSpecialOperator).Execute(program);
				}
			}
		}
		
		protected void CreateSpecials(Program program, Schema.ScalarType scalarType, SpecialDefinitions createSpecials)
		{
			foreach (SpecialDefinition specialDefinition in createSpecials)
			{
				// If we are deserializing, then there is no need to recreate the IsSpecial operator
				if ((!program.ServerProcess.InLoadingContext()) && (scalarType.IsSpecialOperator != null))
				{
					DropOwnedOperator(program, scalarType.IsSpecialOperator);
					program.CatalogDeviceSession.SetScalarTypeIsSpecialOperator(scalarType, null);
				}
				
				Schema.Special special = Compiler.CompileSpecial(program.Plan, scalarType, specialDefinition); 
				program.CatalogDeviceSession.CreateSpecial(scalarType, special);
				if (!program.ServerProcess.InLoadingContext())
				{
					new CreateOperatorNode(special.Selector).Execute(program);
					new CreateOperatorNode(special.Comparer).Execute(program);
				}
			}
			
			if (!program.ServerProcess.InLoadingContext())
				EnsureIsSpecialOperator(program, scalarType);
		}

		protected void DropRepresentations(Program program, Schema.ScalarType scalarType, DropRepresentationDefinitions dropRepresentations)
		{
			Schema.Representation representation;
			foreach (DropRepresentationDefinition representationDefinition in dropRepresentations)
			{
				representation = scalarType.Representations[representationDefinition.RepresentationName];
				foreach (Schema.Property property in representation.Properties)
				{
					if (property.ReadAccessor != null)
						DropOwnedOperator(program, property.ReadAccessor);
					if (property.WriteAccessor != null)
						DropOwnedOperator(program, property.WriteAccessor);
				}

				if (representation.Selector != null)				
					DropOwnedOperator(program, representation.Selector);
				program.CatalogDeviceSession.DropRepresentation(scalarType, representation);
				scalarType.ResetNativeRepresentationCache();
			}
		}
		
		protected void AlterRepresentations(Program program, Schema.ScalarType scalarType, AlterRepresentationDefinitions alterRepresentations)
		{
			Schema.Representation representation;
			foreach (AlterRepresentationDefinition representationDefinition in alterRepresentations)
			{
				representation = scalarType.Representations[representationDefinition.RepresentationName];
				
				DropProperties(program, scalarType, representation, representationDefinition.DropProperties);
				AlterProperties(program, scalarType, representation, representationDefinition.AlterProperties);
				CreateProperties(program, scalarType, representation, representationDefinition.CreateProperties);
				
				if (representationDefinition.SelectorAccessorBlock != null)
				{
					Error.Fail("Altering the selector for a representation is not implemented");
					/*
					AlterClassDefinition(AProgram, LRepresentation.Selector, LRepresentationDefinition.AlterClassDefinition);
					
					Schema.Operator LOperator = Compiler.CompileRepresentationSelector(AProgram.Plan, AScalarType, LRepresentation);
					Schema.Operator LOldOperator = LRepresentation.Operator;
					new DropOperatorNode(LOldOperator).Execute(AProgram);
					try
					{
						LRepresentation.Operator = LOperator;
						new CreateOperatorNode(LOperator).Execute(AProgram);
					}
					catch
					{
						new CreateOperatorNode(LOldOperator).Execute(AProgram);
						LRepresentation.Operator = LOldOperator;
						throw;
					}
					*/
				}

				program.CatalogDeviceSession.AlterMetaData(representation, representationDefinition.AlterMetaData);
				scalarType.ResetNativeRepresentationCache();
			}
		}
		
		protected void CreateRepresentations(Program program, Schema.ScalarType scalarType, RepresentationDefinitions createRepresentations)
		{
			Schema.Objects operators = new Schema.Objects();
			foreach (RepresentationDefinition representationDefinition in createRepresentations)
			{
				// Generated representations may be replaced by explicit representation definitions
				int representationIndex = scalarType.Representations.IndexOf(representationDefinition.RepresentationName);
				if ((representationIndex >= 0) && scalarType.Representations[representationIndex].IsGenerated)
				{
					DropRepresentationDefinitions dropRepresentationDefinitions = new DropRepresentationDefinitions();
					dropRepresentationDefinitions.Add(new DropRepresentationDefinition(representationDefinition.RepresentationName));
					DropRepresentations(program, scalarType, dropRepresentationDefinitions);
				}

				Schema.Representation representation = Compiler.CompileRepresentation(program.Plan, scalarType, operators, representationDefinition);
				program.CatalogDeviceSession.CreateRepresentation(scalarType, representation);
				program.Plan.CheckCompiled(); // Throw the error after the call to the catalog device session so the error occurs after the create is logged.
				scalarType.ResetNativeRepresentationCache();
			}

			if (!program.ServerProcess.InLoadingContext())
				foreach (Schema.Operator operatorValue in operators)
					new CreateOperatorNode(operatorValue).Execute(program);
		}

		protected void DropProperties(Program program, Schema.ScalarType scalarType, Schema.Representation representation, DropPropertyDefinitions dropProperties)
		{
			foreach (DropPropertyDefinition propertyDefinition in dropProperties)
			{
				Schema.Property property = representation.Properties[propertyDefinition.PropertyName];
				DropOwnedOperator(program, property.ReadAccessor);
				DropOwnedOperator(program, property.WriteAccessor);
				program.CatalogDeviceSession.DropProperty(representation, property);
			}
		}
		
		protected void AlterProperties(Program program, Schema.ScalarType scalarType, Schema.Representation representation, AlterPropertyDefinitions alterProperties)
		{
			Schema.Property property;
			foreach (AlterPropertyDefinition propertyDefinition in alterProperties)
			{
				property = representation.Properties[propertyDefinition.PropertyName];
				
				if (propertyDefinition.PropertyType != null)
				{
					Error.Fail("Altering the type of a property is not implemented");
					/*
					LProperty.DetachDependencies();
					AProgram.Plan.PushCreationObject(LProperty);
					try
					{
						LProperty.DataType = (Schema.ScalarType)Compiler.CompileTypeSpecifier(AProgram.Plan, LPropertyDefinition.PropertyType);
						LProperty.AttachDependencies();
					}
					finally
					{
						AProgram.Plan.PopCreationObject();
					}
					*/
				}
					
				if (propertyDefinition.ReadAccessorBlock != null)
				{
					Error.Fail("Altering the read accessor for a property is not implemented");
					/*
					AlterClassDefinition(AProgram, LProperty.ReadAccessor, LPropertyDefinition.ReadClassDefinition);
					Schema.Operator LOldOperator = LProperty.ReadOperator;
					Schema.Operator LOperator = Compiler.CompilePropertyReadAccessor(AProgram.Plan, AScalarType, ARepresentation, LProperty);
					new DropOperatorNode(LOldOperator).Execute(AProgram);
					try
					{
						new CreateOperatorNode(LOperator).Execute(AProgram);
						LProperty.ReadOperator = LOperator;
					}
					catch
					{
						new CreateOperatorNode(LOldOperator).Execute(AProgram);
						throw;
					}
					*/
				}

				if (propertyDefinition.WriteAccessorBlock != null)
				{
					Error.Fail("Altering the write accessor for a property is not implemented");
					/*
					AlterClassDefinition(AProgram, LProperty.WriteAccessor, LPropertyDefinition.WriteClassDefinition);
					Schema.Operator LOldOperator = LProperty.WriteOperator;
					Schema.Operator LOperator = Compiler.CompilePropertyWriteAccessor(AProgram.Plan, AScalarType, ARepresentation, LProperty);
					new DropOperatorNode(LOldOperator).Execute(AProgram);
					try
					{
						new CreateOperatorNode(LOperator).Execute(AProgram);
						LProperty.WriteOperator = LOperator;
					}
					catch
					{
						new CreateOperatorNode(LOldOperator).Execute(AProgram);
						throw;
					}
					*/
				}

				program.CatalogDeviceSession.AlterMetaData(property, propertyDefinition.AlterMetaData);
			}
		}
		
		protected void CreateProperties(Program program, Schema.ScalarType scalarType, Schema.Representation representation, PropertyDefinitions createProperties)
		{
			Schema.Objects operators = new Schema.Objects();
			foreach (PropertyDefinition propertyDefinition in createProperties)
			{
				Schema.Property property = Compiler.CompileProperty(program.Plan, scalarType, representation, propertyDefinition);
				program.CatalogDeviceSession.CreateProperty(representation, property);
				program.Plan.CheckCompiled(); // Throw the error after the CreateProperty call so that the operation is logged in the catalog device
			}
			
			foreach (Schema.Operator operatorValue in operators)
				new CreateOperatorNode(operatorValue).Execute(program);
		}
		
		public override void BindToProcess(Plan plan)
		{
			Schema.ScalarType scalarType = (Schema.ScalarType)FindObject(plan, _alterScalarTypeStatement.ScalarTypeName);
			plan.CheckRight(scalarType.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			Schema.ScalarType scalarType = (Schema.ScalarType)FindObject(program.Plan, _alterScalarTypeStatement.ScalarTypeName);
			
			// Constraints			
			DropConstraints(program, scalarType, _alterScalarTypeStatement.DropConstraints);
			AlterConstraints(program, scalarType, _alterScalarTypeStatement.AlterConstraints);
			CreateConstraints(program, scalarType, _alterScalarTypeStatement.CreateConstraints);

			// Default
			if (_alterScalarTypeStatement.Default is DefaultDefinition)
			{
				if (scalarType.Default != null)
					throw new RuntimeException(RuntimeException.Codes.ScalarTypeDefaultDefined, scalarType.Name);
					
				program.CatalogDeviceSession.SetScalarTypeDefault(scalarType, Compiler.CompileScalarTypeDefault(program.Plan, scalarType, (DefaultDefinition)_alterScalarTypeStatement.Default));
			}
			else if (_alterScalarTypeStatement.Default is AlterDefaultDefinition)
			{
				if (scalarType.Default == null)
					throw new RuntimeException(RuntimeException.Codes.ScalarTypeDefaultNotDefined, scalarType.Name);

				AlterDefaultDefinition defaultDefinition = (AlterDefaultDefinition)_alterScalarTypeStatement.Default;
				if (defaultDefinition.Expression != null)
				{
					Schema.ScalarTypeDefault newDefault = Compiler.CompileScalarTypeDefault(program.Plan, scalarType, new DefaultDefinition(defaultDefinition.Expression, scalarType.Default.MetaData == null ? null : scalarType.Default.MetaData.Copy()));
					
					program.CatalogDeviceSession.SetScalarTypeDefault(scalarType, newDefault);
				}

				program.CatalogDeviceSession.AlterMetaData(scalarType.Default, defaultDefinition.AlterMetaData);
			}
			else if (_alterScalarTypeStatement.Default is DropDefaultDefinition)
			{
				if (scalarType.Default == null)
					throw new RuntimeException(RuntimeException.Codes.ScalarTypeDefaultNotDefined, scalarType.Name);
					
				program.CatalogDeviceSession.SetScalarTypeDefault(scalarType, null);
			}
			
			// Specials
			DropSpecials(program, scalarType, _alterScalarTypeStatement.DropSpecials);
			AlterSpecials(program, scalarType, _alterScalarTypeStatement.AlterSpecials);
			CreateSpecials(program, scalarType, _alterScalarTypeStatement.CreateSpecials);
			
			// Representations
			DropRepresentations(program, scalarType, _alterScalarTypeStatement.DropRepresentations);
			AlterRepresentations(program, scalarType, _alterScalarTypeStatement.AlterRepresentations);
			CreateRepresentations(program, scalarType, _alterScalarTypeStatement.CreateRepresentations);
			
			// If this scalar type has no representations defined, but it is based on a single branch inheritance hierarchy leading to a system type, build a default representation
			#if USETYPEINHERITANCE
			Schema.Objects operators = new Schema.Objects();
			if ((FAlterScalarTypeStatement.DropRepresentations.Count > 0) && (scalarType.Representations.Count == 0))
				Compiler.CompileDefaultRepresentation(AProgram.Plan, scalarType, operators);
			foreach (Schema.Operator operatorValue in operators)
				new CreateOperatorNode(operatorValue).Execute(AProgram);
			#endif
			
			// TODO: Alter semantics for types and representations

			program.CatalogDeviceSession.AlterClassDefinition(scalarType.ClassDefinition, _alterScalarTypeStatement.AlterClassDefinition);
			program.CatalogDeviceSession.AlterMetaData(scalarType, _alterScalarTypeStatement.AlterMetaData);
			
			if 
			(
				(_alterScalarTypeStatement.AlterClassDefinition != null) || 
				(_alterScalarTypeStatement.AlterMetaData != null)
			)
				scalarType.ResetNativeRepresentationCache();

			if (ShouldAffectDerivationTimeStamp)
			{
				program.Catalog.UpdateCacheTimeStamp();
				program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: alter scalar {1}", program.Catalog.CacheTimeStamp.ToString(), _alterScalarTypeStatement.ScalarTypeName));
				program.Catalog.UpdatePlanCacheTimeStamp();
				program.Catalog.UpdateDerivationTimeStamp();
			}
			program.CatalogDeviceSession.UpdateCatalogObject(scalarType);
			
			return null;
		}
    }
    
    public abstract class AlterOperatorNodeBase : AlterNode
    {
		protected virtual Schema.Operator FindOperator(Plan plan, OperatorSpecifier operatorSpecifier)
		{
			return Compiler.ResolveOperatorSpecifier(plan, operatorSpecifier);
		}
		
		/// <summary>Alters an operator's tags and, where <paramref name="alterBlocks"/> is not null, what it runs.</summary>
		protected void AlterOperator(Program program, Schema.Operator operatorValue, AlterOperatorStatementBase statement, bool shouldAffectDerivationTimeStamp, Action alterBlocks)
		{
			program.ServerProcess.ServerSession.Server.ATDevice.ReportOperatorChange(program.ServerProcess, operatorValue);
			
			if (alterBlocks == null)
			{
				if (shouldAffectDerivationTimeStamp)
					program.CatalogDeviceSession.AlterMetaData(operatorValue, statement.AlterMetaData);
			}
			else
			{
				CheckNoDependents(program, operatorValue);
				
				program.CatalogDeviceSession.ChangeOperator
				(
					operatorValue,
					() =>
					{
						// Before the blocks, because a tag such as DAE.IsLiteral is read when they are compiled.
						if (shouldAffectDerivationTimeStamp)
							AlterMetaData(operatorValue, statement.AlterMetaData);
						alterBlocks();
					}
				);
			}
			
			if (shouldAffectDerivationTimeStamp)
			{
				program.Catalog.UpdateCacheTimeStamp();
				program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: alter {1}operator {2}", program.Catalog.CacheTimeStamp.ToString(), operatorValue is Schema.AggregateOperator ? "aggregate " : "", statement.OperatorSpecifier));
				program.Catalog.UpdatePlanCacheTimeStamp();
			}

			program.CatalogDeviceSession.UpdateCatalogObject(operatorValue);
		}
    }
    
    public class AlterOperatorNode : AlterOperatorNodeBase
    {
		// AlterOperatorStatement
		protected AlterOperatorStatement _alterOperatorStatement;
		public AlterOperatorStatement AlterOperatorStatement
		{
			get { return _alterOperatorStatement; }
			set { _alterOperatorStatement = value; }
		}

		/// <summary>The text of the new body as it was written, or null where the statement gives none.</summary>
		public string BlockText { get; set; }

		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			Schema.Operator operatorValue = FindOperator(plan, _alterOperatorStatement.OperatorSpecifier);
			plan.CheckRight(operatorValue.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			Schema.Operator operatorValue = FindOperator(program.Plan, _alterOperatorStatement.OperatorSpecifier);
			bool altersBlock = (_alterOperatorStatement.Block.AlterClassDefinition != null) || (_alterOperatorStatement.Block.Block != null);
			AlterOperator
			(
				program, 
				operatorValue, 
				_alterOperatorStatement, 
				ShouldAffectDerivationTimeStamp, 
				altersBlock ? () => Compiler.AlterOperator(program.Plan, operatorValue, _alterOperatorStatement, BlockText) : null
			);
			return null;
		}
    }
    
    public class AlterAggregateOperatorNode : AlterOperatorNodeBase
    {		
		// AlterAggregateOperatorStatement
		protected AlterAggregateOperatorStatement _alterAggregateOperatorStatement;
		public AlterAggregateOperatorStatement AlterAggregateOperatorStatement
		{
			get { return _alterAggregateOperatorStatement; }
			set { _alterAggregateOperatorStatement = value; }
		}

		/// <summary>The text of each new block as it was written, or null where the statement gives none.</summary>
		public string InitializationText { get; set; }
		public string AggregationText { get; set; }
		public string FinalizationText { get; set; }

		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}

		public override void BindToProcess(Plan plan)
		{
			Schema.Operator operatorValue = FindOperator(plan, _alterAggregateOperatorStatement.OperatorSpecifier);
			plan.CheckRight(operatorValue.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			Schema.Operator operatorValue = FindOperator(program.Plan, _alterAggregateOperatorStatement.OperatorSpecifier);
			if (!(operatorValue is Schema.AggregateOperator))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotAggregateOperator, _alterAggregateOperatorStatement.OperatorSpecifier.OperatorName);
				
			Schema.AggregateOperator aggregateOperator = (Schema.AggregateOperator)operatorValue;
			bool altersBlocks =
				(_alterAggregateOperatorStatement.Initialization.Block != null) || 
				(_alterAggregateOperatorStatement.Aggregation.Block != null) || 
				(_alterAggregateOperatorStatement.Finalization.Block != null) || 
				(_alterAggregateOperatorStatement.Initialization.AlterClassDefinition != null) || 
				(_alterAggregateOperatorStatement.Aggregation.AlterClassDefinition != null) || 
				(_alterAggregateOperatorStatement.Finalization.AlterClassDefinition != null);
			AlterOperator
			(
				program, 
				aggregateOperator, 
				_alterAggregateOperatorStatement, 
				ShouldAffectDerivationTimeStamp, 
				altersBlocks 
					? () => Compiler.AlterAggregateOperator(program.Plan, aggregateOperator, _alterAggregateOperatorStatement, InitializationText, AggregationText, FinalizationText) 
					: null
			);
			return null;
		}
    }
    
    public class AlterConstraintNode : AlterNode
    {		
		// AlterConstraintStatement
		protected AlterConstraintStatement _alterConstraintStatement;
		public AlterConstraintStatement AlterConstraintStatement
		{
			get { return _alterConstraintStatement; }
			set { _alterConstraintStatement = value; }
		}
		
		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.CatalogConstraint))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotConstraint, objectName);
			return objectValue;
		}
		
		public override void BindToProcess(Plan plan)
		{
			Schema.CatalogConstraint constraint = (Schema.CatalogConstraint)FindObject(plan, _alterConstraintStatement.ConstraintName);
			plan.CheckRight(constraint.GetRight(Schema.RightNames.Alter));
			base.BindToProcess (plan);
		}

		public override object InternalExecute(Program program)
		{
			Schema.CatalogConstraint constraint = (Schema.CatalogConstraint)FindObject(program.Plan, _alterConstraintStatement.ConstraintName);
			
			if (_alterConstraintStatement.Expression != null)
			{
				// Holds the recompiled expression while it is validated; AlterConstraint then moves it onto the real
				// constraint, so the stand-in never enters a catalog and is not numbered.
				Schema.CatalogConstraint tempConstraint = new Schema.CatalogConstraint(Schema.Object.UnassignedID, constraint.Name);
				tempConstraint.ConstraintType = constraint.ConstraintType;
				program.Plan.PushCreationObject(tempConstraint);
				try
				{
					tempConstraint.Node = Compiler.Compile(program.Plan, _alterConstraintStatement.Expression);
					
					// Validate the new constraint
					if (tempConstraint.Enforced && !program.ServerProcess.IsLoading() && program.ServerProcess.IsReconciliationEnabled())
					{
						object objectValue;
						try
						{
							objectValue = tempConstraint.Node.Execute(program);
						}
						catch (Exception E)
						{
							throw new RuntimeException(RuntimeException.Codes.ErrorValidatingConstraint, E, tempConstraint.Name);
						}
						
						if (!(bool)objectValue)
							throw new RuntimeException(RuntimeException.Codes.ConstraintViolation, tempConstraint.Name);
					}
					
					program.ServerProcess.ServerSession.Server.RemoveCatalogConstraintCheck(constraint);
					
					program.CatalogDeviceSession.AlterConstraint(constraint, tempConstraint);
				}
				finally
				{
					program.Plan.PopCreationObject();
				}
			}
			
			program.CatalogDeviceSession.AlterMetaData(constraint, _alterConstraintStatement.AlterMetaData);
			program.CatalogDeviceSession.UpdateCatalogObject(constraint);
			return null;
		}
    }
    
    public class AlterReferenceNode : AlterNode
    {		
		public AlterReferenceNode() : base(){}
		public AlterReferenceNode(Schema.Reference reference) : base()
		{
			_reference = reference;
		}
		
		private Schema.Reference _reference;

		// AlterReferenceStatement
		protected AlterReferenceStatement _alterReferenceStatement;
		public AlterReferenceStatement AlterReferenceStatement
		{
			get { return _alterReferenceStatement; }
			set { _alterReferenceStatement = value; }
		}
		
		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.Reference))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotReference, objectName);
			return objectValue;
		}
		
		public override void BindToProcess(Plan plan)
		{
			Schema.Reference reference = (Schema.Reference)FindObject(plan, _alterReferenceStatement.ReferenceName);
			plan.CheckRight(reference.GetRight(Schema.RightNames.Alter));
			base.BindToProcess (plan);
		}

		public override object InternalExecute(Program program)
		{
			if (_reference == null)
				_reference = (Schema.Reference)FindObject(program.Plan, _alterReferenceStatement.ReferenceName);
			
			program.CatalogDeviceSession.AlterMetaData(_reference, _alterReferenceStatement.AlterMetaData);

			_reference.SourceTable.SetShouldReinferReferences(program.CatalogDeviceSession);
			_reference.TargetTable.SetShouldReinferReferences(program.CatalogDeviceSession);

			program.Catalog.UpdatePlanCacheTimeStamp();
			program.Catalog.UpdateDerivationTimeStamp();
			
			program.CatalogDeviceSession.UpdateCatalogObject(_reference);
			
			return null;
		}
    }
    
    public class AlterServerNode : AlterNode
    {		
		// AlterServerStatement
		protected AlterServerStatement _alterServerStatement;
		public AlterServerStatement AlterServerStatement
		{
			get { return _alterServerStatement; }
			set { _alterServerStatement = value; }
		}
		
		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.ServerLink))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotServer, objectName);
			return objectValue;
		}
		
		public override void BindToProcess(Plan plan)
		{
			Schema.ServerLink serverLink = (Schema.ServerLink)FindObject(plan, _alterServerStatement.ServerName);
			plan.CheckRight(serverLink.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			Schema.ServerLink server = (Schema.ServerLink)FindObject(program.Plan, _alterServerStatement.ServerName);
			
			program.CatalogDeviceSession.AlterMetaData(server, _alterServerStatement.AlterMetaData);
			// Recomputes the link's connection settings from the altered metadata, and records the settings it replaces: the metadata
			// instruction AlterMetaData logs restores only the metadata, so a rollback would otherwise leave the settings altered.
			program.CatalogDeviceSession.ApplyServerLinkMetaData(server);
			// Closes this process's connection to the link, so the next use of it connects with the new settings; see UpdateCatalogObject.
			// After the metadata is applied, so a failed alter closes nothing.
			program.CatalogDeviceSession.UpdateCatalogObject(server);

			return null;
		}
    }
    
    public class AlterDeviceNode : AlterNode
    {		
		// AlterDeviceStatement
		protected AlterDeviceStatement _alterDeviceStatement;
		public AlterDeviceStatement AlterDeviceStatement
		{
			get { return _alterDeviceStatement; }
			set { _alterDeviceStatement = value; }
		}
		
		protected override Schema.Object FindObject(Plan plan, string objectName)
		{
			Schema.Object objectValue = base.FindObject(plan, objectName);
			if (!(objectValue is Schema.Device))
				throw new RuntimeException(RuntimeException.Codes.ObjectNotDevice, objectName);
			return objectValue;
		}
		
		private Schema.ScalarType FindScalarType(Program program, string scalarTypeName)
		{
			Schema.IDataType dataType = Compiler.CompileTypeSpecifier(program.Plan, new ScalarTypeSpecifier(scalarTypeName));
			if (!(dataType is Schema.ScalarType))
				throw new CompilerException(CompilerException.Codes.ScalarTypeExpected);
			return (Schema.ScalarType)dataType;
		}

		public override void BindToProcess(Plan plan)
		{
			Schema.Device device = (Schema.Device)FindObject(plan, _alterDeviceStatement.DeviceName);
			plan.CheckRight(device.GetRight(Schema.RightNames.Alter));
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			Schema.Device device = (Schema.Device)FindObject(program.Plan, _alterDeviceStatement.DeviceName);
			program.ServerProcess.EnsureDeviceStarted(device);
			
			if (_alterDeviceStatement.AlterClassDefinition != null)
				program.CatalogDeviceSession.AlterClassDefinition(device.ClassDefinition, _alterDeviceStatement.AlterClassDefinition, device);

			foreach (DropDeviceScalarTypeMap deviceScalarTypeMap in _alterDeviceStatement.DropDeviceScalarTypeMaps)
			{
				Schema.ScalarType scalarType = FindScalarType(program, deviceScalarTypeMap.ScalarTypeName);
				Schema.DeviceScalarType deviceScalarType = device.ResolveDeviceScalarType(program.Plan, scalarType);
				if (deviceScalarType != null)
				{
					Schema.CatalogObjectHeaders headers = program.CatalogDeviceSession.SelectGeneratedObjects(deviceScalarType.ID);
					for (int index = 0; index < headers.Count; index++)
					{
						Schema.DeviceOperator operatorValue = program.CatalogDeviceSession.ResolveCatalogObject(headers[index].ID) as Schema.DeviceOperator;
						CheckNoDependents(program, operatorValue);
						program.CatalogDeviceSession.DropDeviceOperator(operatorValue);
					}
					
					CheckNoDependents(program, deviceScalarType);
					program.CatalogDeviceSession.DropDeviceScalarType(deviceScalarType);
				}
			}
				
			foreach (DropDeviceOperatorMap deviceOperatorMap in _alterDeviceStatement.DropDeviceOperatorMaps)
			{
				Schema.Operator operatorValue = Compiler.ResolveOperatorSpecifier(program.Plan, deviceOperatorMap.OperatorSpecifier);
				Schema.DeviceOperator deviceOperator = device.ResolveDeviceOperator(program.Plan, operatorValue);
				if (deviceOperator != null)
				{
					CheckNoDependents(program, deviceOperator);
					program.CatalogDeviceSession.DropDeviceOperator(deviceOperator);
				}
			}
			
			foreach (AlterDeviceScalarTypeMap deviceScalarTypeMap in _alterDeviceStatement.AlterDeviceScalarTypeMaps)
			{
				Schema.ScalarType scalarType = FindScalarType(program, deviceScalarTypeMap.ScalarTypeName);
				Schema.DeviceScalarType deviceScalarType = device.ResolveDeviceScalarType(program.Plan, scalarType);
				if (deviceScalarTypeMap.AlterClassDefinition != null)
					program.CatalogDeviceSession.AlterClassDefinition(deviceScalarType.ClassDefinition, deviceScalarTypeMap.AlterClassDefinition, deviceScalarType);
				program.CatalogDeviceSession.AlterMetaData(deviceScalarType, deviceScalarTypeMap.AlterMetaData);
				program.CatalogDeviceSession.UpdateCatalogObject(deviceScalarType);
			}
				
			foreach (AlterDeviceOperatorMap deviceOperatorMap in _alterDeviceStatement.AlterDeviceOperatorMaps)
			{
				Schema.Operator operatorValue = Compiler.ResolveOperatorSpecifier(program.Plan, deviceOperatorMap.OperatorSpecifier);
				Schema.DeviceOperator deviceOperator = device.ResolveDeviceOperator(program.Plan, operatorValue);
				if (deviceOperatorMap.AlterClassDefinition != null)
					program.CatalogDeviceSession.AlterClassDefinition(deviceOperator.ClassDefinition, deviceOperatorMap.AlterClassDefinition, deviceOperator);
				program.CatalogDeviceSession.AlterMetaData(deviceOperator, deviceOperatorMap.AlterMetaData);
				program.CatalogDeviceSession.UpdateCatalogObject(deviceOperator);
			}
				
			foreach (DeviceScalarTypeMap deviceScalarTypeMap in _alterDeviceStatement.CreateDeviceScalarTypeMaps)
			{
				Schema.DeviceScalarType scalarType = Compiler.CompileDeviceScalarTypeMap(program.Plan, device, deviceScalarTypeMap);
				if (!program.ServerProcess.InLoadingContext())
				{
					Schema.DeviceScalarType existingScalarType = device.ResolveDeviceScalarType(program.Plan, scalarType.ScalarType);
					if ((existingScalarType != null) && existingScalarType.IsGenerated)
					{
						CheckNoDependents(program, existingScalarType); // TODO: These could be updated to point to the new scalar type
						program.CatalogDeviceSession.DropDeviceScalarType(existingScalarType);
					}
				}
				program.CatalogDeviceSession.CreateDeviceScalarType(scalarType);
				
				if (!program.ServerProcess.InLoadingContext())
					Compiler.CompileDeviceScalarTypeMapOperatorMaps(program.Plan, device, scalarType);
			}
				
			foreach (DeviceOperatorMap deviceOperatorMap in _alterDeviceStatement.CreateDeviceOperatorMaps)
			{
				Schema.DeviceOperator deviceOperator = Compiler.CompileDeviceOperatorMap(program.Plan, device, deviceOperatorMap);
				if (!program.ServerProcess.InLoadingContext())
				{
					Schema.DeviceOperator existingDeviceOperator = device.ResolveDeviceOperator(program.Plan, deviceOperator.Operator);
					if ((existingDeviceOperator != null) && existingDeviceOperator.IsGenerated)
					{
						CheckNoDependents(program, existingDeviceOperator); // TODO: These could be updated to point to the new operator
						program.CatalogDeviceSession.DropDeviceOperator(existingDeviceOperator);
					}
				}
				
				program.CatalogDeviceSession.CreateDeviceOperator(deviceOperator);
			}
				
			if (_alterDeviceStatement.ReconciliationSettings != null)
			{
				if (_alterDeviceStatement.ReconciliationSettings.ReconcileModeSet)
					program.CatalogDeviceSession.SetDeviceReconcileMode(device, _alterDeviceStatement.ReconciliationSettings.ReconcileMode);
				
				if (_alterDeviceStatement.ReconciliationSettings.ReconcileMasterSet)
					program.CatalogDeviceSession.SetDeviceReconcileMaster(device, _alterDeviceStatement.ReconciliationSettings.ReconcileMaster);
			}
				
			program.CatalogDeviceSession.AlterMetaData(device, _alterDeviceStatement.AlterMetaData);
			program.CatalogDeviceSession.UpdateCatalogObject(device);

			// Compiling asks the device whether it can run each node (PlanNode.DetermineDevice, which calls Device.Prepare) and
			// keeps that answer and the device's translation of the node in the plan, decided from the class settings and the
			// scalar type and operator maps this statement changes. After the change, for the reason in DropDeviceNode.
			// NOTE: a device scalar type or operator map is a catalog object of its own, stored as the alter device statement that
			// creates it, so the catalog's lazy load of one runs this node and flushes every session's cached plans - as the load
			// of a stored operator has always done through CreateOperatorNode. A SQL device has many maps, so a cold server warms
			// up with one flush per map first used. Unmeasured and correctness-neutral; if plan-cache churn on a cold server ever
			// shows up, gate this bump on program.ServerProcess.ShouldAffectTimeStamp, which is already false inside the
			// time-stamp-safe context the load enters (ServerCatalogDeviceSession.LoadPersistentObject) and true for every user
			// statement and every library registration, which would go on bumping as they do now.
			program.Catalog.UpdatePlanCacheTimeStamp();

			return null;
		}
    }
    
	public abstract class DropObjectNode : DDLNode
	{
		protected void CheckNotSystem(Program program, Schema.Object objectValue)
		{
			if (objectValue.IsSystem && !program.Plan.User.IsSystemUser())
				throw new RuntimeException(RuntimeException.Codes.ObjectIsSystem, objectValue.Name);
		}
	}
	
	public abstract class DropTableVarNode : DropObjectNode
	{
		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		protected void DropSourceReferences(Program program, Schema.TableVar tableVar)
		{
			BlockNode blockNode = new BlockNode();
			if (tableVar.HasReferences())
				foreach (Schema.ReferenceBase reference in tableVar.References)
					if (reference.SourceTable.Equals(tableVar) && !reference.IsDerived)
					blockNode.Nodes.Add(Compiler.Compile(program.Plan, reference.EmitDropStatement(EmitMode.ForCopy)));
				
			blockNode.Execute(program);
		}
		
		protected void DropEventHandlers(Program program, Schema.TableVar tableVar)
		{
			BlockNode blockNode = new BlockNode();
			List<Schema.DependentObjectHeader> headers = program.CatalogDeviceSession.SelectObjectDependents(tableVar.ID, false);
			for (int index = 0; index < headers.Count; index++)
			{
				Schema.DependentObjectHeader header = headers[index];
				if ((header.ObjectType == "TableVarEventHandler") || (header.ObjectType == "TableVarColumnEventHandler"))
					blockNode.Nodes.Add(Compiler.Compile(program.Plan, ((Schema.EventHandler)program.CatalogDeviceSession.ResolveObject(header.ID)).EmitDropStatement(EmitMode.ForCopy)));
			}
			
			blockNode.Execute(program);
		}
		
		public static void RemoveDeferredConstraintChecks(Program program, Schema.TableVar tableVar)
		{
			program.ServerProcess.ServerSession.Server.RemoveDeferredConstraintChecks(tableVar);
		}
	}
    
    public class DropTableNode : DropTableVarNode
    {
		public DropTableNode() : base(){}
		public DropTableNode(Schema.BaseTableVar table) : base()
		{
			Table = table;
		}
		
		public DropTableNode(Schema.BaseTableVar table, bool shouldAffectDerivationTimeStamp) : base()
		{
			Table = table;
			ShouldAffectDerivationTimeStamp = shouldAffectDerivationTimeStamp;
		}
						
		// Table
		private Schema.BaseTableVar _table;
		public Schema.BaseTableVar Table 
		{ 
			get { return _table; } 
			set 
			{ 
				_table = value; 
				_device = _table == null ? null : _table.Device;
			}
		}
		
		public override void DeterminePotentialDevice(Plan plan)
		{
			_potentialDevice = _table.Device;
		}

		public override void DetermineDevice(Plan plan)
		{
			base.DetermineDevice(plan);
			DeviceSupported = false;
		}

		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_table.GetRight(Schema.RightNames.Drop));
			if (_device != null)
				plan.CheckRight(_device.GetRight(Schema.RightNames.DropStore));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				CheckNotSystem(program, _table);
				program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, _table);
				DropSourceReferences(program, _table);
				DropEventHandlers(program, _table);
				CheckNoDependents(program, _table);

				RemoveDeferredConstraintChecks(program, _table);

				program.CatalogDeviceSession.DropTable(_table);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
                    program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: drop table {1}", program.Catalog.CacheTimeStamp.ToString(), _table.Name));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}
				return null;
			}
		}
    }
    
    public class DropViewNode : DropTableVarNode
    {		
		public DropViewNode() : base() {}
		public DropViewNode(Schema.DerivedTableVar derivedTableVar) : base()
		{
			_derivedTableVar = derivedTableVar;
		}
		
		public DropViewNode(Schema.DerivedTableVar derivedTableVar, bool shouldAffectDerivationTimeStamp)
		{
			_derivedTableVar = derivedTableVar;
			ShouldAffectDerivationTimeStamp = shouldAffectDerivationTimeStamp;
		}
		
		private Schema.DerivedTableVar _derivedTableVar;
		public Schema.DerivedTableVar DerivedTableVar
		{
			get { return _derivedTableVar; }
			set { _derivedTableVar = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_derivedTableVar.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				CheckNotSystem(program, _derivedTableVar);
				program.ServerProcess.ServerSession.Server.ATDevice.ReportTableChange(program.ServerProcess, _derivedTableVar);
				DropSourceReferences(program, _derivedTableVar);
				DropEventHandlers(program, _derivedTableVar);
				CheckNoDependents(program, _derivedTableVar);

				RemoveDeferredConstraintChecks(program, _derivedTableVar);

				program.CatalogDeviceSession.DropView(_derivedTableVar);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
                    program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: drop view {1}", program.Catalog.CacheTimeStamp.ToString(), _derivedTableVar.Name));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}

				return null;
			}
		}
    }


    public class DropScalarTypeNode : DropObjectNode
	{		
		private Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}

		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_scalarType.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}
		
		private void DropChildObjects(Program program, Schema.ScalarType scalarType)
		{
			AlterScalarTypeStatement statement = new AlterScalarTypeStatement();
			statement.ScalarTypeName = scalarType.Name;

			// Drop Constraints
			foreach (Schema.ScalarTypeConstraint constraint in scalarType.Constraints)
				statement.DropConstraints.Add(new DropConstraintDefinition(constraint.Name));
				
			// Drop Default
			if (scalarType.Default != null)
				statement.Default = new DropDefaultDefinition();
				
			// Drop Specials
			foreach (Schema.Special special in scalarType.Specials)
				statement.DropSpecials.Add(new DropSpecialDefinition(special.Name));
				
			Compiler.Compile(program.Plan, statement).Execute(program);
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				CheckNotSystem(program, _scalarType);
				
				DropChildObjects(program, _scalarType);

				// If the ScalarType has dependents, prevent its destruction
				DropGeneratedDependents(program, _scalarType);
				CheckNoDependents(program, _scalarType);
				
				program.CatalogDeviceSession.DropScalarType(_scalarType);
				program.Catalog.OperatorResolutionCache.Clear(_scalarType, _scalarType);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
					program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: drop scalar {1}", program.Catalog.CacheTimeStamp.ToString(), _scalarType.Name));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}
				return null;
			}
		}
	}
    
	public class DropOperatorNode : DropObjectNode
	{
		public DropOperatorNode() : base(){}
		public DropOperatorNode(Schema.Operator operatorValue) : base()
		{
			_dropOperator = operatorValue;
		}
		
		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		// OperatorSpecifier
		protected OperatorSpecifier _operatorSpecifier;
		public OperatorSpecifier OperatorSpecifier
		{
			get { return _operatorSpecifier; }
			set { _operatorSpecifier = value; }
		}
		
		// Operator
		protected Schema.Operator _dropOperator;
		public Schema.Operator DropOperator
		{
			get { return _dropOperator; }
			set { _dropOperator = value; }
		}
		
		/// <summary>True where the engine drops the operator as a part of dropping or altering what it was generated for, rather than for a statement that names the operator.</summary>
		/// <remarks>What the operator was generated for is then going too, or is about to be given another operator and stored, so its use of this one neither refuses the drop nor needs clearing.</remarks>
		public bool IsOwnerChanging { get; set; }
		
		/// <summary>Sets <see cref="IsOwnerChanging"/> on every operator drop in a compiled drop script.</summary>
		/// <remarks>The whole script, and not only the drops of one type's operators: it also drops what depends on the type, which can be a type like it with operators of its own.</remarks>
		public static void MarkOwnerIsChanging(PlanNode node)
		{
			if (node is DropOperatorNode dropOperatorNode)
				dropOperatorNode.IsOwnerChanging = true;
			for (int index = 0; index < node.NodeCount; index++)
				MarkOwnerIsChanging(node.Nodes[index]);
		}
		
		/// <summary>Refuses to drop an operator that its representation, property or special refers to.</summary>
		/// <remarks>
		/// Clearing the reference instead, as is done for a type's own operators, is no answer for these: a representation is
		/// stored with the code of its selector and accessors, and a special is loaded, altered and dropped through its two operators.
		/// </remarks>
		private void CheckOwnerCanDoWithout(Schema.Object owner)
		{
			int operatorID = _dropOperator.ID;
			bool isNeeded =
				((owner is Schema.Representation representation) && (representation.SelectorID == operatorID))
					|| ((owner is Schema.Property property) && ((property.ReadAccessorID == operatorID) || (property.WriteAccessorID == operatorID)))
					|| ((owner is Schema.Special special) && ((special.SelectorID == operatorID) || (special.ComparerID == operatorID)));
			if (isNeeded)
				throw new CompilerException(CompilerException.Codes.ObjectHasDependents, _dropOperator.Name, ExceptionUtility.StringsToCommaList(new[] { owner.Description }));
		}
		
		/// <summary>Drops the maps that were generated for the operator in the devices its type is mapped into. A map somebody declared refuses the drop.</summary>
		/// <remarks>
		/// A map is recorded as depending on what the operator was generated for, so it is found among the dependents of that. The
		/// header of one names the class of the map, which a device library declares, so only the resolved object says that it is a map.
		/// A dependent that is a part of another object, as a constraint or a column is, is never a map, and is skipped because it may
		/// not resolve: a statement that drops a constraint and then a special has taken the constraint from the type in memory, while
		/// the store lists it until the statement ends and the type is stored again.
		/// NOTE: this loads every other dependent of the type into the catalog cache, and starts the device of any that is in one. A
		/// comparison is normally replaced before the type has any; if dropping one ever shows up as slow, or fails because a
		/// device is out of reach, read the operator's maps from the store's DAEDeviceObjects table instead.
		/// </remarks>
		private void DropDeviceOperatorMaps(Program program, Schema.Object owner)
		{
			int dependencyID = owner is Schema.Property property ? property.Representation.ID : owner.ID;
			List<Schema.DeviceOperator> maps = new List<Schema.DeviceOperator>();
			foreach (Schema.DependentObjectHeader header in program.CatalogDeviceSession.SelectObjectDependents(dependencyID, false))
				if ((header.CatalogObjectID < 0) && (header.ResolveObject(program.CatalogDeviceSession) is Schema.DeviceOperator map) && (map.Operator.ID == _dropOperator.ID))
				{
					if (!map.IsGenerated)
						throw new CompilerException(CompilerException.Codes.ObjectHasDependents, _dropOperator.Name, ExceptionUtility.StringsToCommaList(new[] { map.Description }));
					maps.Add(map);
				}
			
			foreach (Schema.DeviceOperator map in maps)
			{
				CheckNoDependents(program, map);
				program.CatalogDeviceSession.DropDeviceOperator(map);
			}
		}
		
		/// <summary>Drops the sorts the engine made for the type out of the operator, so that the next use of the type makes them out of what the operator is replaced with.</summary>
		/// <remarks>Refused where something depends on such a sort, a key over the type for instance, as the drop of a comparison the application declared is.</remarks>
		private void DropSortsMadeFrom(Program program, Schema.ScalarType scalarType)
		{
			if ((scalarType.UniqueSort == null) && (scalarType.UniqueSortID >= 0))
				program.CatalogDeviceSession.ResolveCatalogObject(scalarType.UniqueSortID);
			if ((scalarType.UniqueSort != null) && Calls(scalarType.UniqueSort.CompareNode, _dropOperator.ID))
				new DropSortNode { ScalarType = scalarType, IsUnique = true }.Execute(program);
			
			if ((scalarType.EqualitySort == null) && (scalarType.EqualitySortID >= 0))
				program.CatalogDeviceSession.ResolveCatalogObject(scalarType.EqualitySortID);
			if ((scalarType.EqualitySort != null) && Calls(scalarType.EqualitySort.CompareNode, _dropOperator.ID))
				new DropSortNode { ScalarType = scalarType, IsEquality = true }.Execute(program);
		}
		
		private static bool Calls(PlanNode node, int operatorID)
		{
			if ((node is InstructionNodeBase instructionNode) && (instructionNode.Operator != null) && (instructionNode.Operator.ID == operatorID))
				return true;
			for (int index = 0; index < node.NodeCount; index++)
				if (Calls(node.Nodes[index], operatorID))
					return true;
			return false;
		}
		
		public override void BindToProcess(Plan plan)
		{
			if (_dropOperator == null)
				_dropOperator = Compiler.ResolveOperatorSpecifier(plan, _operatorSpecifier);
			plan.CheckRight(_dropOperator.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			if (_dropOperator == null)
				_dropOperator = Compiler.ResolveOperatorSpecifier(program.Plan, _operatorSpecifier);
				
			CheckNotSystem(program, _dropOperator);
			program.ServerProcess.ServerSession.Server.ATDevice.ReportOperatorChange(program.ServerProcess, _dropOperator);

			// What uses a generated operator is recorded as using what it was generated for (Plan.AttachDependency), so neither of the
			// two checks after this one sees it. Not in a loading context, where an operator only leaves the cache
			// (CatalogDeviceSession.ClearCachedCatalogObjects) and the store still has it and everything that uses it.
			Schema.Object owner = null;
			if (_dropOperator.IsGenerated && (_dropOperator.GeneratorID >= 0) && !program.ServerProcess.InLoadingContext())
				owner = _dropOperator.ResolveGenerator(program.CatalogDeviceSession);
			Schema.ScalarType ownerType = IsOwnerChanging ? null : owner as Schema.ScalarType;
			if (owner != null)
			{
				if (!IsOwnerChanging)
					CheckOwnerCanDoWithout(owner);
				// The sorts first: a refusal in either step leaves the steps before it done, and a sort is made again when it is next needed.
				if (ownerType != null)
					DropSortsMadeFrom(program, ownerType);
				DropDeviceOperatorMaps(program, owner);
			}

			DropGeneratedSorts(program, _dropOperator);
			CheckNoDependents(program, _dropOperator);
			
			program.CatalogDeviceSession.DropOperator(_dropOperator);
			if (ownerType != null)
				program.CatalogDeviceSession.ClearScalarTypeGeneratedOperator(ownerType, _dropOperator);
			
			if (ShouldAffectDerivationTimeStamp)
			{
				program.Catalog.UpdateCacheTimeStamp();
                program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: drop operator {1}", program.Catalog.CacheTimeStamp.ToString(), _operatorSpecifier));					
				program.Catalog.UpdatePlanCacheTimeStamp();
			}
			return null;
		}
	}
    
	public class DropConstraintNode : DropObjectNode
	{		
		private Schema.CatalogConstraint _constraint;
		public Schema.CatalogConstraint Constraint
		{
			get { return _constraint; }
			set { _constraint = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_constraint.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				CheckNotSystem(program, _constraint);
				CheckNoDependents(program, _constraint);
					
				program.ServerProcess.ServerSession.Server.RemoveCatalogConstraintCheck(_constraint);
				
				program.CatalogDeviceSession.DropConstraint(_constraint);

				// As in DropDeviceNode: a cached create constraint plan holds the Schema.CatalogConstraint the compiler built,
				// with the expression compiled against the catalog as it then stood, so without this the next run of that text
				// re-registers the constraint just dropped rather than compiling it afresh. Enforcement itself needs no bump:
				// a modification reads TableVar.CatalogConstraints as it runs (TableNode.ValidateCatalogConstraints), so the
				// detach this drop does is seen by plans already compiled.
				program.Catalog.UpdatePlanCacheTimeStamp();

				return null;
			}
		}
	}
    
	public class DropReferenceNode : DropObjectNode
	{		
		public DropReferenceNode() : base(){}
		public DropReferenceNode(Schema.Reference reference) : base()
		{
			_reference = reference;
		}

		private bool _shouldAffectDerivationTimeStamp = true;
		public bool ShouldAffectDerivationTimeStamp
		{
			get { return _shouldAffectDerivationTimeStamp; }
			set { _shouldAffectDerivationTimeStamp = value; }
		}
		
		private Schema.Reference _reference;
		
		private string _referenceName;
		public string ReferenceName
		{
			get { return _referenceName; }
			set { _referenceName = value; }
		}

		public override void BindToProcess(Plan plan)
		{
			if (_reference == null)
				_reference = (Schema.Reference)Compiler.ResolveCatalogIdentifier(plan, _referenceName);
			plan.CheckRight(_reference.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			if (_reference == null)
				_reference = (Schema.Reference)Compiler.ResolveCatalogIdentifier(program.Plan, _referenceName);

			lock (program.Catalog)
			{
				CheckNotSystem(program, _reference);
				CheckNoDependents(program, _reference);
				
				program.CatalogDeviceSession.DropReference(_reference);

				if (ShouldAffectDerivationTimeStamp)
				{
					program.Catalog.UpdateCacheTimeStamp();
					program.ServerProcess.ServerSession.Server.LogMessage(String.Format("Catalog CacheTimeStamp updated to {0}: drop  reference {1}", program.Catalog.CacheTimeStamp.ToString(), _referenceName));
					program.Catalog.UpdatePlanCacheTimeStamp();
					program.Catalog.UpdateDerivationTimeStamp();
				}
				return null;
			}
		}
	}
    
	public class DropServerNode : DropObjectNode
	{		
		private Schema.ServerLink _serverLink;
		public Schema.ServerLink ServerLink
		{
			get { return _serverLink; }
			set { _serverLink = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_serverLink.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				// TODO: Drop server link users
				
				CheckNotSystem(program, _serverLink);
				CheckNoDependents(program, _serverLink);
				
				program.CatalogDeviceSession.DeleteCatalogObject(_serverLink);

				// As in DropDeviceNode: a cached create server plan holds the Schema.ServerLink the compiler built, so without this
				// the next run of that text re-registers the link just dropped, under the host, instance, port and credentials an
				// alter in between gave it rather than the ones the statement carries.
				program.Catalog.UpdatePlanCacheTimeStamp();
			}
			
			// Outside the catalog lock, because the close makes a network call to the other server and the catalog lock is never held
			// across a wait; after the checks, so a refused drop closes nothing. Inside a transaction the close waits for the outermost
			// commit, and is discarded if the drop rolls back.
			program.CatalogDeviceSession.CloseRemoteSession(_serverLink);
			
			return null;
		}
	}
    
	public class DropDeviceNode : DropObjectNode
	{
		private Schema.Device _dropDevice;
		public Schema.Device DropDevice
		{
			get { return _dropDevice; }
			set { _dropDevice = value; }
		}
		
		public override void BindToProcess(Plan plan)
		{
			plan.CheckRight(_dropDevice.GetRight(Schema.RightNames.Drop));
			base.BindToProcess(plan);
		}

		public override object InternalExecute(Program program)
		{
			lock (program.Catalog)
			{
				CheckNotSystem(program, _dropDevice);
				CheckNoBaseTableVarDependents(program, _dropDevice);

				// NOTE: the maps go before CheckNoDependents because they are dependents it would report; so a drop that fails that check inside an explicit transaction leaves the maps dropped until the transaction rolls back. A failed statement keeps its earlier steps in every multi-step DDL node; revisit if statement-level atomicity is ever decided.
				DropDeviceMaps(program, _dropDevice);
				CheckNoDependents(program, _dropDevice);
				
				// After the checks: a failed drop leaves no pending stop behind in the open transaction (a failed statement does not roll it back)
				program.CatalogDeviceSession.StopDevice(_dropDevice);
				program.CatalogDeviceSession.DropDevice(_dropDevice);

				// A cached create device plan holds the Schema.Device the compiler built, not the statement text, so without this
				// the next run of that text re-registers the device just dropped - carrying whatever an alter in between did to it,
				// and its object ID. After the change, never before: K33 records that a plan compiled in between would otherwise
				// survive with the new stamp.
				program.Catalog.UpdatePlanCacheTimeStamp();

				return null;
			}
		}
	}
}
