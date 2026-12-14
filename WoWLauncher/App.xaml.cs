using System;
using System.IO;
using System.Windows;

namespace WoWLauncher
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                try
                {
                    string logPath = Path.Combine(Path.GetTempPath(), "WoILauncher-startup-error.txt");
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:O}] Unhandled exception (terminating={args.IsTerminating}):{Environment.NewLine}{args.ExceptionObject}{Environment.NewLine}{Environment.NewLine}");
                }
                catch { }
            };

            DispatcherUnhandledException += (_, args) =>
            {
                try
                {
                    string logPath = Path.Combine(Path.GetTempPath(), "WoILauncher-startup-error.txt");
                    File.AppendAllText(logPath,
                        $"[{DateTime.Now:O}] Dispatcher exception:{Environment.NewLine}{args.Exception}{Environment.NewLine}{Environment.NewLine}");
                    MessageBox.Show(
                        $"The World of Immortality Launcher encountered an error and could not continue.\n\nA diagnostic log was saved to:\n{logPath}\n\n{args.Exception.Message}",
                        "Launcher startup error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                catch { }
            };

            base.OnStartup(e);
        }
    }
}
