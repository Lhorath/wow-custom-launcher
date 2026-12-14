using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;

namespace WoWLauncher.Updater
{
    /// <summary>
    /// Checks for launcher updates and hands off replacement to a temporary updater.
    /// </summary>
    internal sealed class UpdateController
    {
        private const string LauncherBaseUrl = "https://worldofimmortality.com/utility/downloads/Launcher/";
        private const string VersionManifestUrl = LauncherBaseUrl + "version.txt";
        private const string LauncherDownloadUrl = LauncherBaseUrl + "WoWLauncher.exe";
        private const string UpdaterDownloadUrl = LauncherBaseUrl + "WoWLauncher.Updater.exe";
        private const string RealmAddressUrl = "https://patch.worldofimmortality.com/Patch/realm.txt";

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        private readonly MainWindow m_WndRef;
        private string m_RealmAddress = "logon.worldofimmortality.com";
        private bool m_NeedsUpdate;

        public bool NeedsUpdate => m_NeedsUpdate;
        public string RealmAddress => m_RealmAddress;

        public UpdateController(MainWindow wndRef)
        {
            m_WndRef = wndRef;
        }

        /// <summary>
        /// Checks the remote manifest. Manifest format: version on line 1,
        /// SHA-256 of WoWLauncher.exe on line 2.
        /// </summary>
        public async Task CheckForUpdatesAsync()
        {
            try
            {
                string manifest = await Http.GetStringAsync(VersionManifestUrl);
                string[] lines = manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                if (lines.Length < 2 ||
                    !Version.TryParse(lines[0].Trim(), out Version? onlineVersion) ||
                    !IsSha256(lines[1].Trim()))
                {
                    return;
                }

                Version localVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
                m_NeedsUpdate = onlineVersion > localVersion;

                if (!m_NeedsUpdate)
                    return;

                MessageBoxResult choice = MessageBox.Show(
                    m_WndRef,
                    $"A new launcher version ({onlineVersion}) is available. Update now?",
                    "Launcher update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    MessageBoxResult.Yes);

                if (choice != MessageBoxResult.Yes)
                    return;

                await DownloadAndStartUpdaterAsync(lines[1].Trim());
            }
            catch (Exception ex)
            {
                // An unavailable update server must not prevent the game launcher from opening.
                Debug.WriteLine($"Launcher update check failed: {ex}");
            }
        }

        private async Task DownloadAndStartUpdaterAsync(string expectedHash)
        {
            string tempDirectory = Path.Combine(Path.GetTempPath(), "WoILauncherUpdate");
            Directory.CreateDirectory(tempDirectory);

            string newLauncherPath = Path.Combine(tempDirectory, "WoWLauncher.new.exe");
            string updaterPath = Path.Combine(tempDirectory, "WoWLauncher.Updater.exe");

            m_WndRef.progressInfo.Visibility = Visibility.Visible;
            m_WndRef.progressInfo.Content = "Downloading launcher update...";

            byte[] launcherBytes = await Http.GetByteArrayAsync(LauncherDownloadUrl);
            await File.WriteAllBytesAsync(newLauncherPath, launcherBytes);

            string actualHash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(newLauncherPath))
            {
                actualHash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(newLauncherPath);
                throw new InvalidDataException("The downloaded launcher failed SHA-256 verification.");
            }

            byte[] updaterBytes = await Http.GetByteArrayAsync(UpdaterDownloadUrl);
            await File.WriteAllBytesAsync(updaterPath, updaterBytes);

            string? currentExecutable = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(currentExecutable))
                throw new InvalidOperationException("Unable to determine the current launcher executable path.");

            ProcessStartInfo startInfo = new ProcessStartInfo(updaterPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--pid");
            startInfo.ArgumentList.Add(Process.GetCurrentProcess().Id.ToString());
            startInfo.ArgumentList.Add("--target");
            startInfo.ArgumentList.Add(currentExecutable);
            startInfo.ArgumentList.Add("--source");
            startInfo.ArgumentList.Add(newLauncherPath);
            startInfo.ArgumentList.Add("--sha256");
            startInfo.ArgumentList.Add(expectedHash);

            Process.Start(startInfo);
            Application.Current.Shutdown();
        }

        /// <summary>
        /// Retrieves the realm address without blocking the UI thread.
        /// </summary>
        public async Task RetrieveRealmIPAsync()
        {
            m_RealmAddress = "logon.worldofimmortality.com";

            try
            {
                string address = (await Http.GetStringAsync(RealmAddressUrl)).Trim();
                if (!string.IsNullOrWhiteSpace(address) && !address.Contains(" "))
                    m_RealmAddress = address;

                string realmFile = Path.Combine(AppContext.BaseDirectory, "Data", "enUS", "realmlist.wtf");
                Directory.CreateDirectory(Path.GetDirectoryName(realmFile)!);
                await File.WriteAllTextAsync(realmFile, $"set realmlist {m_RealmAddress}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Realm address update failed: {ex}");

                string realmFile = Path.Combine(AppContext.BaseDirectory, "Data", "enUS", "realmlist.wtf");
                if (File.Exists(realmFile))
                {
                    string existing = (await File.ReadAllTextAsync(realmFile)).Trim();
                    string[] parts = existing.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3)
                        m_RealmAddress = parts[2];
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(realmFile)!);
                    await File.WriteAllTextAsync(realmFile, $"set realmlist {m_RealmAddress}");
                }
            }
        }

        private static bool IsSha256(string value)
        {
            return value.Length == 64 && value.All(Uri.IsHexDigit);
        }
    }
}