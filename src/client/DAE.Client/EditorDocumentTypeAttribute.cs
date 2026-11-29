/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;

namespace Alphora.Dataphor.DAE.Client.Design
{
	/// <summary> Specifies the type of document to use for multi-line property editing. </summary>
	/// <remarks>
	/// Not design-time-only, in spite of the namespace it was declared in: Dataphoria reads it at run time to pick the
	/// editor language for a property (Services\PropertyTextEditor.cs), and properties across DAE.Client,
	/// Frontend.Client, Frontend.Client.Windows and DAE.Client.Controls carry it. It has no user-interface dependency,
	/// so it stays in this library; ui-client-layering deleted the rest of what was beside it here.
	/// </remarks>
	[AttributeUsage(AttributeTargets.Property)]
	public class EditorDocumentTypeAttribute : Attribute
	{
		public EditorDocumentTypeAttribute(string documentTypeID)
		{
			_documentTypeID = documentTypeID;
		}

		private string _documentTypeID;
		public string DocumentTypeID
		{
			get { return _documentTypeID; }
			set { _documentTypeID = value; }
		}
	}
}
