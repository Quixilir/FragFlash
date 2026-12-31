using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace FragFlash
{
    public partial class App : System.Windows.Application
    {
        private Mutex single;
        private EventWaitHandle showRequest;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // Two copies would fight over the same game data. Show the running one instead.
            single = new Mutex(true, @"Local\FragFlash.Single", out bool first);
            showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FragFlash.Show");
            if (!first)
            {
                showRequest.Set();
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                Logger.LogError("Unexpected error", args.Exception);
                args.Handled = true;
                Dialog.Show("Something went wrong", args.Exception.Message + "\n\nDetails are in debug_log.txt in the data folder.");
            };

            int community = Array.IndexOf(e.Args, "--community");
            if (community >= 0 && community + 1 < e.Args.Length) Community.Address = e.Args[community + 1].TrimEnd('/') + "/";

            try
            {
                Hub.Start(FindDataFolder(e.Args));
            }
            catch (Exception ex)
            {
                Logger.LogError("Start failed", ex);
                Dialog.Show("FragFlash could not start", ex.Message);
                Shutdown();
                return;
            }

            var window = new MainWindow();
            MainWindow = window;
            ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) => Dispatcher.BeginInvoke(window.Restore), null, -1, false);
            if (Array.IndexOf(e.Args, Autostart.Argument) < 0) window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Hub.Stop();
            base.OnExit(e);
        }

        /// <summary>Data is kept beside the program, or in the user's profile when that folder is read-only.</summary>
        private static string FindDataFolder(string[] arguments)
        {
            int index = Array.IndexOf(arguments, "--data");
            if (index >= 0 && index + 1 < arguments.Length)
            {
                Directory.CreateDirectory(arguments[index + 1]);
                return Path.GetFullPath(arguments[index + 1]);
            }

            string beside = AppContext.BaseDirectory.TrimEnd('\\');
            string probe = Path.Combine(beside, ".fragflash-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return beside;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FragFlash");
                Directory.CreateDirectory(profile);
                return profile;
            }
        }
    }
}
