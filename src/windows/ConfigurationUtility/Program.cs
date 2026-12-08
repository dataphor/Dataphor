using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Alphora.Dataphor.Frontend.Client.Windows;


namespace Alphora.Dataphor.DAE.Service.ConfigurationUtility
{
    public class Program
    {

        private static string SFSilentMode = @"/s";

        public static string SilentMode
        {
            get
            {
                return SFSilentMode;
            }

        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.ThreadException += new ThreadExceptionEventHandler(ThreadException);
            System.Diagnostics.Process[] processes;
            // See if this is already running
            processes = System.Diagnostics.Process.GetProcessesByName("DAEConfigUtil");
            // There will be 1 running...this one!  But any more, and we just exit.
            if (processes.Length <= 1)
            {
                ApplicationForm appForm;
                try
                {
                    appForm = new ApplicationForm((args.Length > 0) && (args[0] == SFSilentMode));
                }
                catch (Exception exception)
                {
                    // Without this, a start-up failure was reported and then Application.Run below started a message
                    // loop with no window and no notification icon: a process the user could neither see nor close.
                    HandleException(exception);
                    return;
                }

                // NOTE: a silent start with "Show Icon in the System Tray" switched off leaves nothing to see and
                // nothing to click, and silent mode is exactly how the run-at-startup registry value starts this
                // program - so 3.1 left such a process running at every logon. Refusing the message loop ends that.
                if (!appForm.HasVisibleUI)
                    return;

                Application.Run();
            }
        }

        protected static void ThreadException(object sender, ThreadExceptionEventArgs args)
        {
            HandleException(args.Exception);
        }

        public static void HandleException(Exception exception)
        {
            Session.HandleException(exception);
        }
    }
}
