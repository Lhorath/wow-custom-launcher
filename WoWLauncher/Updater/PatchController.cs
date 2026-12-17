using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Windows;

namespace WoWLauncher.Patcher
{
    /// <summary>
    /// Downloads patch files while preserving their paths relative to the game directory.
    /// </summary>
    internal class PatchController
    {
        private readonly MainWindow m_WndRef;
        private int m_PatchIndex;
        private bool m_Patching;
        private bool m_PatchFailed;
        private List<PatchData> m_Patches;
        private readonly Stopwatch m_DownloadStopWatch;
        private WebClient? m_PatchListClient;
        private WebClient? m_PatchClient;
        private string m_CurrentPatchFilename = string.Empty;
        private string m_CurrentPatchUrl = string.Empty;

        // Patch list and files are hosted beneath this directory.
        private const string PatchBaseUri = "https://patch.worldofimmortality.com/Patch/";
        private const string PatchListUri = PatchBaseUri + "plist.txt";

        public bool IsPatching { get { return m_Patching; } }

        public PatchController(MainWindow wndRef)
        {
            m_WndRef = wndRef;
            m_DownloadStopWatch = new Stopwatch();
            m_Patches = new List<PatchData>();
            m_PatchIndex = -1;
        }

        /// <summary>
        /// Begins checking the server for patch files.
        /// plist.txt format: relative/path/to/file [optional-md5-checksum]
        /// Paths are relative to the patch server root and the game directory.
        /// </summary>
        public void CheckPatch(bool init = true)
        {
            if (init)
            {
                m_PatchFailed = false;
                m_WndRef.progressInfo.IsEnabled = false;
                m_WndRef.progressBar.Value = 0;
                m_WndRef.progressBar.Visibility = Visibility.Collapsed;
                m_WndRef.patchBarImage.Visibility = Visibility.Collapsed;
                m_WndRef.gameUpToDateText.Visibility = Visibility.Collapsed;
                m_WndRef.progressInfo.Visibility = Visibility.Visible;
                m_WndRef.progressInfo.Content = "Getting patch list...";

                Directory.CreateDirectory("Cache/L");
                string localList = "Cache/L/plist.txt";
                if (File.Exists(localList))
                    File.Delete(localList);

                m_PatchListClient?.Dispose();
                m_PatchListClient = new WebClient
                {
                    // Do not allow the local .NET cache to reuse an older manifest.
                    CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore)
                };
                m_PatchListClient.Headers[HttpRequestHeader.CacheControl] = "no-cache, no-store, max-age=0";
                m_PatchListClient.Headers[HttpRequestHeader.Pragma] = "no-cache";
                m_PatchListClient.DownloadFileCompleted += patch_DonePatchListAsync;

                try
                {
                    // A unique query string also prevents CDN/proxy caches from serving a stale plist.txt.
                    string requestUrl = PatchListUri + "?nocache=" + Guid.NewGuid().ToString("N");
                    m_PatchListClient.DownloadFileAsync(new Uri(requestUrl), localList);
                }
                catch (Exception ex)
                {
                    HandlePatchListFailure(ex);
                }
                return;
            }

            string patchListPath = "Cache/L/plist.txt";
            if (!File.Exists(patchListPath))
            {
                FinishPatch();
                return;
            }

            try
            {
                m_Patches = PreparePatchList(File.ReadLines(patchListPath));
            }
            catch (Exception ex)
            {
                m_PatchFailed = true;
                m_WndRef.progressInfo.Content = $"Invalid patch list: {ex.Message}";
                FinishPatch();
                return;
            }

            if (m_Patches.Count == 0)
            {
                FinishPatch();
                return;
            }

            Directory.CreateDirectory("Cache/L");
            m_PatchIndex = 0;
            m_WndRef.progressInfo.Content = $"0% (Patch 1/{m_Patches.Count})";
            m_Patching = true;
            DownloadPatch(m_PatchIndex);
        }

        private List<PatchData> PreparePatchList(IEnumerable<string?> lines)
        {
            List<PatchData> patches = new List<PatchData>();

            foreach (string? rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;

                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                string[] parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                string filename = parts[0].Replace('\\', '/');

                // Manifest paths may be written as /data/file, Data/file, or file.
                // Normalize these to a path relative to the patch server's /Patch/ root
                // and the game's local Data directory.
                if (filename.Contains(":") || filename.StartsWith("//", StringComparison.Ordinal))
                    throw new InvalidDataException($"Unsupported patch path: {parts[0]}");

                filename = filename.TrimStart('/');
                if (filename.StartsWith("Data/", StringComparison.OrdinalIgnoreCase))
                    filename = filename.Substring(5);

                // WoI patch files always use an uppercase .MPQ extension.
                // Normalize the manifest value so both the request URL and local
                // install path use the exact casing expected by the patch server.
                if (filename.EndsWith(".mpq", StringComparison.OrdinalIgnoreCase))
                    filename = filename.Substring(0, filename.Length - 4) + ".MPQ";

                string[] pathSegments = filename.Split('/');
                if (string.IsNullOrWhiteSpace(filename) ||
                    pathSegments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                {
                    throw new InvalidDataException($"Unsupported patch path: {parts[0]}");
                }

                string checksum = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : string.Empty;
                if (checksum.Length > 0 &&
                    (checksum.Length != 32 || !checksum.All(Uri.IsHexDigit)))
                {
                    throw new InvalidDataException($"Invalid MD5 checksum for {filename}");
                }

                patches.Add(new PatchData { Filename = filename, Checksum = checksum });
            }

            return patches;
        }

        private void patch_DonePatchListAsync(object? sender, AsyncCompletedEventArgs e)
        {
            m_PatchListClient?.Dispose();
            m_PatchListClient = null;

            if (e.Cancelled || e.Error != null)
            {
                HandlePatchListFailure(e.Error);
                return;
            }

            CheckPatch(false);
        }

        private void HandlePatchListFailure(Exception? error)
        {
            m_PatchListClient?.Dispose();
            m_PatchListClient = null;
            m_PatchFailed = true;
            m_WndRef.progressBar.Visibility = Visibility.Visible;
            m_WndRef.patchBarImage.Visibility = Visibility.Visible;
            m_WndRef.progressBar.Value = 100;
            m_WndRef.playBtn.IsEnabled = true;
            m_WndRef.progressInfo.Visibility = Visibility.Visible;
            string detail = "Unable to download patch list.";
            if (error is WebException webException)
            {
                string status = webException.Status.ToString();
                if (webException.Response is HttpWebResponse response)
                    status += $" (HTTP {(int)response.StatusCode} {response.StatusDescription})";
                detail += $" {status}. URL: {PatchListUri}";
            }
            else if (error != null)
            {
                detail += $" {error.Message} URL: {PatchListUri}";
            }
            m_WndRef.progressInfo.Content = detail;
            m_DownloadStopWatch.Reset();
        }

        private void DownloadPatch(int index)
        {
            if (index < 0 || index >= m_Patches.Count)
            {
                FinishPatch();
                return;
            }

            PatchData patch = m_Patches[index];
            string relativePatchPath = patch.Filename.Replace('/', Path.DirectorySeparatorChar);
            string localPath = Path.Combine("Data", relativePatchPath);
            string localDirectory = Path.GetDirectoryName(localPath) ?? "Data";
            Directory.CreateDirectory(localDirectory);

            // A patch with no checksum is considered installed when its file exists.
            // When the manifest supplies an MD5 checksum, verify the local file before skipping it.
            bool patchAlreadyInstalled = false;
            if (File.Exists(localPath))
            {
                if (patch.Checksum.Length == 0)
                {
                    patchAlreadyInstalled = true;
                }
                else
                {
                    using MD5 md5 = MD5.Create();
                    using FileStream stream = File.OpenRead(localPath);
                    string localHash = BitConverter.ToString(md5.ComputeHash(stream))
                        .Replace("-", "").ToLowerInvariant();

                    patchAlreadyInstalled = localHash.Equals(
                        patch.Checksum, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (patchAlreadyInstalled)
            {
                m_PatchIndex++;
                if (m_PatchIndex >= m_Patches.Count)
                    FinishPatch();
                else
                    DownloadPatch(m_PatchIndex);
                return;
            }

            // The manifest paths are installed beneath the game's Data directory and
            // hosted beneath /Patch/Data/ on the patch server.
            string patchUrl = PatchBaseUri + "Data/" + string.Join("/",
                patch.Filename.Split('/').Select(Uri.EscapeDataString));

            m_CurrentPatchFilename = patch.Filename;
            m_CurrentPatchUrl = patchUrl;

            m_WndRef.progressBar.Visibility = Visibility.Visible;
            m_WndRef.patchBarImage.Visibility = Visibility.Visible;
            m_WndRef.gameUpToDateText.Visibility = Visibility.Collapsed;
            m_WndRef.progressInfo.Content = $"Downloading {patch.Filename}...";
            m_PatchClient?.Dispose();
            m_PatchClient = new WebClient();
            m_PatchClient.DownloadProgressChanged += patch_GetPatchesAsync;
            m_PatchClient.DownloadFileCompleted += patch_DonePatchesAsync;

            File.WriteAllText("Cache/L/patching", patch.Filename);
            m_DownloadStopWatch.Restart();

            try
            {
                m_PatchClient.DownloadFileAsync(new Uri(patchUrl), localPath);
            }
            catch (Exception ex)
            {
                m_PatchFailed = true;
                m_WndRef.progressInfo.Content = FormatPatchDownloadError(ex, patch.Filename, patchUrl);
                FinishPatch();
            }
        }

        private void patch_DonePatchesAsync(object? sender, AsyncCompletedEventArgs e)
        {
            m_PatchClient?.Dispose();
            m_PatchClient = null;

            if (e.Cancelled || e.Error != null)
            {
                m_PatchFailed = true;
                m_WndRef.progressInfo.Content = e.Error == null
                    ? $"Patch download cancelled: {m_CurrentPatchFilename}\nURL: {m_CurrentPatchUrl}"
                    : FormatPatchDownloadError(e.Error, m_CurrentPatchFilename, m_CurrentPatchUrl);
                FinishPatch();
                return;
            }

            m_PatchIndex++;
            if (m_PatchIndex >= m_Patches.Count)
                FinishPatch();
            else
                DownloadPatch(m_PatchIndex);
        }

        private static string FormatPatchDownloadError(Exception error, string filename, string url)
        {
            string detail = error.Message;
            if (error is WebException webException)
            {
                string status = webException.Status.ToString();
                if (webException.Response is HttpWebResponse response)
                    status += $" (HTTP {(int)response.StatusCode} {response.StatusDescription})";
                detail = $"{status}: {webException.Message}";
            }

            return $"Patch download failed: {filename}\n{detail}\nURL: {url}";
        }

        private void FinishPatch()
        {
            m_PatchClient?.Dispose();
            m_PatchClient = null;

            m_WndRef.playBtn.IsEnabled = true;

            if (!m_PatchFailed)
            {
                m_WndRef.progressInfo.Visibility = Visibility.Hidden;
                m_WndRef.progressBar.Visibility = Visibility.Collapsed;
                m_WndRef.patchBarImage.Visibility = Visibility.Collapsed;
                m_WndRef.gameUpToDateText.Visibility = Visibility.Visible;
            }
            else
            {
                // Keep the failure message visible instead of displaying a false success state.
                m_WndRef.progressInfo.Visibility = Visibility.Visible;
                m_WndRef.gameUpToDateText.Visibility = Visibility.Collapsed;
            }

            m_Patching = false;
            m_PatchIndex = -1;
            m_Patches.Clear();
            m_DownloadStopWatch.Reset();

            if (File.Exists("Cache/L/patching"))
                File.Delete("Cache/L/patching");
            if (File.Exists("Cache/L/plist.txt"))
                File.Delete("Cache/L/plist.txt");
        }

        private void patch_GetPatchesAsync(object? sender, DownloadProgressChangedEventArgs e)
        {
            double seconds = Math.Max(m_DownloadStopWatch.Elapsed.TotalSeconds, 0.1);
            m_WndRef.progressInfo.Content =
                $"{e.ProgressPercentage}% (Patch {m_PatchIndex + 1}/{m_Patches.Count}, downloaded " +
                $"{e.BytesReceived / 1024f / 1024f:0.0}/{e.TotalBytesToReceive / 1024f / 1024f:0.0} MB at " +
                $"{(e.BytesReceived / 1024f / 1024f / seconds):0.0} MB/s)";
            m_WndRef.progressBar.Value = e.ProgressPercentage;
        }

        private struct PatchData
        {
            public string Filename;
            public string Checksum;
        }
    }
}
