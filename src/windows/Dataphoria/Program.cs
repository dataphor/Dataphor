using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Alphora.Dataphor.DAE.Service;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.Dataphoria
{
    internal class Program
    {
        private static IDataphoria SDataphoriaInstance;
        public static IDataphoria DataphoriaInstance { get { return SDataphoriaInstance; } }

        private static void AppDomainException(object sender, UnhandledExceptionEventArgs args) { }

        /// <summary>
        /// The administrator password collected for an instance this program is creating, held from the question
        /// until the service host that applies it has been built.
        /// </summary>
        /// <remarks>
        /// A static beside the factory call below because that call is a process-wide static too, and because the
        /// value has to outlive the dialog that collected it without living on a form, on a setting or in a file: the
        /// machine's instance list is a world-readable file, which is the whole reason the password is asked for
        /// rather than stored. Held only across <c>Dataphoria.EnsureServerConnection</c>, which clears it in a finally
        /// whatever happens, and taken and cleared in one step by the closure, so a host built a second time supplies
        /// nothing.
        /// </remarks>
        private static string SAdministratorPassword;

        /// <summary>Holds the password the next service host this program builds is to supply; null or empty holds nothing.</summary>
        internal static void HoldAdministratorPassword(string password)
        {
            SAdministratorPassword = (String.IsNullOrEmpty(password) ? null : password);
        }

        /// <summary>Forgets a held password, for the paths on which no host was built to supply it.</summary>
        internal static void ClearAdministratorPassword()
        {
            SAdministratorPassword = null;
        }

        /// <summary>The held password, and in the same step no longer held.</summary>
        private static string TakeAdministratorPassword()
        {
            string result = SAdministratorPassword;
            SAdministratorPassword = null;
            return result;
        }

        public static string DocumentTypeFromFileName(string fileName)
        {
            string result = Path.GetExtension(fileName).ToLower();
            if (result.Length > 0)
                result = result.Substring(1);
            return result;
        }

        /// <summary> Gets a new document expression for a given expression string. </summary>
        public static DocumentExpression GetDocumentExpression(string expression)
        {
            var localExpression = new DocumentExpression(expression);
            if (localExpression.Type != DocumentType.Document)
                throw new DataphoriaException(DataphoriaException.Codes.CanOnlyLiveEditDocuments);
            return localExpression;
        }

        /// <summary> The main entry point for the application. </summary>
        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += AppDomainException;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, true);

            // Visual styles, the text rendering default and the high-resolution mode in one call, which the build
            // generates from this project's ApplicationHighDpiMode so that the mode is written in one place.  It is the
            // half of the switch that does the work: measured 2026-11-30, the property without this call leaves the
            // program reporting Application.HighDpiMode DpiUnaware.  Where EnableVisualStyles() was, and still after
            // SetUnhandledExceptionMode: both must precede the first window, which the shell below is.  It also calls
            // SetCompatibleTextRenderingDefault(false), this program's first such call and also the framework default,
            // so that part changes nothing.  src/windows/WindowsClient/Start.cs carries the same line in the same place.
            ApplicationConfiguration.Initialize();

            Application.ThreadException += ThreadException;
            try
            {
                try
                {
                    // A non-embedded in-process alias - the shape of alias EnsureServerConnection creates on a machine with
                    // no alias configuration - starts a full server with network endpoints inside this process, and raises
                    // ClientException 121137 unless a host application has installed the call that builds that host.
                    // src/windows/WindowsClient/Start.cs carries the same line in the same place and its comment says why
                    // this belongs to a host program rather than to a client library. Inside the try whose catch reports a
                    // failure through HandleException - the outer try has only a finally - and before anything that could
                    // open an alias.
                    DataphorServiceHostFactory.BuildCall =
                        () =>
                        {
                            DataphorServiceHost host = new DataphorServiceHost();
                            // Whatever Dataphoria asked for while creating its own local instance. The server applies it
                            // only on the start that creates that instance's catalog and never reads it back; supplying
                            // null, which is the usual case, supplies nothing. Taken rather than read, so the plaintext
                            // does not outlive the one host it was collected for.
                            host.SupplyAdministratorPassword(TakeAdministratorPassword());
                            return host;
                        };

                    SDataphoriaInstance = new Dataphoria();
                    try
                    {
                        SDataphoriaInstance.OpenFiles(args);
                        Application.Run((Form)SDataphoriaInstance);
                    }
                    finally
                    {
                        SDataphoriaInstance.Dispose();
                        SDataphoriaInstance = null;
                    }
                }
                catch (Exception exception)
                {
                    HandleException(exception);
                }
            }
            finally
            {
                Application.ThreadException -= ThreadException;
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