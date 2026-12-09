/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Data;
using System.Data.Common;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Provider;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the ADO.NET provider's reader reports about a column that carries none of the DAEDataReader metadata tags,
	/// which is every column of an ordinary table: the defaults DAEDataReader's own documentation promises - a column
	/// size of Int32.MaxValue, 28 and 4 for a decimal's precision and scale, and false for IsLong, IsReadOnly and
	/// IsAutoIncrement.
	/// </summary>
	/// <remarks>
	/// The reproduction of the defect ui-client-layering's review found: the six tag lookups behind those defaults
	/// asked for absence with "tag != null", and a metadata Tag is a struct (MetaData.cs defines USESTRUCTTAG), so the
	/// comparison was always true and an absent tag was read as a tag whose value is the empty string. Convert.ToInt32
	/// of that throws, so GetSchemaTable threw FormatException for every untagged column - which is to say for every
	/// ordinary query - rather than returning the documented defaults. The file's seventh lookup, for NativeType, had
	/// the idiom the engine uses everywhere, "tag != Tag.None", and was right.
	/// </remarks>
	[TestFixture]
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static
	// state (see the note on TestServerInstance).
	public class ProviderSchemaTableTest : InProcessTestFixture
	{
		[Test]
		public void TheSchemaTableReportsTheDocumentedDefaultsForAnUntaggedColumn()
		{
			Instance.ExecuteScript("create table ProviderSchemaTableTestTable { ID : Integer, Name : String, Amount : Decimal, key { ID } };");

			using (DAEConnection connection = new DAEConnection())
			{
				connection.Open(Server, Session, Process);
				// The constructor rather than connection.CreateCommand(), so that the whole command is one expression;
				// which of the two routes a command comes from is ProviderCommandTest's subject, not this fixture's.
				using (DbCommand command = new DAECommand("select ProviderSchemaTableTestTable", connection))
				{
					using (DbDataReader reader = command.ExecuteReader())
					{
						DataTable schema = reader.GetSchemaTable();

						Assert.That(schema.Rows.Count, Is.EqualTo(3), "One row per column of the table.");
						foreach (DataRow column in schema.Rows)
						{
							string name = (string)column["ColumnName"];
							Assert.That(column["ColumnSize"], Is.EqualTo(Int32.MaxValue), name + ": an untagged column's size is the documented default.");
							Assert.That(column["IsLong"], Is.False, name + ": no column of this table is a BLOB.");
							Assert.That(column["IsReadOnly"], Is.False, name + ": the documented default.");
							Assert.That(column["IsAutoIncrement"], Is.False, name + ": the documented default.");
							// The provider type is the column's Dataphor type; the CLR type is reported separately, as DataType.
							Assert.That(column["ProviderType"], Is.InstanceOf<Schema.IDataType>(), name + ": ProviderType is the Dataphor type.");
						}

						// Precision and scale are reported for a decimal column only; the other two carry DBNull.
						DataRow amount = schema.Select("ColumnName = 'Amount'")[0];
						Assert.That(amount["NumericPrecision"], Is.EqualTo(DAEDataReader.DefaultNumericPrecision));
						Assert.That(amount["NumericScale"], Is.EqualTo(DAEDataReader.DefaultNumericScale));
						Assert.That(amount["DataType"], Is.EqualTo(typeof(decimal)));
						Assert.That(((Schema.IDataType)amount["ProviderType"]).Name, Is.EqualTo("System.Decimal"));
						Assert.That(schema.Select("ColumnName = 'ID'")[0]["NumericPrecision"], Is.EqualTo(DBNull.Value));
					}
				}
			}
		}
	}
}
