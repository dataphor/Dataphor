using System;
using System.Data;
using Npgsql;

namespace Alphora.Dataphor.DAE.Connection.PGSQL
{
    public class PostgreSQLCommand : DotNetCommand
    {
        public PostgreSQLCommand(PostgreSQLConnection connection, IDbCommand command)
            : base(connection, command) 
        {
            _parameterDelimiter = ":";
        }

        protected override void ExecuteDbCommand()
        {
            ((PostgreSQLConnection)Connection).RunStatement(_command, true, _command.ExecuteNonQuery);
        }

        protected override IDataReader OpenDbCommand(CommandBehavior behavior)
        {
            bool executes = (behavior & System.Data.CommandBehavior.SchemaOnly) == 0;
            return ((PostgreSQLConnection)Connection).RunStatement(_command, executes, () => _command.ExecuteReader(behavior));
        }

        /// <summary>Whether the statement is read through a cursor on the server, in batches, rather than sent whole.</summary>
        /// <remarks>
        /// The driver cannot ask for part of a result, so closing a plain statement early waits for every row that is left. A caller has
        /// to ask for the cursor: SQLCursorLocation.Automatic stays plain, because a declare takes only a single select and an application's
        /// own text (SQLQuery) may be anything. Outside a transaction the server keeps no cursor. And a driver that prepares statements by
        /// itself does not ask again for the columns of a text it has prepared, while the text of a fetch is the same whatever the cursor
        /// selects, so it reads one query's rows as another's (measured on Npgsql 10.0.4).
        /// </remarks>
        private bool UsesServerCursor
        {
            get
            {
                // NOTE: accepted tradeoff - PostgreSQL does not run a cursor's query in parallel, so a grouping over a large table that is
                // read to its end can take longer (over 3,000,000 rows, 332 ms plain and 662 ms through a cursor, measured 2026-12-25 on
                // 16.2). Nothing in the text says which query will be read to its end, and a search over a grouping gains as much as any
                // other. Revisit if a deployment's large grouped reports got slower.
                return
                    (CursorLocation == SQLCursorLocation.Server)
                        && (CommandType == SQLCommandType.Statement)
                        && (CommandBehavior == SQLCommandBehavior.Default)
                        && Connection.InTransaction
                        && !((PostgreSQLConnection)Connection).PreparesAutomatically;
            }
        }

        protected override SQLCursor InternalOpen(SQLCursorType cursorType, SQLIsolationLevel isolationLevel)
        {
            if (!UsesServerCursor)
                return base.InternalOpen(cursorType, isolationLevel);

            PrepareCommand(false, isolationLevel);
            SetParameters();
            IDataReader reader = ((PostgreSQLConnection)Connection).OpenServerCursor(_command, PostgreSQLServerCursor.FirstFetchCount, SQLCommandBehaviorToCommandBehavior(CommandBehavior));
            return new PostgreSQLServerCursor(this, reader);
        }

        /// <summary>Opens a reader over the next rows of the server-side cursor this command declared.</summary>
        /// <remarks>
        /// Not run as a statement of its own: the statement savepoint stays in front of the declare, so a batch the server refuses undoes
        /// the whole query.
        /// </remarks>
        internal IDataReader FetchFromServerCursor(int fetchCount)
        {
            ClearParameters();
            _command.CommandText = PostgreSQLConnection.FetchStatement(fetchCount);
            return _command.ExecuteReader(SQLCommandBehaviorToCommandBehavior(CommandBehavior));
        }

        /// <remarks>
        /// Three things the current driver does that the Npgsql 2.0.4 this was written against did not, each read off the
        /// pinned version (10.0.4):
        ///
        /// Size is acted on. NpgsqlParameter truncates a string, char array or byte array longer than Size for a text or
        /// bytea parameter, where 2.0.4 only recorded the number. Nothing is truncated here: the truncation is skipped
        /// while Size is 0, and DotNetCommand.SetParameters raises Size to the value's own length before each execution.
        ///
        /// Precision and Scale are still present and not obsolete, but the driver stores them and never reads them. A
        /// numeric parameter is sent with the value's own precision and scale, so the two set below say what is intended
        /// and decide nothing.
        ///
        /// Timestamp is timestamp without time zone, which refuses a DateTime whose Kind is Utc (timestamptz is the one
        /// that demands Utc). That is the right target for D4's DateTime, which carries no time zone, and no engine value
        /// can trip the check: DateTimeConveyor rebuilds every DateTime from its ticks, so Kind is Unspecified, and the one
        /// place that does not (DateTime.Today, behind the Date and ActualDate operators) gives Local, which it accepts.
        /// </remarks>
        protected override void PrepareParameters()
        {
            // Prepare parameters
            SQLParameter parameter;
            for (int index = 0; index < _parameterIndexes.Length; index++)
            {
                parameter = Parameters[_parameterIndexes[index]];
                var npgsqlParameter = (NpgsqlParameter)_command.CreateParameter();
                npgsqlParameter.ParameterName = String.Format(":{0}", parameter.Name);
                npgsqlParameter.IsNullable = true;
                switch (parameter.Direction)
                {
                    case SQLDirection.Out : npgsqlParameter.Direction = ParameterDirection.Output; break;
                    case SQLDirection.InOut : npgsqlParameter.Direction = ParameterDirection.InputOutput; break;
                    case SQLDirection.Result : npgsqlParameter.Direction = ParameterDirection.ReturnValue; break;
                    default : npgsqlParameter.Direction = ParameterDirection.Input; break;
                }

                if (parameter.Type is SQLStringType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Varchar;
                    // A declared length at or below zero means the column has no declared bound - what the PostgreSQL
                    // device reports for a "character varying" column with no limit, and what the SQL Server device
                    // reports for (n)varchar(max) - so no width is declared for it, which is how MSSQLCommand reads the
                    // same number (NVarCharDescriptor turns it into nvarchar(max)).
                    // NOTE: -1 would also have worked against the pinned driver, measured 2026-12-08 on Npgsql 10.0.4:
                    // the Size setter accepts -1 and refuses anything below it, and NpgsqlParameter.Bind branches past
                    // its truncation helper while Size is at or below 0. It is not sent because the setter's own message
                    // calls any negative value invalid, so -1 is an undocumented sentinel; if a driver bump ever starts
                    // refusing it, nothing here has to change.
                    int length = ((SQLStringType)parameter.Type).Length;
                    if (length > 0)
                        npgsqlParameter.Size = length;
                }
                else if (parameter.Type is SQLBooleanType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean;
                }
                else if (parameter.Type is SQLIntegerType)
                {
                    switch (((SQLIntegerType)parameter.Type).ByteCount)
                    {
                        case 1: npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint; break;
                        case 2: npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint; break;
                        case 8 :
                            npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Numeric; 
                            npgsqlParameter.Precision = 20;
                            npgsqlParameter.Scale = 0;
                            break;
                        default: npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer; break;
                    }
                }
                else if (parameter.Type is SQLNumericType)
                {
                    var type = (SQLNumericType)parameter.Type;
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Numeric;
                    npgsqlParameter.Precision = type.Precision;
                    npgsqlParameter.Scale = type.Scale;
                }
                else if (parameter.Type is SQLBinaryType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bytea;
                }
                else if (parameter.Type is SQLByteArrayType)
                {
                    // bytea as well, because PostgreSQL has no fixed-length binary type and the device therefore declares
                    // the column plain bytea (PostgreSQLMSSQLBinary.InternalNativeDomainName). The SQL Server, OLE DB and
                    // SQLite commands have had this branch since 3.1; the ODBC one never had it either and got it from
                    // bug-odbc-money-parameter-precision, and this one has never had it, so a parameter of this type - which
                    // is every value written to, or keyed on, an SQLDevice.MSSQLBinary column - reached the throw below
                    // instead. Reproduction: LivePGSQLDeviceTest.TheDeviceRoundTripsAByteArrayColumn.
                    // Size is deliberately left unset, where the SQL Server and OLE DB commands set theirs from the type's
                    // declared length: the current driver truncates a byte array longer than Size, and the column here has
                    // no length to exceed, so bounding the parameter would silently drop bytes the column would have held.
                    // bug-binary-parameter-trims-an-over-long-value has since closed that trim at the shared method -
                    // DotNetCommand.SetParameters grows a bound a byte-array value overruns, as it already did for a string
                    // one - so a bound here would no longer drop bytes either; it is still left unset, because a column with
                    // no declared length has nothing to declare.
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bytea;
                }
                else if (parameter.Type is SQLTextType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text;
                }
                else if (parameter.Type is SQLDateTimeType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Timestamp;
                }
                else if (parameter.Type is SQLDateType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Date;
                }
                else if (parameter.Type is SQLTimeType)
                {
                    // NOTE: the current driver carries converters for a PostgreSQL time only to TimeOnly and TimeSpan, where
                    // 2.0.4 took a DateTime. Both directions of the device's Time scalar type were therefore wrong and
                    // device-pgsql-port fixed them where they belong - PostgreSQLTime.FromScalar now hands over a TimeOnly and
                    // its ToScalar reads TimeOnly and TimeSpan as well as DateTime (PGSQLDevice, PostgreSQLTypes.cs). A
                    // deployment naming a connection class of its own is on the same contract: what reaches this parameter has
                    // to be one of the two shapes the driver converts.
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Time;
                }
                else if (parameter.Type is SQLGuidType)
                {
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid;                    
                }
                else if (parameter.Type is SQLMoneyType)
                {
                    // NOTE: no scalar type in this repository asks for this parameter any more - PostgreSQLMoney moved to
                    // SQLNumericType(28, 8) in bug-pgsql-device-money-loses-precision, because the driver rounds a money
                    // parameter to two decimal places. The branch stays for a custom C# extension whose own scalar type
                    // returns SQLMoneyType; without it such a parameter would raise "unknown SQL data type" below.
                    npgsqlParameter.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Money;                    
                }
                else
                    throw new ConnectionException(ConnectionException.Codes.UnknownSQLDataType, parameter.Type.GetType().Name);
                _command.Parameters.Add(npgsqlParameter);
            }
        }
    }
}