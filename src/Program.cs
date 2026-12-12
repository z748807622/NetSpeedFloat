using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace NetSpeedFloat
{
    internal static class Program
    {
        private const string MutexName = "Local\\NetSpeedFloat.SingleInstance";

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                try
                {
                    EnableDpiAwareness();
                }
                catch
                {
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += OnThreadException;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

                Settings settings;
                try
                {
                    settings = Settings.Load();
                }
                catch
                {
                    settings = new Settings();
                }

                Application.Run(new WidgetForm(settings));
            }
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                NativeMethods.SetProcessDpiAwareness(1); // PROCESS_SYSTEM_DPI_AWARE
                return;
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }

            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch
            {
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            LogError(e.Exception);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            LogError(e.ExceptionObject as Exception);
        }

        internal static void LogError(Exception exception)
        {
            if (exception == null)
            {
                return;
            }

            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + exception + Environment.NewLine;
            string[] candidates = new string[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NetSpeedFloat-error.log"),
                Path.Combine(Path.GetTempPath(), "NetSpeedFloat-error.log")
            };

            foreach (string path in candidates)
            {
                try
                {
                    File.AppendAllText(path, line);
                    return;
                }
                catch
                {
                }
            }
        }
    }
}
