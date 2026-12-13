/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
namespace Alphora.Dataphor.DAE.Connection.ODBC
{
	using System;
	using System.Data;
	using System.Data.Odbc;
	using Alphora.Dataphor.DAE.Connection;
	
	public class ODBCConnection : DotNetConnection
	{
		public ODBCConnection(string connection) : base(connection) {}
		
		protected override IDbConnection CreateDbConnection(string connectionString)
		{
			return new OdbcConnection(connectionString);
		}
		
		protected override SQLCommand InternalCreateCommand()
		{
			return new ODBCCommand(this, CreateDbCommand());
		}
	}
	
	public class ODBCCommand : DotNetCommand
	{
		public ODBCCommand(ODBCConnection connection, IDbCommand command) : base(connection, command) 
		{
			_useOrdinalBinding = true;
		}
		
		protected override void PrepareParameters()
		{
			// Prepare parameters
			SQLParameter parameter;
			for (int index = 0; index < _parameterIndexes.Length; index++)
			{
				parameter = Parameters[_parameterIndexes[index]];
				OdbcParameter oDBCParameter = (OdbcParameter)_command.CreateParameter();
				oDBCParameter.ParameterName = String.Format("@{0}", parameter.Name);
				switch (parameter.Direction)
				{
					case SQLDirection.Out : oDBCParameter.Direction = System.Data.ParameterDirection.Output; break;
					case SQLDirection.InOut : oDBCParameter.Direction = System.Data.ParameterDirection.InputOutput; break;
					case SQLDirection.Result : oDBCParameter.Direction = System.Data.ParameterDirection.ReturnValue; break;
					default : oDBCParameter.Direction = System.Data.ParameterDirection.Input; break;
				}

				if (parameter.Type is SQLStringType)
				{
					// NOTE: accepted tradeoff - varchar, which loses every character the database's code page cannot hold, where the
					// SQL Server device's own connection class now describes a string parameter as nvarchar
					// (device-mssql-string-parameters). That fix weighed this arm and left it alone on purpose: a different driver
					// in front of a data source that need not be a SQL Server at all is a different choice of substitute type, and
					// there is no device route through this class for a test to reproduce it on. The record of that decision used to
					// be the board ticket bug-odbc-money-parameter-precision, which has landed; it lives here now. Revisit if an
					// application is known to run a SQL Server device over an ODBC connection and lose text, or when the string arms
					// of the four connection classes are next looked at together.
					oDBCParameter.OdbcType = OdbcType.VarChar;
					oDBCParameter.Size = ((SQLStringType)parameter.Type).Length;
				}
				else if (parameter.Type is SQLBooleanType)
				{
					oDBCParameter.OdbcType = OdbcType.Bit;
				}
				else if (parameter.Type is SQLIntegerType)
				{
					switch (((SQLIntegerType)parameter.Type).ByteCount)
					{
						case 1 : oDBCParameter.OdbcType = OdbcType.TinyInt; break;
						case 2 : oDBCParameter.OdbcType = OdbcType.SmallInt; break;
						case 8 : oDBCParameter.OdbcType = OdbcType.BigInt; break;
						default : oDBCParameter.OdbcType = OdbcType.Int; break;
					}
				}
				else if (parameter.Type is SQLNumericType)
				{
					SQLNumericType type = (SQLNumericType)parameter.Type;
					oDBCParameter.OdbcType = OdbcType.Decimal; // could not be decimal because of issue with DB2/400
					oDBCParameter.Scale = type.Scale;
					oDBCParameter.Precision = type.Precision;
				}
				else if (parameter.Type is SQLFloatType)
				{
					SQLFloatType type = (SQLFloatType)parameter.Type;
					if (type.Width == 1)
						oDBCParameter.OdbcType = OdbcType.Real;
					else
						oDBCParameter.OdbcType = OdbcType.Double;
				}
				else if (parameter.Type is SQLBinaryType)
				{
					oDBCParameter.OdbcType = OdbcType.Image;
				}
				else if (parameter.Type is SQLByteArrayType)
				{
					// The branch this class never had: a parameter of this type - which is every value written to, or keyed on,
					// an SQLDevice.MSSQLBinary column - fell through to the throw below, so such a column could be created over an
					// ODBC connection and never written to.
					//
					// Size is deliberately left unset, where OLEDBConnection and MSSQLCommand set theirs from the type's declared
					// length. Measured 2026-12-08 against ODBC Driver 17 for SQL Server: bounding the parameter changes nothing for
					// a value the binary(n) column the device declares for this type can hold - that column pads a short value out
					// to its own width however the value reaches it - and trims one that it cannot, so the write then succeeds
					// carrying a shortened value where an unbounded parameter lets the server refuse it.
					// bug-binary-parameter-trims-an-over-long-value has since closed the root cause: DotNetCommand.SetParameters,
					// the method every connection class inherits, now grows a bound that a byte-array value overruns as it already
					// did for a string one, so a bounded parameter no longer trims. Leaving this one unbounded costs nothing either
					// way and keeps the reproduction below meaningful whatever the shared method later does.
					// Reproduction: ODBCParameterTest.AByteArrayParameterLongerThanItsDeclaredLengthIsNotTrimmed.
					oDBCParameter.OdbcType = OdbcType.Binary;
				}
				else if (parameter.Type is SQLTextType)
				{
					oDBCParameter.OdbcType = OdbcType.Text;
				}
				else if (parameter.Type is SQLDateTimeType)
				{
					oDBCParameter.OdbcType = OdbcType.DateTime;
				}
				else if (parameter.Type is SQLDateType)
				{
					oDBCParameter.OdbcType = OdbcType.Date;
				}
				else if (parameter.Type is SQLTimeType)
				{
					oDBCParameter.OdbcType = OdbcType.Time;
				}
				else if (parameter.Type is SQLGuidType)
				{
					oDBCParameter.OdbcType = OdbcType.UniqueIdentifier;
				}
				else if (parameter.Type is SQLMoneyType)
				{
					oDBCParameter.OdbcType = OdbcType.Decimal;
					// Transposed: this said Scale = 28, Precision = 8 - a number of eight digits of which twenty-eight are
					// after the point, which is no number at all. Both values do reach the driver rather than being ignored.
					// The SQL Server driver takes precision as a hard limit on the digits of the value and clamps the
					// impossible scale, so every amount needing more than eight digits was refused before it left the client,
					// with SQLSTATE 22003, numeric value out of range - 1000000.00 among them. With the pair this way round,
					// 922337203685477.5807, the largest value SQL Server's money type holds, round-trips exactly (measured
					// 2026-12-08 against ODBC Driver 17 for SQL Server). This order is also the one the parked Oracle
					// connection under legacy/libraries/MSOracleConnection has, which is plainly what these were meant to be.
					oDBCParameter.Precision = 28;
					oDBCParameter.Scale = 8;
				}
				else
					throw new ConnectionException(ConnectionException.Codes.UnknownSQLDataType, parameter.Type.GetType().Name);
				_command.Parameters.Add(oDBCParameter);
			}
		}
	}
}

