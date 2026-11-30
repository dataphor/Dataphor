/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.Dataphoria;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The Win32 notification structures Dataphoria's own tree view reads, which is how the form designer draws where a
	/// dropped element will land. A field declared one word wide where the native one is a pointer costs nothing in a
	/// 32-bit process and silently moves every field after it in a 64-bit one - and the program was built 32-bit for
	/// its whole life before the move to .NET 10. Nothing throws when that happens: the notification is read as
	/// nonsense, the code that draws the feedback is never reached, and the designer simply stops showing it.
	/// </summary>
	/// <remarks>
	/// Written as a layout calculation rather than a table of numbers so that it says what it means - each field is
	/// listed with the width of the native field it stands for - and so that it holds on either architecture. It is the
	/// reproduction of the defect that left the node tree with no insertion feedback on .NET 10, and it covers the
	/// whole set rather than the four fields that were wrong, because the next one of these will be a different field.
	///
	/// Every field's offset and width is compared, not just the structure's total size. Total size alone is not enough:
	/// padding can absorb a narrowed field and leave the size unchanged, which is what happens to the last field of a
	/// structure that already aligns to a pointer - narrow <c>TVITEM.lParam</c> back to <c>int</c> and the structure is
	/// still 56 bytes on a 64-bit machine, so a size check passes while the field is wrong.
	/// </remarks>
	[TestFixture]
	public class DataphoriaNativeStructTest
	{
		/// <summary>One field of a native structure: what it is called in C, and how wide and how aligned it is.</summary>
		private sealed class NativeField
		{
			public NativeField(string name, int size, List<NativeField> fields)
			{
				Name = name;
				_size = size;
				_fields = fields;
			}

			private readonly int _size;
			private readonly List<NativeField> _fields;

			public string Name { get; }

			/// <summary>A nested structure is as wide as it is - padded to its own alignment - not as wide as its fields add up to.</summary>
			public int Width
			{
				get { return _fields != null ? NativeSize(_fields) : (_size == Pointer ? IntPtr.Size : _size); }
			}

			/// <summary>A structure aligns as its widest member does; a scalar aligns as its own width.</summary>
			public int Alignment
			{
				get { return _fields != null ? NativeAlignment(_fields) : Width; }
			}
		}

		/// <summary>Stands in for a native field whose width is the machine's pointer size.</summary>
		private const int Pointer = -1;

		private static NativeField Field(string name, int size)
		{
			return new NativeField(name, size, null);
		}

		/// <summary>A field that is itself a structure.</summary>
		private static NativeField Field(string name, List<NativeField> fields)
		{
			return new NativeField(name, 0, fields);
		}

		// RECT { LONG left, top, right, bottom }
		private static List<NativeField> Rect()
		{
			return new List<NativeField> { Field("left", 4), Field("top", 4), Field("right", 4), Field("bottom", 4) };
		}

		// NMHDR { HWND hwndFrom; UINT_PTR idFrom; UINT code; }
		private static List<NativeField> Nmhdr()
		{
			return new List<NativeField> { Field("hwndFrom", Pointer), Field("idFrom", Pointer), Field("code", 4) };
		}

		// NMCUSTOMDRAW { NMHDR hdr; DWORD dwDrawStage; HDC hdc; RECT rc; DWORD_PTR dwItemSpec; UINT uItemState; LPARAM lItemlParam; }
		private static List<NativeField> Nmcustomdraw()
		{
			return new List<NativeField>
			{
				Field("hdr", Nmhdr()),
				Field("dwDrawStage", 4),
				Field("hdc", Pointer),
				Field("rc", Rect()),
				Field("dwItemSpec", Pointer),
				Field("uItemState", 4),
				Field("lItemlParam", Pointer)
			};
		}

		// NMTVCUSTOMDRAW { NMCUSTOMDRAW nmcd; COLORREF clrText; COLORREF clrTextBk; int iLevel; }
		private static List<NativeField> Nmtvcustomdraw()
		{
			return new List<NativeField>
			{
				Field("nmcd", Nmcustomdraw()),
				Field("clrText", 4),
				Field("clrTextBk", 4),
				Field("iLevel", 4)
			};
		}

		// TVITEM { UINT mask; HTREEITEM hItem; UINT state, stateMask; LPTSTR pszText; int cchTextMax, iImage,
		//          iSelectedImage, cChildren; LPARAM lParam; }
		private static List<NativeField> Tvitem()
		{
			return new List<NativeField>
			{
				Field("mask", 4), Field("hItem", Pointer), Field("state", 4), Field("stateMask", 4),
				Field("pszText", Pointer), Field("cchTextMax", 4), Field("iImage", 4), Field("iSelectedImage", 4),
				Field("cChildren", 4), Field("lParam", Pointer)
			};
		}

		/// <summary>The size a C compiler would give the structure: every field aligned, the whole rounded up to the structure's own alignment.</summary>
		private static int NativeSize(IEnumerable<NativeField> fields)
		{
			int offset = 0;
			foreach (NativeField field in fields)
			{
				offset = Align(offset, field.Alignment);
				offset += field.Width;
			}
			return Align(offset, NativeAlignment(fields));
		}

		private static int NativeAlignment(IEnumerable<NativeField> fields)
		{
			int alignment = 1;
			foreach (NativeField field in fields)
				alignment = Math.Max(alignment, field.Alignment);
			return alignment;
		}

		private static int Align(int offset, int width)
		{
			int remainder = offset % width;
			return remainder == 0 ? offset : offset + width - remainder;
		}

		/// <summary>Every field, where it sits and how wide it is, and then the whole structure's size - one readable line.</summary>
		private static string Describe(IEnumerable<string> fields, int size)
		{
			var text = new StringBuilder();
			foreach (string field in fields)
				text.Append(field).Append(' ');
			return text.Append("size=").Append(size).ToString();
		}

		/// <summary>Where a C compiler would put each field of the native structure, and how wide each one is.</summary>
		private static string NativeLayout(List<NativeField> fields)
		{
			var described = new List<string>();
			int offset = 0;
			foreach (NativeField field in fields)
			{
				offset = Align(offset, field.Alignment);
				described.Add(field.Name + "@" + offset + ":" + field.Width);
				offset += field.Width;
			}
			return Describe(described, NativeSize(fields));
		}

		/// <summary>
		/// Where the marshaller puts each field of the declaration, and how wide each declared field is. A field the
		/// declaration does not have says so rather than throwing, so a renamed field reads as a layout difference
		/// instead of as a broken test case source.
		/// </summary>
		private static string DeclaredLayout(Type declared, List<NativeField> fields)
		{
			var described = new List<string>();
			foreach (NativeField field in fields)
			{
				FieldInfo declaration = declared.GetField(field.Name);
				described.Add
				(
					declaration == null
						? field.Name + "@absent"
						: field.Name + "@" + (int)Marshal.OffsetOf(declared, field.Name) + ":" + Marshal.SizeOf(declaration.FieldType)
				);
			}
			return Describe(described, Marshal.SizeOf(declared));
		}

		/// <remarks>
		/// Both layouts are rendered to text here rather than passed as field lists, so that the case takes no type this
		/// fixture keeps to itself - a test method whose parameter is a private type is not discovered at all.
		/// </remarks>
		public static IEnumerable<TestCaseData> Structures()
		{
			yield return Case(typeof(NMHDR), Nmhdr());
			yield return Case(typeof(RECT), Rect());
			yield return Case(typeof(NMCUSTOMDRAW), Nmcustomdraw());
			yield return Case(typeof(NMTVCUSTOMDRAW), Nmtvcustomdraw());
			yield return Case(typeof(TVITEM), Tvitem());
		}

		private static TestCaseData Case(Type declared, List<NativeField> fields)
		{
			return
				new TestCaseData(NativeLayout(fields), DeclaredLayout(declared, fields))
					.SetArgDisplayNames(declared.Name);
		}

		/// <summary>
		/// Each declaration lays out exactly as the native structure does on this machine. A field declared too narrow
		/// shows up as its own width being wrong, and as every field after it sitting at the wrong offset - which is the
		/// whole of the defect: those fields are read from the wrong place.
		/// </summary>
		[TestCaseSource(nameof(Structures))]
		public void TheDeclarationMatchesTheNativeLayout(string native, string declared)
		{
			Assert.That(declared, Is.EqualTo(native));
		}
	}
}
