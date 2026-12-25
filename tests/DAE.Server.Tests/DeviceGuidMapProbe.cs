/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The whole of the live device fixtures' "does every map over a D4 <c>Guid</c> answer what the engine answers?"
	/// case: the values, the table that holds them on the device under test, and the probe over the six maps.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Shared rather than written out per fixture - unlike the rendering case, whose rows differ by what each server
	/// accepts - because a Guid is the same value on every server, so the two fixtures had the same five rows, the same
	/// six maps and the same table, character for character. <see cref="LiveDeviceTest"/> asks it of a SQL Server device
	/// and <see cref="LivePGSQLDeviceTest"/> of a PostgreSQL one; what each keeps is its own remarks, saying which maps
	/// were defects there and why, and its own environment gate.
	/// </para>
	/// <para>
	/// Expectations are read from the engine at run time rather than written here, for the reason each fixture's
	/// rendering case gives at length: a value in C# would be a second oracle beside the device-coverage corpus
	/// (decision D2), and this family is one where the corpus's own expectation contradicts the engine - its
	/// NameFromGuid check wants the underscored form without the <c>Object_</c> prefix that
	/// Schema.Object.NameFromGuid puts on every name it makes, and the engine's answer is the specification there
	/// (<see cref="DeviceCoverageCorpus.EngineAnswerRule"/>).
	/// </para>
	/// </remarks>
	public static class DeviceGuidMapProbe
	{
		/// <summary>The table the probe writes, on the device under test.</summary>
		private const string GuidTableName = "GuidColumnTest";

		/// <summary>
		/// The values the probe writes, each as the text its selector takes; the table's text column carries the same
		/// text beside the Guid. Row 2 is written in upper case, which both sides must render in lower case - and which
		/// is the half of the SQL Server defect no other row reaches, T-SQL rendering a uniqueidentifier in upper case
		/// whatever case it was written in. The rest are an all-zero value, a value with the high bit of the first group
		/// set, and two ordinary ones.
		/// </summary>
		private static readonly (int Id, string Written)[] GuidRows =
		[
			(1, "1d00f663-1111-2222-3333-444455556666"),
			(2, "1D00F663-AAAA-BBBB-CCCC-DDDDEEEEFFFF"),
			(3, "00000000-0000-0000-0000-000000000000"),
			(4, "80000000-0000-0000-0000-000000000001"),
			(5, "12345678-91ab-cdef-abcd-0123456789ab")
		];

		/// <summary>The three maps that render a Guid as text, as D4 names them; each is applied to the Guid column.</summary>
		private static readonly string[] GuidRenderings = [ "ReadValue", "ToString", "NameFromGuid" ];

		/// <summary>
		/// The three maps that make a Guid out of text, as D4 writes them over the probe's own columns: the Value
		/// representation's selector and write accessor, and the AsString representation's selector.
		/// </summary>
		private static readonly string[] GuidSelectors = [ "Guid(S)", "Guid.AsString(S)", "Guid.WriteValue(G, S)" ];

		/// <summary>Creates the Guid table - a Guid column and the text of the same value beside it - and writes the rows.</summary>
		private static string GuidTableCreation(string libraryName, string deviceName)
		{
			var rows = new string[GuidRows.Length];
			for (int index = 0; index < GuidRows.Length; index++)
				rows[index] = String.Format("row {{ {0} ID, Guid(\"{1}\") G, \"{1}\" S }}", GuidRows[index].Id, GuidRows[index].Written);
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ ID : Integer, G : Guid, S : String static tags {{ Storage.Length = \"50\" }}, key {{ ID }} }};\r\n" +
						"insert table {{ {3} }} into {1};\r\n",
					libraryName,
					GuidTableName,
					deviceName,
					String.Join(", ", rows)
				);
		}

		/// <summary>
		/// Writes the table, asks each of the six maps of each value, and answers the lines on which the device and the
		/// engine disagreed - empty when every map answered what the engine answers. The table is dropped on every path.
		/// </summary>
		/// <remarks>
		/// The three maps that render a Guid as text are compared with the text the engine renders for the same value.
		/// The three that make a Guid out of text are asked through a restriction against the Guid column rather than
		/// through a projection, which is where the value's own type has to be right: an uncast character column
		/// survives being read back as a Guid, because the device's own type class converts a string, so those three
		/// maps are only wrong where the native Guid type itself has to be used.
		/// </remarks>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName)
		{
			instance.ExecuteScript(GuidTableCreation(libraryName, deviceName));
			try
			{
				var disagreements = new List<string>();
				foreach (var row in GuidRows)
				{
					foreach (var rendering in GuidRenderings)
						DeviceMapComparison.CompareWithTheEngine
						(
							instance,
							disagreements,
							String.Format("{0}(Guid(\"{1}\"))", rendering, row.Written),
							String.Format("({0}.{1} add {{ {2}(G) Rendered }})[{3} by {{ ID }}].Rendered", libraryName, GuidTableName, rendering, row.Id),
							String.Format("{0}(Guid(\"{1}\"))", rendering, row.Written)
						);
					foreach (var selector in GuidSelectors)
						DeviceMapComparison.CompareWithTheEngine
						(
							instance,
							disagreements,
							String.Format("G = {0} over \"{1}\"", selector, row.Written),
							String.Format("Count({0}.{1} where ID = {2} and G = {3})", libraryName, GuidTableName, row.Id, selector),
							String.Format("Count(table {{ row {{ {0} ID, Guid(\"{1}\") G, \"{1}\" S }} }} where ID = {0} and G = {2})", row.Id, row.Written, selector)
						);
				}
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", libraryName, GuidTableName));
			}
		}
	}
}
