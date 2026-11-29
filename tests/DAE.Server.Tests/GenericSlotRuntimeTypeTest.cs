/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;

using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A native value put into a generic slot keeps the scalar type of the value itself, so the slot can be written
	/// physically. Three slots: a value wrapped with no declared type, a value wrapped as the generic System.Scalar,
	/// and a row column declared Generic.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The reproduction of the defect that stopped the Windows client from opening any form at all
	/// (ui-samples-run-harness). Each slot asks IValueManager.GetRuntimeType what type the value is, and all three
	/// handed it the value's Type rather than the value - a signature change from 2018 that these three call sites
	/// were not moved onto. GetRuntimeType calls GetType for itself, so it was asked about System.RuntimeType, knew
	/// nothing about it, and answered the generic System.Scalar for every value. System.Scalar has no class
	/// definition and so no conveyor, which made the first physical write of such a value throw a null reference
	/// inside the class loader. The client meets that on its first document: Frontend.GetCRC32, which its document
	/// cache calls through LoadIfNecessary before it loads anything, wraps its generic argument this way.
	/// </para>
	/// <para>
	/// At the value classes rather than in D4 because that is the lowest layer that shows it: the slots are three
	/// lines of three different files, and the only D4-visible door to the first of them is a Frontend operator,
	/// which would put the case on a server carrying that library to say something about the engine.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class GenericSlotRuntimeTypeTest : InProcessTestFixture
	{
		/// <summary>The three ways a native value reaches a slot whose declared type does not say what it is.</summary>
		public enum GenericSlot { NoDeclaredType, GenericScalarType, GenericRowColumn }

		/// <summary>A value long enough that its physical size is plainly more than a scalar header.</summary>
		private const string SampleValue = "This is a good long string";

		[TestCase(GenericSlot.NoDeclaredType)]
		[TestCase(GenericSlot.GenericScalarType)]
		[TestCase(GenericSlot.GenericRowColumn)]
		public void AValuePutInAGenericSlotKeepsTheScalarTypeOfTheValue(GenericSlot slot)
		{
			using (IDataValue holder = Fill(slot, out Schema.IDataType recorded))
			{
				Assert.That
				(
					recorded.Name,
					Is.EqualTo(Process.DataTypes.SystemString.Name),
					"The slot recorded a type other than the one of the value put into it."
				);

				Assert.That
				(
					holder.GetPhysicalSize(true),
					Is.GreaterThan(SampleValue.Length),
					"The value did not write as much as it holds."
				);
			}
		}

		/// <summary>Puts SampleValue into the named slot, answering what holds it and the type the slot recorded for it.</summary>
		private IDataValue Fill(GenericSlot slot, out Schema.IDataType recorded)
		{
			switch (slot)
			{
				case GenericSlot.NoDeclaredType :
				{
					IDataValue value = DataValue.FromNative(Manager, SampleValue);
					recorded = value.DataType;
					return value;
				}

				case GenericSlot.GenericScalarType :
				{
					IDataValue value = DataValue.FromNative(Manager, Process.DataTypes.SystemScalar, SampleValue);
					recorded = value.DataType;
					return value;
				}

				case GenericSlot.GenericRowColumn :
				{
					Schema.RowType rowType = new Schema.RowType();
					rowType.Columns.Add(new Schema.Column("Value", Process.DataTypes.SystemGeneric));
					Row row = new Row(Manager, rowType);
					row[0] = SampleValue;
					recorded = ((NativeRow)row.AsNative).DataTypes[0];
					return row;
				}

				default : throw new ArgumentOutOfRangeException(nameof(slot));
			}
		}

		private IValueManager Manager { get { return Process.ValueManager; } }
	}
}
