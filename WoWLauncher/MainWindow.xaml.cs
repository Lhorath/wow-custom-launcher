using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WoWLauncher.Patcher;
using WoWLauncher.Updater;

namespace WoWLauncher
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const string NewsFeedUrl = "https://worldofimmortality.com/launcher/news.json";
        private const string EventsFeedUrl = "https://worldofimmortality.com/launcher/events.json";
        private static readonly HttpClient FeedHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
        private static readonly JsonSerializerOptions FeedJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private sealed class LauncherFeedResponse
        {
            [JsonPropertyName("news")]
            public List<LauncherFeedItem>? News { get; set; }

            [JsonPropertyName("events")]
            public List<LauncherFeedItem>? Events { get; set; }
        }

        private sealed class LauncherFeedItem
        {
            [JsonPropertyName("title")]
            public string? Title { get; set; }

            [JsonPropertyName("description")]
            public string? Description { get; set; }

            [JsonPropertyName("link")]
            public string? Link { get; set; }
        }

        // update controllers
        private PatchController m_Patcher;
        private UpdateController m_Updater;
        private ServerCheck m_ServerCheck;

        public MainWindow()
        {
            InitializeComponent();
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            playBtn.IsEnabled = false; // Disable during checks

            // Load News and Events independently so either feed can fail without affecting the other.
            _ = LoadFeedAsync("news", NewsFeedUrl, newsItemsPanel);
            _ = LoadFeedAsync("events", EventsFeedUrl, eventsItemsPanel);

            m_Updater = new UpdateController(this);
            m_Patcher = new PatchController(this);
            m_ServerCheck = new ServerCheck(this);

            // Check launcher update
            _ = m_Updater.CheckForUpdatesAsync();
            // Update server address without blocking the UI thread.
            _ = m_Updater.RetrieveRealmIPAsync();

#if !DEBUG
            // While debugging, we don't need to check this...
            // But end-users should have the launcher next to this.
            if (!File.Exists("Wow.exe"))
            {
                if (MessageBox.Show(this, "Cannot locate Wow.exe, please make sure it is next to the launcher's executable.", "Error", MessageBoxButton.OK, MessageBoxImage.Error) == MessageBoxResult.OK)
                    Application.Current.Shutdown();
            }

            // While debugging, we don't necessarily need this folder.
            if (!Directory.Exists("Data"))
                Directory.CreateDirectory("Data");
#endif
            // Begin checking for game updates
            m_Patcher.CheckPatch();
        }

        // Fetch one remote feed and fall back to its own local cache if the request fails.
        private async Task LoadFeedAsync(string feedName, string feedUrl, System.Windows.Controls.StackPanel target)
        {
            string cacheDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorldOfImmortality", "Launcher");
            string cachePath = Path.Combine(cacheDirectory, feedName + ".json");
            List<LauncherFeedItem>? items = null;

            try
            {
                string json = await FeedHttpClient.GetStringAsync(feedUrl);
                LauncherFeedResponse? response = JsonSerializer.Deserialize<LauncherFeedResponse>(json, FeedJsonOptions);
                List<LauncherFeedItem>? downloadedItems = feedName == "news" ? response?.News : response?.Events;

                if (downloadedItems == null)
                    throw new InvalidDataException($"The {feedName} feed did not contain the expected array.");

                items = downloadedItems;

                // Caching is best-effort; a cache write failure must not discard fresh feed data.
                try
                {
                    Directory.CreateDirectory(cacheDirectory);
                    await File.WriteAllTextAsync(cachePath, json);
                }
                catch
                {
                    // The remote feed is still usable for this session.
                }
            }
            catch
            {
                // A failed request or invalid response must not prevent launcher startup.
                try
                {
                    if (File.Exists(cachePath))
                    {
                        string cachedJson = await File.ReadAllTextAsync(cachePath);
                        LauncherFeedResponse? cachedResponse = JsonSerializer.Deserialize<LauncherFeedResponse>(cachedJson, FeedJsonOptions);
                        items = feedName == "news" ? cachedResponse?.News : cachedResponse?.Events;
                    }
                }
                catch
                {
                    items = null;
                }
            }

            Dispatcher.Invoke(() => PopulateFeed(target, items, feedName));
        }

        // Render each announcement as one compact line: Title: Description ........ Read More.
        private void PopulateFeed(System.Windows.Controls.StackPanel target, List<LauncherFeedItem>? items, string feedName)
        {
            target.Children.Clear();

            if (items == null)
            {
                target.Children.Add(CreateFeedStatusLine("Announcements are temporarily unavailable."));
                return;
            }

            List<LauncherFeedItem> visibleItems = items
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Title))
                .Take(3)
                .ToList();

            if (visibleItems.Count == 0)
            {
                target.Children.Add(CreateFeedStatusLine("No current " + (feedName == "news" ? "news" : "events") + "."));
                return;
            }

            foreach (LauncherFeedItem item in visibleItems)
            {
                var row = new System.Windows.Controls.Grid
                {
                    Height = 14,
                    ClipToBounds = true
                };
                row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star)
                });
                row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition
                {
                    Width = GridLength.Auto
                });

                var content = new System.Windows.Controls.TextBlock
                {
                    Foreground = new System.Windows.Media.SolidColorBrush(
                        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFE5EDF5")),
                    FontFamily = new System.Windows.Media.FontFamily("Californian FB"),
                    FontSize = 11,
                    TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
                    TextWrapping = System.Windows.TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Center
                };
                content.Inlines.Add(new System.Windows.Documents.Run(item.Title!.Trim() + ": ")
                {
                    FontWeight = FontWeights.Bold,
                    Foreground = new System.Windows.Media.SolidColorBrush(
                        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFE2C16F"))
                });
                if (!string.IsNullOrWhiteSpace(item.Description))
                {
                    content.Inlines.Add(new System.Windows.Documents.Run(item.Description.Trim())
                    {
                        Foreground = new System.Windows.Media.SolidColorBrush(
                            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFB9C9D8"))
                    });
                }
                System.Windows.Controls.Grid.SetColumn(content, 0);
                row.Children.Add(content);

                if (Uri.TryCreate(item.Link, UriKind.Absolute, out Uri? linkUri) &&
                    (linkUri.Scheme == Uri.UriSchemeHttp || linkUri.Scheme == Uri.UriSchemeHttps))
                {
                    var readMore = new System.Windows.Controls.TextBlock
                    {
                        FontFamily = new System.Windows.Media.FontFamily("Californian FB"),
                        FontSize = 11,
                        TextAlignment = TextAlignment.Right,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = System.Windows.TextWrapping.NoWrap
                    };
                    var hyperlink = new System.Windows.Documents.Hyperlink(
                        new System.Windows.Documents.Run("Read More"))
                    {
                        NavigateUri = linkUri,
                        Foreground = new System.Windows.Media.SolidColorBrush(
                            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFE2C16F")),
                        TextDecorations = null
                    };
                    hyperlink.RequestNavigate += Hyperlink_RequestNavigate;
                    readMore.Inlines.Add(hyperlink);
                    System.Windows.Controls.Grid.SetColumn(readMore, 1);
                    row.Children.Add(readMore);
                }

                target.Children.Add(row);
            }
        }

        private System.Windows.Controls.TextBlock CreateFeedStatusLine(string message)
        {
            return new System.Windows.Controls.TextBlock
            {
                Text = message,
                Height = 14,
                Foreground = System.Windows.Media.Brushes.LightGray,
                FontFamily = new System.Windows.Media.FontFamily("Californian FB"),
                FontSize = 11,
                TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
                TextWrapping = System.Windows.TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        // Drag window around holding mouse button
        private void Window_MouseDown(object? sender, MouseButtonEventArgs? e)
        {
            if (e?.ChangedButton == MouseButton.Left)
                DragMove();
        }

        // Quit application
        private void Close_Click(object? sender, RoutedEventArgs? e)
        {
            // Check if patch in progress and ask to continue
            if (!m_Patcher.IsPatching || (m_Patcher.IsPatching && MessageBox.Show(this, "Patch in progress. Are you sure you want to quit?", "Patching", MessageBoxButton.YesNo) == MessageBoxResult.Yes))
                Application.Current.Shutdown();
        }

        // Minimize the launcher window.
        private void Minimize_Click(object? sender, RoutedEventArgs? e)
        {
            WindowState = WindowState.Minimized;
        }

        // Allow URL clicking inside the rich text block
        private void Hyperlink_RequestNavigate(object? sender, System.Windows.Navigation.RequestNavigateEventArgs? e)
        {
            Process.Start(new ProcessStartInfo(e?.Uri.ToString() ?? "")
            {
                UseShellExecute = true
            });
        }

        // Launch the game after clearing its local Cache directory.
        private void playBtn_Click(object? sender, RoutedEventArgs? e)
        {
            if (m_Patcher.IsPatching)
                return;

            string gameDirectory = AppContext.BaseDirectory;
            string gameExecutable = Path.Combine(gameDirectory, "Wow.exe");
            string cacheDirectory = Path.Combine(gameDirectory, "Cache");

            if (!File.Exists(gameExecutable))
            {
                MessageBox.Show(this,
                    "Cannot locate Wow.exe. Please make sure it is next to the launcher's executable.",
                    "Game Not Found", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                // Remove only the game's Cache folder; the game recreates it as needed.
                if (Directory.Exists(cacheDirectory))
                    Directory.Delete(cacheDirectory, recursive: true);

                Process.Start(new ProcessStartInfo(gameExecutable)
                {
                    UseShellExecute = true,
                    WorkingDirectory = gameDirectory
                });

                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "The game could not be launched because its Cache folder could not be cleared, or the game could not be started.\n\n" +
                    ex.Message,
                    "Unable to Launch Game", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Delete only the explicitly designated non-Blizzard WoI patch filenames.
        private void DeleteNonBlizzardPatches_Click(object? sender, RoutedEventArgs? e)
        {
            if (m_Patcher.IsPatching)
            {
                MessageBox.Show(this,
                    "Patch files cannot be removed while a game update is in progress.",
                    "Patching In Progress", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string gameDirectory = AppContext.BaseDirectory;
            List<string> targetFiles = new List<string>();

            // Root Data patches: patch-4.MPQ through patch-9.MPQ and patch-a.MPQ through patch-z.MPQ.
            // enUS patches: patch-enUS-4.MPQ through patch-enUS-9.MPQ and patch-enUS-a.MPQ through patch-enUS-z.MPQ.
            const string patchSuffixes = "456789abcdefghijklmnopqrstuvwxyz";
            foreach (char suffix in patchSuffixes)
            {
                targetFiles.Add(Path.Combine(gameDirectory, "Data", $"patch-{suffix}.MPQ"));
                targetFiles.Add(Path.Combine(gameDirectory, "Data", "enUS", $"patch-enUS-{suffix}.MPQ"));
            }

            List<string> existingFiles = new List<string>();
            foreach (string file in targetFiles)
            {
                if (File.Exists(file))
                    existingFiles.Add(file);
            }

            if (existingFiles.Count == 0)
            {
                MessageBox.Show(this,
                    "No matching non-Blizzard patch files were found.",
                    "Nothing to Delete", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult confirmation = MessageBox.Show(this,
                $"Are you sure you want to delete {existingFiles.Count} non-Blizzard patch file(s)?\n\n" +
                "This removes only patch-4.MPQ through patch-9.MPQ and patch-a.MPQ through patch-z.MPQ, " +
                "plus their matching patch-enUS files. Blizzard patches and all other files will be left untouched.",
                "Delete Non Blizzard Patches", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirmation != MessageBoxResult.Yes)
                return;

            int deletedCount = 0;
            List<string> failedFiles = new List<string>();
            foreach (string file in existingFiles)
            {
                try
                {
                    File.Delete(file);
                    deletedCount++;
                }
                catch (Exception ex)
                {
                    failedFiles.Add($"{file}: {ex.Message}");
                }
            }

            string resultMessage = $"Deleted {deletedCount} of {existingFiles.Count} matching patch file(s).";
            if (failedFiles.Count > 0)
            {
                resultMessage += "\n\nThe following files could not be deleted:\n" +
                    string.Join("\n", failedFiles);
            }

            MessageBox.Show(this, resultMessage,
                failedFiles.Count == 0 ? "Patch Cleanup Complete" : "Patch Cleanup Incomplete",
                MessageBoxButton.OK,
                failedFiles.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        // Open the WoI community Discord in the user's default browser.
        private void DiscordButton_Click(object? sender, RoutedEventArgs? e)
        {
            Process.Start(new ProcessStartInfo("https://discord.gg/G3rKQfQ")
            {
                UseShellExecute = true
            });
        }

        // Open the WoI voting page in the user's default browser.
        private void VoteButton_Click(object? sender, RoutedEventArgs? e)
        {
            Process.Start(new ProcessStartInfo("https://worldofimmortality.com/vote")
            {
                UseShellExecute = true
            });
        }

        private void RichTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {

        }
    }
}
