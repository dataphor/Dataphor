/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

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
	/// whole set rather than the three fields that were wrong, because the next one of these will be a different field.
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

		/// <remarks>
		/// The native width is computed here rather than passed as a field list, so that the case takes no type this
		/// fixture keeps to itself - a test method whose parameter is a private type is not discovered at all.
		/// </remarks>
		public static IEnumerable<TestCaseData> Structures()
		{
			yield return new TestCaseData(typeof(NMHDR), NativeSize(Nmhdr())).SetArgDisplayNames("NMHDR");
			yield return new TestCaseData(typeof(RECT), NativeSize(Rect())).SetArgDisplayNames("RECT");
			yield return new TestCaseData(typeof(NMCUSTOMDRAW), NativeSize(Nmcustomdraw())).SetArgDisplayNames("NMCUSTOMDRAW");
			yield return new TestCaseData(typeof(NMTVCUSTOMDRAW), NativeSize(Nmtvcustomdraw())).SetArgDisplayNames("NMTVCUSTOMDRAW");
			yield return new TestCaseData(typeof(TVITEM), NativeSize(Tvitem())).SetArgDisplayNames("TVITEM");
		}

		/// <summary>
		/// Each declaration is the size the native structure is on this machine. A field declared too narrow shows up
		/// here as a structure several words short, which is the whole of the defect: the fields after it are read
		/// from the wrong offsets.
		/// </summary>
		[TestCaseSource(nameof(Structures))]
		public void TheDeclarationIsTheSizeOfTheNativeStructure(Type declared, int nativeSize)
		{
			Assert.That(Marshal.SizeOf(declared), Is.EqualTo(nativeSize), declared.Name);
		}
	}
}
