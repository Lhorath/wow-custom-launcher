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
            Timeout = TimeSpan.FromSeconds(60)
        };

        private static string UpdateLogPath => Path.Combine(Path.GetTempPath(), "WoILauncher-update.log");

        private readonly MainWindow m_WndRef;
        private string m_RealmAddress = "logon.worldofimmortality.com";
        private bool m_NeedsUpdate;

        public bool NeedsUpdate => m_NeedsUpdate;
        public string RealmAddress => m_RealmAddress;

        public UpdateController(MainWindow wndRef)
        {
            m_WndRef = wndRef;
        }

        public async Task CheckForUpdatesAsync()
        {
            try
            {
                string manifestUrl = AddCacheBuster(VersionManifestUrl);
                LogUpdate("Checking update manifest: " + manifestUrl);
                string manifest = await Http.GetStringAsync(manifestUrl);
                string[] lines = manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                if (lines.Length < 2 ||
                    !Version.TryParse(lines[0].Trim(), out Version? onlineVersion) ||
                    !IsSha256(lines[1].Trim()))
                {
                    LogUpdate("Update manifest is invalid. Manifest contents: " + manifest);
                    return;
                }

                Version localVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
                LogUpdate($"Local launcher version: {localVersion}; remote launcher version: {onlineVersion}.");
                m_NeedsUpdate = onlineVersion > localVersion;

                if (!m_NeedsUpdate)
                {
                    LogUpdate("Launcher is already up to date.");
                    return;
                }

                MessageBoxResult choice = MessageBox.Show(
                    m_WndRef,
                    $"A new launcher version ({onlineVersion}) is available. Update now?",
                    "Launcher update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    MessageBoxResult.Yes);

                if (choice != MessageBoxResult.Yes)
                {
                    LogUpdate("User declined the launcher update.");
                    return;
                }

                await DownloadAndStartUpdaterAsync(lines[1].Trim());
            }
            catch (Exception ex)
            {
                LogUpdate("UPDATE CHECK/INSTALL FAILED: " + ex);
                m_WndRef.progressInfo.Visibility = Visibility.Visible;
                m_WndRef.progressInfo.Content = "Launcher update failed. See WoILauncher-update.log.";
                MessageBox.Show(
                    m_WndRef,
                    "The launcher update could not be completed. The launcher will remain open.\n\n" +
                    ex.Message + "\n\nDiagnostic log: " + UpdateLogPath,
                    "Launcher update failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async Task DownloadAndStartUpdaterAsync(string expectedHash)
        {
            string tempDirectory = Path.Combine(Path.GetTempPath(), "WoILauncherUpdate");
            Directory.CreateDirectory(tempDirectory);

            string newLauncherPath = Path.Combine(tempDirectory, "WoWLauncher.new.exe");
            string updaterPath = Path.Combine(tempDirectory, "WoWLauncher.Updater.exe");

            m_WndRef.progressInfo.Visibility = Visibility.Visible;
            m_WndRef.progressInfo.Content = "Downloading new launcher (1/2)...";
            string launcherDownloadUrl = AddCacheBuster(LauncherDownloadUrl);
            LogUpdate("Starting launcher EXE download: " + launcherDownloadUrl);
            await DownloadFileAsync(launcherDownloadUrl, newLauncherPath);
            LogUpdate($"Launcher EXE downloaded: {new FileInfo(newLauncherPath).Length:N0} bytes.");

            m_WndRef.progressInfo.Content = "Verifying launcher download...";
            string actualHash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(newLauncherPath))
            {
                actualHash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            }

            LogUpdate("Launcher SHA256 expected: " + expectedHash);
            LogUpdate("Launcher SHA256 received: " + actualHash);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(newLauncherPath);
                throw new InvalidDataException("The downloaded launcher failed SHA-256 verification. Check that version.txt contains the hash of the exact WoWLauncher.exe currently hosted.");
            }

            m_WndRef.progressInfo.Content = "Downloading updater helper (2/2)...";
            string updaterDownloadUrl = AddCacheBuster(UpdaterDownloadUrl);
            LogUpdate("Starting updater helper download: " + updaterDownloadUrl);
            await DownloadFileAsync(updaterDownloadUrl, updaterPath);
            LogUpdate($"Updater helper downloaded: {new FileInfo(updaterPath).Length:N0} bytes.");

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

            LogUpdate("Starting updater helper: " + updaterPath);
            Process.Start(startInfo);
            LogUpdate("Updater helper process started. Shutting down launcher.");
            Application.Current.Shutdown();
        }

        private static string AddCacheBuster(string url)
        {
            string separator = url.Contains("?", StringComparison.Ordinal) ? "&" : "?";
            return url + separator + "nocache=" + Guid.NewGuid().ToString("N");
        }

        private static async Task DownloadFileAsync(string url, string destinationPath)
        {
            using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            LogUpdate($"HTTP response for {url}: {(int)response.StatusCode} {response.ReasonPhrase}; content length: {response.Content.Headers.ContentLength?.ToString() ?? "unknown"}.");
            response.EnsureSuccessStatusCode();

            await using Stream input = await response.Content.ReadAsStreamAsync();
            await using FileStream output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await input.CopyToAsync(output);
            await output.FlushAsync();
        }

        private static void LogUpdate(string message)
        {
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
            try
            {
                File.AppendAllText(UpdateLogPath, entry);
            }
            catch (Exception logException)
            {
                Debug.WriteLine("Unable to write launcher update log: " + logException);
            }
            Debug.WriteLine(message);
        }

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