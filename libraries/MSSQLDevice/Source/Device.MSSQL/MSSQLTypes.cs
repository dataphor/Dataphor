/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

#define USECONNECTIONPOOLING
#define USESQLOLEDB
//#define USEOLEDBCONNECTION
//#define USEADOCONNECTION

using System;
using System.Globalization;
using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Device.SQL;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Device.MSSQL
{
	/*
			
        Data type mapping ->
		
            DAE Type	|	TSQL Type														|	Translation Handler
            ------------|---------------------------------------------------------------------------------------------
            Boolean		|	bit																|	MSSQLBoolean
            Byte		|   tinyint															|	MSSQLByte
            SByte		|	smallint														|	SQLSByte
            Short		|	smallint														|	SQLShort
            UShort		|	integer															|	SQLUShort
            Integer		|	integer															|	SQLInteger
            UInteger	|	bigint															|	SQLUInteger
            Long		|	bigint															|	SQLLong
            ULong		|	decimal(20, 0)													|	SQLULong
            Decimal		|	decimal(Storage.Precision, Storage.Scale)						|	SQLDecimal
            TimeSpan	|	bigint															|	SQLTimeSpan
            DateTime	|	datetime														|	MSSQLDateTime
            Date		|	datetime														|	MSSQLDate
            Time		|	datetime														|	MSSQLTime
            Money		|	money															|	MSSQLMoney
            Guid		|	uniqueidentifier												|	MSSQLGuid
            String		|	nvarchar(Storage.Length)										|	MSSQLString
            Binary		|	image															|	MSSQLBinary
            SQLText		|	ntext															|	MSSQLText
            MSSQLBinary |	binary(Storage.Length)											|	MSSQLMSSQLBinary
            MSSQLGeography |	geography													|	MSSQLGeography
            MSSQLGeometry |	geometry													|	MSSQLGeometry

    */

	// TODO: Support for date and time:
		// The current mapping for System.Date uses MSSQLDate, which uses a native representation in the target system as datetime
		// The current mapping for System.Time uses MSSQLTime, which uses a native representation in the target system as datetime
		// We need a solution that would use the new date and time types, as well as potentially maintain functionality for systems that still use the datetime type
		// For now, if the underlying system uses a date/time type, the reconciliation will accept that type as a valid type mapping for System.Date/System.Time

	// TODO: Support for datetime2
		// The new datetime2 type is still a datetime, but has greater scale and precision, so we need an MSSQLDateTime2 mapping to support it
		// Tracked as feat-mssql-datetime2-column-mapping; until it lands a datetime2 column is excluded from reconciliation and the exclusion is reported (MSSQLDevice.ShouldIncludeColumn says why)

	// TODO: Support for datetimeoffset type
		// We should look at supporting this type directly in D4? There is a C# DateTimeOffset type as well
		// We should actually just change our DateTime to use DateTimeOffset (exposing a timezone offset property), although I'm not sure how that would map in other systems
		// Tracked with the above as feat-mssql-datetime2-column-mapping; a datetimeoffset column is likewise excluded and reported

	// TODO: Support for varchar(max) and varbinary(max)
	// TODO: Support for xml type?

	/// <summary>
	/// MSSQL type : bit
	///	D4 Type : Boolean
	/// 0 = false
	/// 1 = true
	/// </summary>
	public class MSSQLBoolean : SQLScalarType
	{
		public MSSQLBoolean(int AID, string AName)
			: base(AID, AName)
		{
		}

		public override bool OrdersAsEngine { get { return true; } }

		//public MSSQLBoolean(ScalarType AScalarType, D4.ClassDefinition AClassDefinition) : base(AScalarType, AClassDefinition){}
		//public MSSQLBoolean(ScalarType AScalarType, D4.ClassDefinition AClassDefinition, bool AIsSystem) : base(AScalarType, AClassDefinition, AIsSystem){}

		public override string ToLiteral(IValueManager AManager, object AValue)
		{
			if (AValue == null)
				return String.Format("cast(null as {0})", DomainName());

			return String.Format("cast({0} as {1})", (bool)AValue ? "1" : "0", DomainName());
		}

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			if (AValue is bool)
				return (bool)AValue;
			else
				return (int)AValue == 0 ? false : true;
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			return (bool)AValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLBooleanType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "bit";
		}
	}

	/// <summary>
	/// MSSQL type : tinyint
	/// D4 Type : Byte
	/// </summary>
	public class MSSQLByte : SQLScalarType
	{
		public MSSQLByte(int AID, string AName)
			: base(AID, AName)
		{
		}

		public override bool OrdersAsEngine { get { return true; } }

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			// According to the docs for the SQLOLEDB provider this is supposed to come back as a byte, but
			// it is coming back as a short, I don't know why, maybe interop?
			return Convert.ToByte(AValue);
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			return (byte)AValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLIntegerType(1);
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "tinyint";
		}
	}

	/// <summary>
	/// MSSQL type : money
	/// D4 Type : Money
	/// </summary>
	public class MSSQLMoney : SQLScalarType
	{
		public MSSQLMoney(int AID, string AName)
			: base(AID, AName)
		{
		}

		public override bool OrdersAsEngine { get { return true; } }

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			return Convert.ToDecimal(AValue);
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			return (decimal)AValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLMoneyType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "money";
		}
	}

	/// <summary>
	/// MSSQL type : datetime
	/// D4 Type : DateTime
	/// TSQL datetime values are specified for the range DateTime(1753, 1, 1) to DateTime(9999, 12, 31, 12, 59, 59, 997), accurate to 3.33 milliseconds
	/// The ADO connectivity layer seems to be rounding datetime values to the nearest second, even though the server is capable of storing greater precision
	/// </summary>
	public class MSSQLDateTime : SQLScalarType
	{
		public const string CDateTimeFormat = "yyyy/MM/dd HH:mm:ss";

		public static readonly DateTime Accuracy = new DateTime((long)(TimeSpan.TicksPerMillisecond * 3.33));
		public static readonly DateTime MinValue = new DateTime(1753, 1, 1);

		private string FDateTimeFormat = CDateTimeFormat;

		public MSSQLDateTime(int AID, string AName) : base(AID, AName) { }

		public override bool OrdersAsEngine { get { return true; } }

		public string DateTimeFormat
		{
			get { return FDateTimeFormat; }
			set { FDateTimeFormat = value; }
		}

		public override string ToLiteral(IValueManager AManager, object AValue)
		{
			if (AValue == null)
				return String.Format("cast(null as {0})", DomainName());

			DateTime LValue = (DateTime)AValue;
			if (LValue == DateTime.MinValue)
				LValue = MinValue;
			if (LValue < MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());

			return String.Format("cast('{0}' as {1})", LValue.ToString(DateTimeFormat, DateTimeFormatInfo.InvariantInfo), DomainName());
		}

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			var LDateTime = (DateTime)AValue;
			// If the value is equal to the device's zero date, set it to Dataphor's zero date
			if (LDateTime == MinValue)
				LDateTime = DateTime.MinValue;
			long LTicks = LDateTime.Ticks;
			return new DateTime(LTicks - (LTicks % TimeSpan.TicksPerSecond));
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			DateTime LValue = (DateTime)AValue;
			// If the value is equal to Dataphor's zero date, set it to the Device's zero date
			if (LValue == DateTime.MinValue)
				LValue = MinValue;
			if (LValue < MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());
			return LValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLDateTimeType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "datetime";
		}
	}

	/// <summary>
	/// MSSQL type : datetime
	/// D4 Type : Date
	/// TSQL datetime values are specified for the range DateTime(1753, 1, 1) to DateTime(9999, 12, 31, 12, 59, 59, 997), accurate to 3.33 milliseconds
	/// </summary>
	public class MSSQLDate : SQLScalarType
	{
		public const string CDateFormat = "yyyy/MM/dd";

		private string FDateFormat = CDateFormat;

		public MSSQLDate(int AID, string AName) : base(AID, AName) { }

		public override bool OrdersAsEngine { get { return true; } }

		public string DateFormat
		{
			get { return FDateFormat; }
			set { FDateFormat = value; }
		}

		public override string ToLiteral(IValueManager AManager, object AValue)
		{
			if (AValue == null)
				return String.Format("cast(null as {0})", DomainName());

			DateTime LValue = (DateTime)AValue;
			// If the value is equal to Dataphor's zero date (Jan, 1, 0001), set it to the device's zero date
			if (LValue == DateTime.MinValue)
				LValue = MSSQLDateTime.MinValue;
			if (LValue < MSSQLDateTime.MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());

			return String.Format("cast('{0}' as {1})", LValue.ToString(DateFormat, DateTimeFormatInfo.InvariantInfo), DomainName());
		}

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			var LDateTime = (DateTime)AValue;
			// If the value is equal to the Device's zero date, set it to Dataphor's zero date
			if (LDateTime == MSSQLDateTime.MinValue)
				LDateTime = DateTime.MinValue;
			long LTicks = LDateTime.Ticks;
			return new DateTime(LTicks - (LTicks % TimeSpan.TicksPerDay));
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			DateTime LValue = (DateTime)AValue;
			// If the value is equal to Dataphor's zero date (Jan, 1, 0001), set it to the device's zero date
			if (LValue == DateTime.MinValue)
				LValue = MSSQLDateTime.MinValue;
			if (LValue < MSSQLDateTime.MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());
			return LValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLDateType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "datetime";
		}
	}

	/// <summary>
	/// MSSQL type : datetime
	/// D4 Type : SQLTime
	/// TSQL datetime values are specified for the range DateTime(1753, 1, 1) to DateTime(9999, 12, 31, 12, 59, 59, 997), accurate to 3.33 milliseconds
	/// </summary>
	public class MSSQLTime : SQLScalarType
	{
		public const string CTimeFormat = "HH:mm:ss";

		private string FTimeFormat = CTimeFormat;

		public MSSQLTime(int AID, string AName) : base(AID, AName) { }

		public override bool OrdersAsEngine { get { return true; } }

		public string TimeFormat
		{
			get { return FTimeFormat; }
			set { FTimeFormat = value; }
		}

		public override string ToLiteral(IValueManager AManager, object AValue)
		{
			if (AValue == null)
				return String.Format("cast(null as {0})", DomainName());

			// Added 1899 years, so that a time can actually be stored. 
			// Adding 1899 years puts it at the year 1900
			// which is stored as zero in MSSQL.
			// this year value of 1900 may make some translation easier.
			DateTime LValue = ((DateTime)AValue).AddYears(1899);
			if (LValue < MSSQLDateTime.MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());

			return String.Format("cast('{0}' as {1})", LValue.ToString(TimeFormat, DateTimeFormatInfo.InvariantInfo), DomainName());
		}

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			return new DateTime(((DateTime)AValue).Ticks % TimeSpan.TicksPerDay);
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			// Added 1899 years, so that a time can actually be stored. 
			// Adding 1899 years puts it at the year 1900
			// which is stored as zero in MSSQL.
			// this year value of 1900 may make some translation easier.
			DateTime LValue = ((DateTime)AValue).AddYears(1899);
			if (LValue < MSSQLDateTime.MinValue)
				throw new SQLException(SQLException.Codes.ValueOutOfRange, ScalarType.Name, LValue.ToString());
			return LValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLTimeType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "datetime";
		}
	}

	/// <summary>
	/// MSSQL type : uniqueidentifier
	/// D4 type : Guid
	/// TSQL comparison operators for the TSQL uniqueidentifier data type use string semantics, not hexadecimal
	/// </summary>
	/// <remarks>
	/// NOTE: accepted tradeoff - a Guid is ordered as SQL Server orders it, last six bytes first, and not as D4 does. Ordering by convert(char(36), g) collate Latin1_General_BIN2 gives D4's order and was declined: no index serves it, and the first row of a 200,000-row table keyed on the column costs 1,174 logical reads instead of 3. cast(g as binary(16)) does not give D4's order. Revisit if a deployment needs the two orders to match. The rule is in docs/architecture/devices/whose-answer-a-device-gives.md.
	/// </remarks>
	public class MSSQLGuid : SQLScalarType
	{
		public MSSQLGuid(int AID, string AName) : base(AID, AName) { }

		public override string ToLiteral(IValueManager AManager, object AValue)
		{
			if (AValue == null)
				return String.Format("cast(null as {0})", DomainName());

			return String.Format("cast('{0}' as {1})", (Guid)AValue, DomainName());
		}

		public override object ToScalar(IValueManager AManager, object AValue)
		{
			if (AValue is string)
				return new Guid((string)AValue);
			else
				return (Guid)AValue;
		}

		public override object FromScalar(IValueManager AManager, object AValue)
		{
			return (Guid)AValue;
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLGuidType();
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "uniqueidentifier";
		}
	}

	/// <summary>
	/// MSSQL type : nvarchar(Storage.Length), or nvarchar(max) where the length cannot be named
	/// D4 Type : String, Name, IString
	/// </summary>
	/// <remarks>
	/// <para>
	/// Unicode, where the shared <see cref="SQLString"/> declares <c>varchar(n)</c>. SQL Server converts a value to the
	/// column's collation code page on the way into a single-byte column, and every character that code page has no room for
	/// becomes a question mark, silently and with nothing left to read back - so a table D4 created on SQL Server lost the text
	/// the parameter had carried to it intact. The parameter half is MSSQLCommand.GetParamTypeDescriptor, where the same
	/// decision and its measured cost are recorded; making the column Unicode too also removes the index regression that half
	/// accepted, because the parameter and the column agree again and a restriction on an indexed string column can seek it
	/// rather than convert it. A deployment that wants its old single-byte columns asks per column with
	/// <c>Storage.DomainName = "varchar(n)"</c>, which SQLScalarType.DomainName reads in front of this method.
	/// nvarchar is not portable - PostgreSQL has no such type - which is why this lives here rather than in SQLString.
	/// </para>
	/// <para>
	/// NOTE: a column's collation is the database's, and nothing here sets one, so a D4 String comparison pushed into the
	/// server is answered by the database collation - case-insensitively on a stock SQL Server, where D4's String is
	/// case-sensitive. That is the rule and not an omission: docs/architecture/devices/whose-answer-a-device-gives.md says
	/// why no collation is named here.
	/// </para>
	/// </remarks>
	public class MSSQLString : SQLString
	{
		public MSSQLString(int AID, string AName) : base(AID, AName) { }

		/// <summary>The longest nvarchar a column declaration can name; past it the declaration has to say max instead.</summary>
		/// <remarks>
		/// T-SQL varchar counts bytes to 8,000 and nvarchar counts characters to 4,000, so a Storage.Length between the two is
		/// declarable as varchar(n) and not as nvarchar(n). MSSQLCommand.NVarCharDescriptor clamps the parameter half at the same
		/// number and the two have to go on agreeing; it is a second constant rather than a reference because that one is in the
		/// Server assembly and this is a library the server loads at run time.
		/// </remarks>
		private const int MaxNVarCharLength = 4000;

		/// <remarks>
		/// A length at or below zero means the server declared no bound at all - what reconciliation records for an
		/// (n)varchar(max) column, see SQLString.GetLength - and nvarchar(max) is how T-SQL spells that. It is also what
		/// MSSQLCommand.NVarCharDescriptor sends such a parameter as. Before this class such a column's definition emitted
		/// varchar(-1), which no server accepts, so re-creating a reconciled unbounded column failed on the create.
		/// </remarks>
		// NOTE: nvarchar(max) cannot be an index key, so a D4 table whose key or order includes a String column declared
		// wider than MaxNVarCharLength characters, or with no bound at all, fails on the create where varchar(n) was
		// accepted. Measured 2026-12-09 on SQL Server 2016 LocalDB: a unique clustered index on an nvarchar(max) column is
		// refused with error 1919 ("is of a type that is invalid for use as a key column in an index"), where the same index
		// on varchar(8000) or nvarchar(4000) is created with the warning that a key over 900 bytes will fail on some writes -
		// so the old declaration indexed and then refused long values at run time, and this one refuses at the create. There
		// is no third answer: SQL Server cannot index a Unicode column wider than 4,000 characters at all. Nothing in this
		// repository declares such a column (grepped Storage.Length over 4,000 across every .d4 file), which is why this is
		// recorded rather than worked around; if a deployment reports it, the question is whether such a column may be a key
		// at all. A second consequence of max, for the 4,001-to-8,000 band only: the column comes back from reconciliation as
		// Storage.Length = "-1", sys.columns reporting -1 for an (n)varchar(max) column, so its declared bound does not
		// survive a round trip through the server.
		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			int LLength = GetLength(AMetaData);
			return ((LLength <= 0) || (LLength > MaxNVarCharLength)) ? "nvarchar(max)" : String.Format("nvarchar({0})", LLength);
		}
	}

	/// <summary>
	/// MSSQL type : ntext
	/// D4 Type : SQLText, SQLIText
	/// </summary>
	/// <remarks>
	/// ntext rather than text, for the reason <see cref="MSSQLString"/> gives, and because ntext is what
	/// MSSQLCommand.GetParamTypeDescriptor already says for an SQLText parameter - a text column would convert that parameter
	/// on the way in and lose the characters again. Both text and ntext are deprecated in SQL Server; keeping the symmetry with
	/// the parameter is the smaller change, and moving either of them to nvarchar(max) is a separate question nobody has asked.
	/// </remarks>
	public class MSSQLText : SQLText
	{
		public MSSQLText(int AID, string AName) : base(AID, AName) { }

		//public MSSQLText(ScalarType AScalarType, D4.ClassDefinition AClassDefinition) : base(AScalarType, AClassDefinition){}
		//public MSSQLText(ScalarType AScalarType, D4.ClassDefinition AClassDefinition, bool AIsSystem) : base(AScalarType, AClassDefinition, AIsSystem){}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "ntext";
		}
	}

	/// <summary>
	/// MSSQL type : image
	/// D4 type : Binary
	/// </summary>
	public class MSSQLBinary : SQLBinary
	{
		public MSSQLBinary(int AID, string AName) : base(AID, AName) { }

		//public MSSQLBinary(ScalarType AScalarType, D4.ClassDefinition AClassDefinition) : base(AScalarType, AClassDefinition){}
		//public MSSQLBinary(ScalarType AScalarType, D4.ClassDefinition AClassDefinition, bool AIsSystem) : base(AScalarType, AClassDefinition, AIsSystem){}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "image";
		}
	}

	/// <summary>
	/// MSSQL type : image
	/// D4 type : Graphic
	/// </summary>
	public class MSSQLGraphic : SQLGraphic
	{
		public MSSQLGraphic(int AID, string AName) : base(AID, AName) { }

		//public MSSQLGraphic(ScalarType AScalarType, D4.ClassDefinition AClassDefinition) : base(AScalarType, AClassDefinition){}
		//public MSSQLGraphic(ScalarType AScalarType, D4.ClassDefinition AClassDefinition, bool AIsSystem) : base(AScalarType, AClassDefinition, AIsSystem){}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "image";
		}
	}

	/// <summary>
	/// MSSQL type : binary(Storage.Length)
	/// D4 Type : MSSQLBinary
	/// </summary>
	/// <remarks>
	/// <para>
	/// Derived from <see cref="SQLBinary"/> rather than from SQLScalarType, which is what it was. D4's MSSQLBinary is
	/// declared <c>like System.Binary</c> (libraries/SQLDevice/Documents/Register.d4), so a value of it carries the same
	/// shapes a System.Binary value does - a byte array for a small one and a StreamID for a stream-backed one - and this
	/// type used to cast both straight to <c>byte[]</c>. That threw "Unable to cast object of type StreamID to type
	/// System.Byte[]" on the first insert of a value selected in D4, which is every insert: the engine hands a selected
	/// Binary over stream-backed whatever its length, so the column could be created but never written to. SQLBinary
	/// already converts both shapes in both directions, and allocates a stream for a value at or above its own threshold
	/// on the way back, so the three operators this class used to carry - ToLiteral, ToScalar and FromScalar, each a cast
	/// to <c>byte[]</c> - are now its. Only the column type and the SQL parameter type below are this device's business.
	/// (That threshold is 32767 bytes and so unreachable here: T-SQL <c>binary</c> tops out at 8000.)
	/// Reproduction: LiveDeviceTest.TheDeviceRoundTripsAByteArrayColumn. The PostgreSQL device's twin,
	/// PostgreSQLMSSQLBinary, was repaired the same way first.
	/// </para>
	/// <para>
	/// NOTE: the inherited ToLiteral emits base64 inside a cast, and T-SQL accepts that and silently misreads it - it
	/// stores the ASCII bytes of the base64 text, truncated to the column width, rather than the value. It is unreachable
	/// with this device's own default, because a scalar type's ToLiteral is only substituted into a statement when the
	/// command has parameters off, which for a cursor follows SQLDevice.UseParametersForCursors, and this device sets that
	/// on; but that is a settable device attribute, so it is a real latent defect rather than a theoretical one, and it is
	/// wrong in SQLBinary for both devices rather than being this class's slip.
	/// bug-sql-device-binary-literals-are-base64-text owns it; do not fix it here.
	/// </para>
	/// </remarks>
	public class MSSQLMSSQLBinary : SQLBinary
	{
		public MSSQLMSSQLBinary(int AID, string AName) : base(AID, AName) { }

		protected int GetLength(MetaData AMetaData)
		{
			return Int32.Parse(GetTag("Storage.Length", "30", AMetaData));
		}

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLByteArrayType(GetLength(AMetaData));
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return String.Format("binary({0})", GetLength(AMetaData)); // todo: what about varbiniary?
		}
	}

	/// <summary>
	/// MSSQL type : geography
	/// D4 Type : MSSQLGeography
	/// </summary>
	/// <remarks>
	/// <para>
	/// The value is SQL Server's own serialization of the shape, which the connection reads as bytes (MSSQLCursor) and
	/// this type writes back unchanged; nothing here interprets it. SQLBinary converts both shapes a D4 Binary value
	/// takes, a byte array and a StreamID, which is why the class derives from it.
	/// </para>
	/// <para>
	/// The SQL parameter type is a byte array of declared length 0, which both of MSSQLCommand's parameter descriptions
	/// treat as "the value's own length": DescribedLength grows it to the value, so the server-side cursor path declares
	/// binary(n) of exactly that length, or varbinary(max) past 8000 bytes or for a null, and the client-side path grows
	/// SqlDbType.Binary's size the same way (DotNetCommand). Each of those shapes was measured to insert a geography
	/// value whole and unpadded, from a 22-byte point to a 48,032-byte line string, and a null as null (SQL Server 2016
	/// LocalDB, 2026-12-18). A declaration wider than the value cannot arise, because nothing declares one. A new SQL
	/// type binding SqlDbType.VarBinary of size -1 was weighed and declined: it would be a new type in the engine's
	/// connection surface that every connection class would have to handle or refuse, for nothing these measurements ask
	/// for. The base class's SQLBinaryType is not usable here: it binds image, which SQL Server refuses for a geography
	/// parameter ("Operand type clash") and which a server-side cursor cannot declare at all.
	/// </para>
	/// <para>
	/// NOTE: the inherited ToLiteral writes base64 inside a cast, which SQL Server refuses for this type (it does not
	/// misread it, as it does for binary). It is reached only with the device attribute UseParametersForCursors off, and
	/// bug-sql-device-binary-literals-are-base64-text owns it for every binary type; do not fix it here.
	/// </para>
	/// </remarks>
	public class MSSQLGeography : SQLBinary
	{
		public MSSQLGeography(int AID, string AName) : base(AID, AName) { }

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLByteArrayType(0);
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "geography";
		}
	}

	/// <summary>
	/// MSSQL type : geometry
	/// D4 Type : MSSQLGeometry
	/// </summary>
	/// <remarks>
	/// The twin of <see cref="MSSQLGeography"/>, whose remarks carry the reasons for the parameter type and the NOTE on
	/// ToLiteral; both apply here unchanged.
	/// </remarks>
	public class MSSQLGeometry : SQLBinary
	{
		public MSSQLGeometry(int AID, string AName) : base(AID, AName) { }

		public override SQLType GetSQLType(MetaData AMetaData)
		{
			return new SQLByteArrayType(0);
		}

		protected override string InternalNativeDomainName(MetaData AMetaData)
		{
			return "geometry";
		}
	}
}