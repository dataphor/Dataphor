/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.ComponentModel;

namespace Alphora.Dataphor.Frontend.Client
{
	public abstract class ShowLinkAction : Action, IShowLinkAction
	{
		// URL

		string _uRL = String.Empty;
		
		// NOTE: the setter validates by construction, so a value that is not an absolute address - an empty string,
		// or a relative path - raises UriFormatException from here rather than a Dataphor error with a code. Harmless
		// in the shipped documents, none of which writes an empty or relative url, but a user can reach it in
		// Sample05 by clearing the address box before pressing Execute. Give the node its own validation if a
		// deployment ever reports the raw exception, or if a document is found that seeds the property this way.
		[DefaultValue("")]
		[Description("A URL pointing to the web page to be loaded.")]
		public string URL
		{
			get	{ return _uRL; }
			set	{ _uRL = (new Uri(value)).AbsoluteUri;	}
		}
	}
}
