/*
	Alphora Dataphor
	© Copyright 2000-2009 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Text;
using Alphora.Dataphor.DAE.Language;

namespace Alphora.Dataphor.DAE.Debug
{
	public static class SourceUtility
	{
		/// <summary>
		/// Copies a delimited section out of a given script.
		/// </summary>
		// NOTE: this walks the script by character with no bounds check, so line information that disagrees with the script
		// throws rather than returning a short section. Every caller passes line information the parser read off that same
		// script, so the two agree; since fix-a-nested-compile-hides-the-script-being-compiled one of those scripts comes
		// from the catalog store rather than from a client, and a throw there fails the load of a catalog object. If a stored
		// script is ever rewritten by anything but the emitter that parsed it, clamp the two walks to the script's length.
		public static string CopySection(string script, LineInfo lineInfo)
		{
			int pos = 0;
			for (int index = 1; index < lineInfo.Line; index++)
				while (script[pos++] != '\n');
				
			// EndLinePos is a column of EndLine: when the section ends on the line it starts on, count it from the start of that line, not from the start column
			int lineStart = pos;
			for (int index = 1; index < lineInfo.LinePos; index++)
				pos++;
				
			int endPos = lineStart;
			for (int index = lineInfo.Line; index < lineInfo.EndLine; index++)
				while (script[endPos++] != '\n');
				
			for (int index = 1; index < lineInfo.EndLinePos; index++)
				endPos++;
				
			return script.Substring(pos, endPos - pos);
		}
	}
}
