/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
	public class ShowLinkAction : Client.ShowLinkAction
	{
		protected override void InternalExecute(INode sender, EventParams paramsValue)
		{
			// UseShellExecute defaulted to true on .NET Framework and is false on .NET, where starting a URL without it
			// throws Win32Exception ("not a valid application for this OS platform"). Shell execution is what opening a
			// link means: the browser the machine is configured with. Same fix as DBFileForm.OpenFile's.
			System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo(URL);
			info.UseShellExecute = true;
			System.Diagnostics.Process.Start(info);
		}
	}

	public class EditFilterAction : DataAction, IEditFilterAction
	{
		protected override void InternalExecute(INode sender, EventParams paramsValue)
		{
			if (Source != null)
			{
				Source.Filter = EditFilterForm.ExecuteEditFilter(Source.Filter);
				Source.DataView.Open();		// Ensure the DataView is open in case a previous filter change caused it to close
			}
		}
	}
}
