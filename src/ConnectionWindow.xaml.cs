using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shell;
using System.Windows.Threading;
using QRCoder;
using RemoteControl;
using Forms = System.Windows.Forms;

namespace LanPen
{
    /// <summary>連線視窗：「學生連線」與「教師區域遠端操作」兩個分頁。</summary>
    public partial class ConnectionWindow : Window
    {
        readonly ClassroomServer server;
        readonly RemoteHost remote;

        internal ConnectionWindow(ClassroomServer server, RemoteHost remote, Window owner, bool remoteTab)
        {
            InitializeComponent();
            this.server = server;
            this.remote = remote;
            Icon = Logo.Source = App.IconImage;
            if (owner.IsVisible)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else Topmost = true;   // 主面板暫時隱藏（例如框選中）

            // 依介面比例縮放，但整個視窗不超出螢幕
            var wa = SystemParameters.WorkArea;
            double s = Math.Min(Ui.Scale, Math.Min(wa.Width * 0.94 / Width, wa.Height * 0.94 / Height));
            Root.LayoutTransform = new ScaleTransform(s, s);
            Width *= s;
            Height *= s;
            WindowChrome.GetWindowChrome(this).CaptionHeight *= s;

            InitStudent();
            InitRemote();
            if (remoteTab) ShowRemoteTab();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            int round = 2;   // Windows 11 圓角視窗
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
        }

        public void ShowRemoteTab()
        {
            Tabs.SelectedItem = RemoteTab;
            Activate();
        }

        static ImageSource MakeQr(string url)
        {
            using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
            using var stream = new MemoryStream(new PngByteQRCode(data).GetGraphic(10, new byte[] { 0x0A, 0x23, 0x40 },
                new byte[] { 255, 255, 255 }, drawQuietZones: false));
            return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        static string CopyText(string text)
        {
            try
            {
                Forms.Clipboard.SetDataObject(text, true, 5, 100);
                return "網址已複製。";
            }
            catch (ExternalException) { return "剪貼簿被其他程式占用,請再試一次。"; }
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Win32Exception) { }   // 沒有可用的預設瀏覽器
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();

        void Link_RequestNavigate(object sender, RequestNavigateEventArgs e) => OpenUrl(e.Uri.AbsoluteUri);

        // ---------- 學生連線 ----------
        void InitStudent()
        {
            if (server.Running)
            {
                foreach (var u in server.Urls()) StudentUrls.Items.Add(u);
                StudentUrls.SelectedIndex = 0;
                if (StudentUrls.Items.Count < 2) StudentNic.Visibility = Visibility.Collapsed;
            }
            else
            {
                StudentUrl.Text = "伺服器未啟動";
                StudentNic.Visibility = Visibility.Collapsed;
                StudentButtons.IsEnabled = false;
            }
            UpdateCount();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, __) => UpdateCount();
            timer.Start();
            Closed += (_, __) => timer.Stop();
        }

        void UpdateCount()
        {
            int n = server.Running ? server.OnlineCount() : 0;
            StudentCount.Text = server.Running ? $"已連線 {n} 位學生" : "學生無法連線";
            StudentDot.Fill = new SolidColorBrush(C.Col(n > 0 ? "#3FE0C8" : "#8AA3AD"));
        }

        void StudentUrls_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var url = (string)StudentUrls.SelectedItem;
            StudentUrl.Text = url.TrimEnd('/');
            StudentQr.Source = MakeQr(url);
            StudentMessage.Text = "";
        }

        void StudentCopy_Click(object sender, RoutedEventArgs e) =>
            StudentMessage.Text = CopyText((string)StudentUrls.SelectedItem);

        void StudentOpen_Click(object sender, RoutedEventArgs e) => OpenUrl((string)StudentUrls.SelectedItem);

        // ---------- 教師區域遠端操作 ----------
        void InitRemote()
        {
            Port.Text = remote.Port.ToString();
            PreventSleep.IsChecked = remote.PreventSleep;
            Halo.BeginAnimation(OpacityProperty, new DoubleAnimation(.45, .1, TimeSpan.FromSeconds(1.4))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            });
            remote.Changed += RefreshRemote;
            Closed += (_, __) =>
            {
                remote.Changed -= RefreshRemote;
                remote.OnWindowClosed();
            };
            Password.Loaded += (_, __) => { if (!remote.HasPassword) Password.Focus(); };
            RefreshRemote();
        }

        void RefreshRemote()
        {
            Status.Text = remote.Status;
            Dot.Fill = new SolidColorBrush(remote.StatusColor);
            Message.Text = remote.Message;
            Toggle.Content = remote.Running ? "停止服務" : "啟動服務";
            Toggle.IsEnabled = !remote.Busy;
            Disconnect.IsEnabled = remote.HasClient;
            Port.IsEnabled = !remote.Running;
            CopyUrl.IsEnabled = Urls.IsEnabled = remote.Running;
            PasswordLabel.Text = remote.HasPassword ? "連線密碼(已設定,輸入新密碼可更換)" : "連線密碼(第一次使用請先設定)";

            if (!remote.Running) Urls.Items.Clear();
            else if (Urls.Items.Count == 0)
            {
                foreach (var address in WebServer.GetLanAddresses()) Urls.Items.Add($"https://{address}:{remote.Port}");
                Urls.SelectedIndex = 0;
            }
        }

        void Urls_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var url = Urls.SelectedItem as string;
            QrHint.Visibility = url == null ? Visibility.Visible : Visibility.Collapsed;
            Qr.Source = url == null ? null : MakeQr(url);
        }

        void CopyUrl_Click(object sender, RoutedEventArgs e)
        {
            if (Urls.SelectedItem is string url) remote.Say(CopyText(url));
        }

        bool TryReadPort(out int port)
        {
            bool valid = int.TryParse(Port.Text, out port) && port is >= 1024 and <= 65535;
            if (!valid) remote.Say("連接埠必須是 1024 到 65535 的數字。");
            return valid;
        }

        async void Toggle_Click(object sender, RoutedEventArgs e)
        {
            if (remote.Running) await remote.StopAsync();
            else if (TryReadPort(out int port))
            {
                await remote.StartAsync(port);
                if (!remote.HasPassword) Password.Focus();
            }
        }

        async void Disconnect_Click(object sender, RoutedEventArgs e) => await remote.DisconnectAsync();

        async void SetPassword_Click(object sender, RoutedEventArgs e) => await SavePassword();

        async void Password_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) await SavePassword();
        }

        async System.Threading.Tasks.Task SavePassword()
        {
            if (!TryReadPort(out int port)) return;
            var password = Password.Password;
            Password.Clear();
            await remote.SavePasswordAsync(password, port);
        }

        async void Firewall_Click(object sender, RoutedEventArgs e)
        {
            if (TryReadPort(out int port)) await remote.AllowFirewallAsync(port);
        }

        void PreventSleep_Click(object sender, RoutedEventArgs e) => remote.SetPreventSleep(PreventSleep.IsChecked == true);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
