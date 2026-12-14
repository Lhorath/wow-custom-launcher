using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WoWLauncher.Updater
{
    /// <summary>
    /// Monitors the authentication server and both game realms independently.
    /// </summary>
    internal class ServerCheck
    {
        private const string ServerHost = "logon.worldofimmortality.com";
        private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(5);

        private readonly MainWindow m_WndRef;
        private readonly DispatcherTimer m_Timer;
        private bool m_IsChecking;

        public ServerCheck(MainWindow wndRef)
        {
            m_WndRef = wndRef;

            SetStatus(m_WndRef.authStatusIcon, m_WndRef.authStatusText, null);
            SetStatus(m_WndRef.immortalityStatusIcon, m_WndRef.immortalityStatusText, null);
            SetStatus(m_WndRef.furyStatusIcon, m_WndRef.furyStatusText, null);

            m_Timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(60)
            };
            m_Timer.Tick += CheckServerStatus;
            m_Timer.Start();

            CheckServerStatus(null, EventArgs.Empty);
        }

        private async void CheckServerStatus(object? sender, EventArgs? e)
        {
            if (m_IsChecking)
                return;

            m_IsChecking = true;

            try
            {
                Task<bool> authCheck = IsPortOpenAsync(3724);
                Task<bool> immortalityCheck = IsPortOpenAsync(7002);
                Task<bool> furyCheck = IsPortOpenAsync(8085);

                await Task.WhenAll(authCheck, immortalityCheck, furyCheck);

                SetStatus(m_WndRef.authStatusIcon, m_WndRef.authStatusText, authCheck.Result);
                SetStatus(m_WndRef.immortalityStatusIcon, m_WndRef.immortalityStatusText, immortalityCheck.Result);
                SetStatus(m_WndRef.furyStatusIcon, m_WndRef.furyStatusText, furyCheck.Result);
            }
            finally
            {
                m_IsChecking = false;
            }
        }

        private static async Task<bool> IsPortOpenAsync(int port)
        {
            try
            {
                using TcpClient client = new TcpClient();
                using CancellationTokenSource timeout = new CancellationTokenSource(ConnectionTimeout);
                await client.ConnectAsync(ServerHost, port, timeout.Token);
                return client.Connected;
            }
            catch
            {
                return false;
            }
        }

        private static void SetStatus(Image icon, TextBlock text, bool? isOnline)
        {
            string indicator = isOnline switch
            {
                true => "Indicator-Green.png",
                false => "Indicator-Red.png",
                _ => "Indicator-Yellow.png"
            };

            icon.Source = new BitmapImage(new Uri(
                $"/WoWLauncher;component/images/{indicator}",
                UriKind.Relative));

            text.Text = isOnline switch
            {
                true => "Online",
                false => "Offline",
                _ => "Checking..."
            };
        }
    }
}