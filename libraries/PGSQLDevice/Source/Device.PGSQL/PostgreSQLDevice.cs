using System;
using System.IO;
using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Device.SQL;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Language.SQL;
using Alphora.Dataphor.DAE.Language.PGSQL;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using Alphora.Dataphor.DAE.Schema;
using Alphora.Dataphor.DAE.Server;
using ColumnExpression = Alphora.Dataphor.DAE.Language.SQL.ColumnExpression;
using DropIndexStatement = Alphora.Dataphor.DAE.Language.PGSQL.DropIndexStatement;
using SelectStatement = Alphora.Dataphor.DAE.Language.SQL.SelectStatement;

namespace Alphora.Dataphor.DAE.Device.PGSQL
{
    
    public class PostgreSQLDevice : SQLDevice
    {
        public static string CEnsureDatabase =
			@"select count(*) from pg_database where datname = '{0}'";
        public static string CCreateDatabase =
            @"create database ""{0}""";
        
        protected string _database = "postgres"; // default to stock 'postgres' database
        protected string _port = "5432";

        // TODO: The major version for Postgres needs to reflect its first
        // 2 integers; eg, 9.4 is a major version with its own file format,
        // while 9 is simply a marketing umbrella not suitable for our purposes.
        private int _majorVersion = 9; // default to Postgresql 9 (pending detection)
        protected string _server = "127.0.0.1"; // default to localhost
        protected bool _shouldDetermineVersion = false;
        protected bool _shouldEnsureDatabase = true;
        protected bool _shouldEnsureOperators = true;
        protected bool _shouldReconcileRowGUIDCol;        
        protected string _searchPath;
        

        public PostgreSQLDevice(int iD, string name)
            : base(iD, name)
        {
            SupportsOrderByNullsFirstLast = true;
            IsOrderByInContext = false;
            // T-SQL allows items in the order by list to reference the column aliases used in the query
            UseParametersForCursors = true;
            ShouldNormalizeWhitespace = false;
        }

        public int MajorVersion
        {
            get { return _majorVersion; }
            set { _majorVersion = value; }
        }       

        /// <value>Indicates whether the device should auto-determine the version of the target system.</value>
        public bool ShouldDetermineVersion
        {
            get { return _shouldDetermineVersion; }
            set { _shouldDetermineVersion = value; }
        }

        /// <value>Indicates whether the device should create the database if it does not already exist.</value>
        public bool ShouldEnsureDatabase
        {
            // maybe check and throw to see if it is access because can't create (at least I don't think so) an access database;
            get { return _shouldEnsureDatabase; }
            set { _shouldEnsureDatabase = value; }
        }

       

        /// <value>Indicates whether the device should create the DAE support operators if they do not already exist.</value>       
        public bool ShouldEnsureOperators
        {
            get { return _shouldEnsureOperators; }
            set { _shouldEnsureOperators = value; }
        }

        public string Server
        {
            get { return _server; }
            set { _server = value ?? String.Empty; }
        }

        public string Database
        {
            get { return _database; }
            set { _database = value ?? String.Empty; }
        }
        
        public string SearchPath
        {
            get { return _searchPath; }
            set { _searchPath = value; }
        }

        public string Port
        {
            get { return _port; }
            set { _port = value; }
        }


        protected override void SetMaxIdentifierLength()
        {
            _maxIdentifierLength = 63; // Anything above 63 would be truncated
        }

        protected override void InternalStarted(ServerProcess process)
        {
            string onExecuteConnectStatement = OnExecuteConnectStatement;
            OnExecuteConnectStatement = null;
            try
            {
                if (ShouldDetermineVersion)
                    DetermineVersion(process);

                base.InternalStarted(process);

                InitializeDatabase(process);
            }
            finally
            {
                OnExecuteConnectStatement = onExecuteConnectStatement;
            }
        }

        protected override void RegisterSystemObjectMaps(ServerProcess process)
        {
            base.RegisterSystemObjectMaps(process);

            // Perform system type and operator mapping registration
            // typeof(PostgreSQLDevice).Assembly, not GetType().Assembly: this script is embedded in this
            // assembly only, so in a device class derived from this one in another assembly the stream came back
            // null - and the null check below then skipped the registration silently, leaving the device with no
            // type or operator maps at all.
            using (Stream stream = typeof(PostgreSQLDevice).Assembly.GetManifestResourceStream("SystemCatalog.d4"))
            {
                if (stream != null)
                {
                    var script = new StreamReader(stream).ReadToEnd();
                    RunScript
					(
						process,
                        String.Format(script, Name, "false", false.ToString().ToLower(), false.ToString().ToLower())
					);
                }
            }
        }

		/// <summary>
		/// Runs <paramref name="action"/> over a device session pointed at the stock <c>postgres</c> database, which every
		/// PostgreSQL installation has, and hands it the name of the device's own database.
		/// </summary>
		/// <remarks>
		/// Both callers need the server without going through the device's own database: EnsureDatabase because it is about to
		/// create it, and DetermineVersion because the start sequence runs it first and the database may therefore not be there
		/// yet - asked of a database that does not exist, either fails with PostgreSQL 3D000 and takes the device's start with
		/// it. The Database property is what the connection string is built from, so the swap has to enclose the session as
		/// well as the statement; it used to enclose only the statement here, which worked only because a device session opens
		/// its connection lazily. The SQL Server device does the same thing with master, in the same two places.
		/// </remarks>
		protected void ExecuteAgainstStockDatabase(ServerProcess process, Action<SQLDeviceSession, string> action)
		{
			var database = Database;
			Database = "postgres";
			try
			{
				var deviceSession = (SQLDeviceSession)Connect(process, process.ServerSession.SessionInfo);
				try
				{
					action(deviceSession, database);
				}
				finally
				{
					Disconnect(deviceSession);
				}
			}
			finally
			{
				Database = database;
			}
		}

		protected void EnsureDatabase(ServerProcess process)
		{
			ExecuteAgainstStockDatabase
			(
				process,
				(deviceSession, database) =>
				{
					// Detect if the database exists
					bool exists;
					SQLCursor cursor = deviceSession.Connection.Open(String.Format(CEnsureDatabase, database));
					try
					{
						cursor.Next();
						exists = (long)cursor[0] > 0;
					}
					finally
					{
						cursor.Command.Connection.Close(cursor);
					}

					// If not, attempt to create it
					if (!exists)
						deviceSession.Connection.Execute(String.Format(CCreateDatabase, database));
				}
			);
		}

		/// <remarks>
		/// Against the stock postgres database rather than the device's own; see ExecuteAgainstStockDatabase for why. Nothing
		/// could see that this asked the wrong database while ShouldDetermineVersion defaulted off and nothing in the
		/// repository connected; LivePGSQLDeviceTest.TheDeviceReadsTheServerVersion turns it on and is the reproduction.
		/// </remarks>
		protected void DetermineVersion(ServerProcess process)
		{
			ExecuteAgainstStockDatabase
			(
				process,
				(deviceSession, database) =>
				{
					// The device's own database name is not needed here; only the connection had to avoid it.
					SQLCursor cursor = deviceSession.Connection.Open("SELECT version()");
					try
					{
						// Guarded, as the SQL Server device's guards it: version() answering nothing, or answering something
						// without a space in it, would otherwise come back as an index out of range from inside a device start.
						if (cursor.Next())
						{
							var rawVersion = Convert.ToString(cursor[0]);
							var words = rawVersion.Split(' ');
							var version = words.Length > 1 ? words[1] : String.Empty;

							if (version.IndexOf('.') > 0)
								_majorVersion = Convert.ToInt32(version.Substring(0, version.IndexOf('.')));
						}
					}
					finally
					{
						cursor.Command.Connection.Close(cursor);
					}
				}
			);
		}

        protected void InitializeDatabase(ServerProcess process)
        {
            // access checks should go here maybe?

            // Create the database, if necessary
            if (ShouldEnsureDatabase)
                EnsureDatabase(process);

            // Run the initialization script, if specified
			if (ShouldEnsureOperators)
                EnsureOperators(process);
        }

        protected void EnsureOperators(ServerProcess process)
        {
            // no access
            var deviceSession = (SQLDeviceSession)Connect(process, process.ServerSession.SessionInfo);
            try
            {
                SQLConnection connection = deviceSession.Connection;
                if (!connection.InTransaction)
                    connection.BeginTransaction(SQLIsolationLevel.Serializable);
                try
                {
                    using (SQLCommand command = connection.CreateCommand(false))
                    {
                        // typeof(PostgreSQLDevice).Assembly, not GetType().Assembly: this script is embedded in
                        // this assembly only; RegisterSystemObjectMaps above says what a derived device saw.
                        using (Stream stream = typeof(PostgreSQLDevice).Assembly.GetManifestResourceStream("SystemCatalog.sql"))
                        {
                            if (stream != null)
                            {
                                var systemCatalog = new StreamReader(stream).ReadToEnd();
                                if (systemCatalog.Length > 0)
                                {
                                    var batches = SQLUtility.ProcessBatches(systemCatalog, @"\");
                                    foreach (string batch in batches)
                                    {
                                        command.Statement = batch;
                                        command.Execute();
                                    }
                                }
                            }
                        }
                    }
                    connection.CommitTransaction();
                }
                catch
                {
                    connection.RollbackTransaction();
                    throw;
                }
            }
            finally
            {
                Disconnect(deviceSession);
            }
        }

        protected override DeviceSession InternalConnect(ServerProcess serverProcess,
                                                         DeviceSessionInfo deviceSessionInfo)
        {
            return new PostgreSQLDeviceSession(this, serverProcess, deviceSessionInfo);
        }

        protected override Statement TranslateDropIndex(SQLDevicePlan plan, TableVar tableVar, Key key)
        {
            var statement = new DropIndexStatement();
            statement.TableSchema = MetaData.GetTag(tableVar.MetaData, "Storage.Schema", Schema);
            statement.TableName = ToSQLIdentifier(tableVar);
            statement.IndexSchema = MetaData.GetTag(key.MetaData, "Storage.Schema", String.Empty);
            statement.IndexName = GetIndexName(statement.TableName, key);
            return statement;
        }

        protected override Statement TranslateDropIndex(SQLDevicePlan plan, TableVar tableVar, Order order)
        {
            var statement = new DropIndexStatement();
            statement.TableSchema = MetaData.GetTag(tableVar.MetaData, "Storage.Schema", Schema);
            statement.TableName = ToSQLIdentifier(tableVar);
            statement.IndexSchema = MetaData.GetTag(order.MetaData, "Storage.Schema", String.Empty);
            statement.IndexName = GetIndexName(statement.TableName, order);
            return statement;
        }

        public override TableSpecifier GetDummyTableSpecifier()
        {
			var selectExpression = new Language.PGSQL.SelectExpression();
			selectExpression.SelectClause = new SelectClause();
			selectExpression.SelectClause.Columns.Add(new ColumnExpression(new ValueExpression(0), "dummy1"));
			return new TableSpecifier(selectExpression, "dummy1");
        }

        // ShouldIncludeColumn
        public override bool ShouldIncludeColumn(Plan plan, string tableName, string columnName, string domainName)
        {
            switch (domainName.ToLower())
            {
                case "smallint":
                case "int":
                case "integer":
                case "bigint":
                case "decimal":
                case "numeric":
                case "float":
                case "real":
                case "double precision":
                case "datetime":
				case "date":
                case "smalldatetime":
                case "money":
                case "smallmoney":
                case "uniqueidentifier":
                case "uuid":
                case "char":
                case "character":
                case "varchar":
                case "nchar":
                case "nvarchar":
				case "character varying":
                case "text":
                case "ntext":
                case "image":
                case "bytea":
                case "varbinary":
                case "timestamp":
				case "timestamp without time zone":
                case "time":
				case "time without time zone":
                    return true;
                // Deliberately absent: "timestamp with time zone" and "time with time zone", because D4 has no
                // time-zone-aware type to map them to at all - the same gap datetimeoffset is on the SQL Server
                // device, where feat-mssql-datetime2-column-mapping is where a device-level type for both would come
                // from. A column of either is excluded, and SQLDevice reports the exclusion in the server log and in
                // the reconciled table variable's Storage.ExcludedColumns tag. The two time-zone-free spellings above
                // were absent for the same kind of reason until bug-pgsql-device-time-is-timestamp settled what a
                // Time column on this device is: the operators this device registers over one are now translated to
                // SQL written against PostgreSQL time, so a reconciled time column is a D4 Time that can be
                // restricted, joined and looked up on like any other.
                //
                // "boolean" is absent too, and that one a PostgreSQL server really does report. This device maps
                // System.Boolean to SQLDevice.SQLBoolean, whose native type is integer, and the shared SQL layer
                // represents a D4 Boolean as the integer 0 or 1 in every statement it writes - a Boolean used as a
                // truth value becomes "<column> = 1", and a Boolean parameter binds an integer. PostgreSQL has no
                // implicit conversion between boolean and integer in either direction, so such a column could be read
                // and ordered by and nothing else: restriction, join, Any, All, ToString and every write fail on the
                // server (measured against PostgreSQL 16.2 - ten of twelve operations). The integer column this device
                // creates for a D4 Boolean is a compatibility surface and stays an integer, which
                // docs/architecture/devices/postgresql-device.md records, so excluding the adopted column is the
                // device's established answer for a type it cannot fully support rather than a new policy;
                // feat-pgsql-device-native-boolean-columns is where taking the column would come from, and needs a
                // seam in the shared layer as well as a type class here.
                //
                // Of the names above, a PostgreSQL server can report only the canonical spellings its
                // information_schema normalizes every column to: smallint, integer, bigint, numeric, real,
                // double precision, date, money, uuid, character, character varying, text, bytea, timestamp
                // without time zone and time without time zone. The rest are dead there, either because PostgreSQL
                // has no such type at all (datetime, smalldatetime, smallmoney, uniqueidentifier, nchar, nvarchar,
                // ntext, image, varbinary) or because it accepts the spelling in a create table statement and
                // reports the column under a canonical name instead (int, decimal, float, char, varchar, timestamp,
                // time). Every one of them is kept because each has a matching arm in FindScalarType, so no column
                // can fail through one, and because a PostgreSQL-compatible server may report one;
                // DeviceColumnTypeMappingTests records which names are which.
                default:
                    return false;
            }
        }

        // FindScalarType
        public override ScalarType FindScalarType(Plan plan, string domainName, int length, MetaData metaData)
        {
            switch (domainName.ToLower())
            {
                // No "boolean" arm, deliberately: the comment in ShouldIncludeColumn above says why a server's boolean
                // column is left out of the table variable rather than mapped, and the two switches have to agree -
                // a name this one maps that the filter rejects is dropped whatever the mapping would make of it.
                case "smallint":
                    return plan.DataTypes.SystemShort;
                case "int":
                case "integer":
                    return plan.DataTypes.SystemInteger;
                case "bigint":
                    return plan.DataTypes.SystemLong;
                // NOTE: a double precision value whose magnitude or precision a D4 Decimal cannot hold does not
                // survive the read. The float and real arms have had that hazard in both SQL devices since they
                // were written, so it is pre-existing behaviour rather than something double precision introduces;
                // if a deployment ever stores such magnitudes, the read is where it fails.
                case "decimal":
                case "numeric":
                case "float":
                case "real":
                case "double precision":
                    return plan.DataTypes.SystemDecimal;
				case "date":
					return plan.DataTypes.SystemDate;
				// "time without time zone" is what PostgreSQL reports for the column this device creates for a D4
				// Time, and a bare "time" is what it accepts in a create table; both resolve System.Time, whose maps
				// on this device are written against PostgreSQL time (bug-pgsql-device-time-is-timestamp).
				case "time":
				case "time without time zone":
					return plan.DataTypes.SystemTime;
				case "datetime":
                case "smalldatetime":
                // timestamp is T-SQL's name for a row version rather than PostgreSQL's for a date and time, and
                // PostgreSQL reports the long form below instead - so this arm is belt and braces. It is here
                // because a server that did report it would mean a date and time, and because the arm it used to
                // share resolved a D4 type that does not exist (see the deleted binary case).
                case "timestamp":
				case "timestamp without time zone":
                    return plan.DataTypes.SystemDateTime;
                case "money":
                case "smallmoney":
                    return plan.DataTypes.SystemMoney;
                case "uniqueidentifier":
                case "uuid":
                    return plan.DataTypes.SystemGuid;
                case "char":
                case "character":
                case "varchar":
                case "nchar":
				case "character varying":
                case "nvarchar":
                    metaData.Tags.Add(new Tag("Storage.Length", length.ToString()));
                    return plan.DataTypes.SystemString;
                case "text":
                case "ntext":
                    return (ScalarType)Compiler.ResolveCatalogIdentifier(plan, SQLTextScalarType, true);
                case "varbinary":
                    metaData.Tags.Add(new Tag("Storage.Length", length.ToString()));
                    return plan.DataTypes.SystemBinary;
                // bytea takes no declared length - PostgreSQL rejects bytea(n) outright - so no Storage.Length tag
                // goes on the column, and the reconciliation query already reports a bytea column as
                // deferred-access, which is the shape a System.Binary column has. This is what the device creates
                // for a D4 Binary, so a table the device itself created reconciles back to the type it was written
                // from. A column a server reports as binary is now excluded instead: that case resolved the D4 type
                // SQLDevice.PostgreSQLBinary, which has never existed in any library, so it raised an identifier
                // error rather than mapping anything.
                case "image":
                case "bytea":
                    return plan.DataTypes.SystemBinary;
                default:
                    throw new SQLException(SQLException.Codes.UnsupportedImportType, domainName);
            }
        }

        // Emitter
        protected override SQLTextEmitter InternalCreateEmitter()
        {
            return new TSQLTextEmitter();
        }

        /// <summary>
        /// The <c>and &lt;column&gt; ...</c> clause narrowing a reconciliation query to one table, or an empty string
        /// where there is no table to narrow to. Matches the native name under either of the two spellings this device
        /// deals in: the D4 name as the deployment gave it, and that name folded to lower case.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Both spellings, because the device writes one and expects the other. It creates its own tables with quoted
        /// identifiers, so a table variable called Invoices is a PostgreSQL table literally called Invoices; a schema a
        /// person wrote by hand has unquoted, therefore folded, names, and adopting one under a mixed-case D4 name needs
        /// the fold. Matching only the folded name - which all three queries used to do - meant a per-table
        /// reconciliation of a table whose name has a capital letter in it matched nothing, silently, including every
        /// table this device had created itself.
        /// </para>
        /// <para>
        /// An <c>in</c> over the two spellings rather than <c>lower(column) = lower(name)</c>: a case-insensitive
        /// comparison would also adopt a table called invOICes, which this device neither writes nor expects. A quoted
        /// upper-case table is therefore still not matched by a differently-cased D4 name - that is a deployment
        /// spelling its Storage.Name tag, whose value is what ToSQLIdentifier returns and which the fold used to
        /// destroy.
        /// </para>
        /// <para>
        /// NOTE: where a schema holds two tables differing only in case, a reconciliation naming either adopts both, as
        /// two table variables each carrying its own Storage.Name. Measured 2026-12-08 against PostgreSQL 16.2: nothing
        /// is lost and no error is raised, so the sibling nobody asked for is a surprise rather than a defect. Narrow
        /// this to the exact spelling asked for only if a deployment is ever bothered by it.
        /// </para>
        /// <para>
        /// ToLowerInvariant, not ToLower, for the reason PGSQLStoreConnection.HasTable records: on a Turkish or Azeri
        /// machine ToLower turns an I into a dotless i and the fold then matches nothing.
        /// </para>
        /// </remarks>
        private string TableNameFilter(string columnName, TableVar tableVar)
        {
			if (tableVar == null)
				return String.Empty;
			string name = ToSQLIdentifier(tableVar);
			string folded = name.ToLowerInvariant();
			return
				name == folded
					? String.Format("and {0} = '{1}'", columnName, name)
					: String.Format("and {0} in ('{1}', '{2}')", columnName, name, folded);
        }

        /// <summary>The query the reconciliation reads the database's tables and columns with, one row per column.</summary>
        /// <remarks>
        /// <para>
        /// The Length column means the capacity in characters, or a negative number where the server declared no bound at
        /// all - that is the contract SQLDevice.GetDeviceTables is written to, which writes the number onto the D4 column
        /// as Storage.Length, derives Frontend.Width from it and compiles a LengthValid constraint asserting
        /// Length(value) &lt;= it, except where the number is negative, where it compiles no constraint.
        /// </para>
        /// <para>
        /// Hence the -1 in the else arm, where this query used to say 0. PostgreSQL lets a text column be declared with no
        /// length at all - <c>character varying</c>, which holds a string of any length - and reports
        /// information_schema.columns.character_maximum_length as null for it. Collapsing that to 0 gave the column a
        /// Storage.Length of 0 and so a constraint rejecting every value but the empty string, in the engine, before
        /// anything reached the server. -1 is the same thing the SQL Server device already reports for an (n)varchar(max)
        /// column, so no new reading is being asked of GetDeviceTables.
        /// </para>
        /// <para>
        /// The else arm rather than the character_maximum_length arm, because 0 was equally wrong for every other type
        /// with no length of any kind - bytea, text, boolean, uuid, money. It is harmless for those only because no arm of
        /// FindScalarType that they reach writes a Storage.Length tag, and without the tag GetDeviceTables derives neither
        /// a width nor a constraint; an arm that started writing one would have acquired this defect for free.
        /// </para>
        /// </remarks>
        protected override string GetDeviceTablesExpression(TableVar tableVar)
        {
			return
				String.Format
				(
					DeviceTablesExpression == String.Empty
						?
							@"
							select
									table_schema as TableSchema,
									table_name as TableName,
									column_name as ColumnName,
									ordinal_position as OrdinalPosition,
									table_name as TableTitle,
									column_name as ColumnTitle,
									data_type as NativeDomainName,
									data_type as DomainName,
									case 
										when character_maximum_length is not null then character_maximum_length
										when numeric_precision is not null then numeric_precision
										when datetime_precision is not null then datetime_precision
										else -1
									end as Length,
									case when is_nullable = 'NO' then 0 else 1 end as IsNullable,
									case when data_type in ('text', 'bytea') then 1 else 0 end as IsDeferred
								from information_schema.columns
								where table_schema not in ('information_schema','pg_catalog','pg_toast')
									{0} {1}
								order by table_schema, table_name, ordinal_position
							"
						:
							DeviceTablesExpression,
					Schema == String.Empty ? String.Empty : String.Format("and table_schema = '{0}'", Schema),
					TableNameFilter("table_name", tableVar)
				);
        }

        /// <remarks>
        /// indnullsnotdistinct arrived with PostgreSQL 15 and indnkeyatts with 11, and naming a column the server does not have is
        /// an error. They are read out of the row as JSON, which answers null where there is none, because the device does not know
        /// the server's version unless ShouldDetermineVersion is set. indoption counts from 0, and its lowest bit is descending.
        /// The name of a column is read from the table, because the index keeps a copy that a rename does not change. An expression
        /// is given as its text, not the name PostgreSQL makes up for it, which can be that of another column. The index of a table
        /// with children (inherits) does not hold their rows, which a read of the table returns; one of a partitioned table does.
        /// </remarks>
        protected override string GetDeviceIndexesExpression(TableVar tableVar)
        {
			return
				String.Format
				(
					DeviceIndexesExpression == String.Empty
						?
							@"
								select
										tn.nspname as TableSchema,
										tc.relname as TableName,
										ic.relname as IndexName,
										coalesce(cast(ta.attname as text), pg_get_indexdef(i.indexrelid, ca.attnum, true)) as ColumnName,
										ca.attnum as OrdinalPosition,
										i.indisunique as IsUnique,
										(i.indoption[ca.attnum - 1] & 1) = 1 as IsDescending,
										case
											when i.indpred is not null or not i.indisvalid then 1
											when tc.relkind <> 'p' and exists (select 1 from pg_inherits h where h.inhparent = tc.oid) then 1
											else 0
										end as IsPartial,
										case when coalesce(to_jsonb(i) ->> 'indnullsnotdistinct', 'false') = 'true' then 0 else 1 end as NullsAreDistinct
									from pg_index i 
										join pg_class tc on tc.oid = i.indrelid
										join pg_class ic on ic.oid = i.indexrelid
										join pg_attribute ca on ca.attrelid = ic.oid
											-- not a column the index only includes
											and ca.attnum <= coalesce(cast(to_jsonb(i) ->> 'indnkeyatts' as integer), i.indnatts)
										left join pg_attribute ta on ta.attrelid = tc.oid and ta.attnum = i.indkey[ca.attnum - 1] and ta.attnum <> 0
										join pg_namespace tn on tn.oid = tc.relnamespace
									where tn.nspname not in ('information_schema','pg_catalog','pg_toast')
									{0}
									{1}
									order by tn.nspname, tc.relname, ic.relname, ca.attnum
							"
						:
							DeviceIndexesExpression,
					Schema == String.Empty ? String.Empty : String.Format("and tn.nspname = '{0}'", Schema),
					TableNameFilter("tc.relname", tableVar)
				);
        }

        protected override string GetDeviceForeignKeysExpression(TableVar tableVar)
        {
			return
				String.Format
				(
					DeviceForeignKeysExpression == String.Empty
						?
							@"
							select
									tc.table_schema as ConstraintSchema,
									tc.constraint_name as ConstraintName, 
									tc.table_name as SourceTableName, 
									kcu.column_name as SourceColumnName, 
									ccu.table_schema as TargetTableSchema,
									ccu.table_name as TargetTableName,
									ccu.column_name as TargetColumnName,
									c.ordinal_position as OrdinalPosition
								from information_schema.table_constraints tc 
									join information_schema.key_column_usage kcu on tc.constraint_name = kcu.constraint_name
									join information_schema.constraint_column_usage ccu on ccu.constraint_name = tc.constraint_name
									join information_schema.columns c on
										c.table_schema = ccu.table_schema
										and ccu.table_name = c.table_name
										and c.column_name = ccu.column_name
								where constraint_type = 'FOREIGN KEY'
									and c.table_schema not in ('information_schema','pg_catalog','pg_toast')
									{0}
									{1}
								order by tc.table_schema, tc.constraint_name, c.ordinal_position
							"
						:
							DeviceForeignKeysExpression,
					Schema == String.Empty ? String.Empty : String.Format("and tc.table_schema = '{0}'", Schema),
					TableNameFilter("tc.table_name", tableVar)
				);
        }

        // NOTE: "option (fast 1)" is a T-SQL hint, carried over from MSSQLDevice, and PostgreSQL has no such syntax. It
        // reaches no statement: only the T-SQL emitter writes a statement's OptimizerHints modifier, and this device's
        // emitter (Language.PGSQL.TSQLTextEmitter, which does not derive from it) does not - measured 2026-11-25, the
        // ordered query goldens under tests/goldens/devices/PGSQL carry no hint. So the modifier is set and dropped. If
        // this emitter ever learns to write modifiers, this line starts generating SQL no PostgreSQL server accepts;
        // remove the override then rather than adding a PostgreSQL hint, which the device has never had.
        public override SelectStatement TranslateOrder(DevicePlan devicePlan, TableNode node, SelectStatement statement, bool inContextOrderBy)
        {
            if (statement.Modifiers == null)
                statement.Modifiers = new LanguageModifiers();
            statement.Modifiers.Add(new LanguageModifier("OptimizerHints", "option (fast 1)"));
            return base.TranslateOrder(devicePlan, node, statement, inContextOrderBy);
        }
    }    
    
}
