#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace RemoteControl;

/// <summary>教師區域遠端操作的服務與系統匣圖示。整個程式共用一份,關閉連線視窗後仍繼續執行。</summary>
sealed class RemoteHost
{
    const string AppTitle = "區網遠端操作";
    static readonly Color StoppedColor = Color.FromRgb(0x8A, 0xA3, 0xAD);
    static readonly Color WaitingColor = Color.FromRgb(0x3F, 0xE0, 0xC8);
    static readonly Color ConnectedColor = Color.FromRgb(0xFF, 0x8A, 0x5C);

    readonly Settings _settings = LoadSettings();
    readonly WebServer _server;
    readonly int _studentPort;
    readonly Forms.NotifyIcon _tray = new();
    readonly Forms.ToolStripMenuItem _trayDisconnect = new("中斷連線") { Enabled = false };
    readonly Dictionary<Color, Gdi.Icon> _trayIcons = new[] { StoppedColor, WaitingColor, ConnectedColor }
        .ToDictionary(color => color, DrawTrayIcon);
    bool _trayTipShown;

    /// <summary>主螢幕正在繪圖或框選;網頁的輕點會立即點擊,並停用長按右鍵。</summary>
    public volatile bool Drawing;
    public bool Running { get; private set; }
    public bool Busy { get; private set; }
    public bool HasClient { get; private set; }
    public string Status { get; private set; } = "";
    public Color StatusColor { get; private set; }
    public string Message { get; private set; } = "";
    public int Port => _settings.Port;
    public bool HasPassword => _settings.PasswordHash != null;
    public bool PreventSleep => _settings.PreventSleep;

    /// <summary>任何狀態或訊息改變時觸發(介面執行緒)。</summary>
    public event Action? Changed;

    /// <param name="studentPort">學生連線伺服器的起始連接埠,設定防火牆時要一併保留</param>
    public RemoteHost(Dispatcher ui, int studentPort, Action showWindow, Action exit)
    {
        _studentPort = studentPort;
        // 剪貼簿只能在介面執行緒存取
        _server = new WebServer(_settings,
            () => ui.Invoke(() => Forms.Clipboard.GetText()),
            text => ui.Invoke(() => Forms.Clipboard.SetDataObject(text, true, 5, 100)),
            () => Drawing);
        _server.ClientChanged += ip => ui.BeginInvoke(() => ShowClient(ip));

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("顯示視窗", null, (_, _) => showWindow());
        menu.Items.Add(_trayDisconnect);
        menu.Items.Add("結束程式", null, (_, _) => exit());
        _trayDisconnect.Click += async (_, _) => await DisconnectAsync();
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => showWindow();
        ShowStatus("服務未啟動", StoppedColor);
        _tray.Visible = true;
    }

    /// <summary>設定檔毀損或讀不到時改用預設值,不影響畫筆功能啟動。</summary>
    static Settings LoadSettings()
    {
        try { return Settings.Load(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new Settings(); }
    }

    // ---------- 服務 ----------

    public async Task StartAsync(int port)
    {
        if (Busy || Running) return;
        if (!HasPassword)
        {
            Say("請先設定密碼。");
            return;
        }
        Busy = true;
        Say("");
        try
        {
            _settings.Port = port;
            _settings.Save();
            await Task.Run(_server.StartAsync);
            Running = true;
            ShowClient(null);
        }
        catch (Exception e)
        {
            Message = "無法啟動服務,連接埠可能已被占用。" + e.Message;
        }
        Busy = false;
        UpdateSleep();
        Changed?.Invoke();
    }

    public async Task StopAsync()
    {
        if (Busy || !Running) return;
        Busy = true;
        Changed?.Invoke();
        try { await Task.Run(_server.StopAsync); }
        finally
        {
            Busy = Running = HasClient = _trayDisconnect.Enabled = false;
            ShowStatus("服務未啟動", StoppedColor);
            UpdateSleep();
        }
    }

    public Task DisconnectAsync() => _server.DisconnectAsync();

    public async Task SavePasswordAsync(string password, int port)
    {
        if (password.Length == 0)
        {
            Say("請輸入密碼。");
            return;
        }
        _settings.SetPassword(password);
        _settings.Save();
        await _server.DisconnectAsync(); // 舊密碼的登入全部失效
        if (!Running) await StartAsync(port);
        if (Running) Say("密碼已儲存。"); else Changed?.Invoke();
    }

    public void SetPreventSleep(bool value)
    {
        _settings.PreventSleep = value;
        _settings.Save();
        UpdateSleep();
    }

    void UpdateSleep()
    {
        const uint continuous = 0x80000000, systemRequired = 0x00000001;
        SetThreadExecutionState(Running && _settings.PreventSleep ? continuous | systemRequired : continuous);
    }

    /// <summary>加入只允許區域子網路連入的防火牆規則,需要系統管理員同意。</summary>
    public async Task AllowFirewallAsync(int port)
    {
        // 先刪除 Windows 詢問視窗按「取消」時留下的封鎖規則,否則允許規則無效。
        // 這也會刪掉學生連線原有的允許規則,所以要一併加回(學生伺服器會從起始連接埠往後找 20 個)。
        string command =
            $"netsh advfirewall firewall delete rule name=all program=\"{Environment.ProcessPath}\" & " +
            "netsh advfirewall firewall delete rule name=LanRemoteControl & " +
            "netsh advfirewall firewall add rule name=ScreenPenLan dir=in action=allow protocol=TCP " +
            $"localport={_studentPort}-{_studentPort + 19} program=\"{Environment.ProcessPath}\" && " +
            "netsh advfirewall firewall add rule name=LanRemoteControl dir=in action=allow protocol=TCP " +
            $"localport={port} remoteip=localsubnet";
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/s /c \"{command}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            })!;
            await process.WaitForExitAsync();
            Say(process.ExitCode == 0 ? "防火牆已允許區網連線。" : "防火牆設定失敗。");
        }
        catch (Win32Exception) { } // 使用者在 UAC 視窗按了「否」
    }

    // ---------- 狀態 ----------

    public void Say(string message)
    {
        Message = message;
        Changed?.Invoke();
    }

    void ShowClient(string? ip)
    {
        if (!Running) return;
        HasClient = _trayDisconnect.Enabled = ip != null;
        if (ip == null)
        {
            ShowStatus("等待連線", WaitingColor);
            return;
        }
        ShowStatus("連線中 " + ip, ConnectedColor);
        _tray.ShowBalloonTip(3000, AppTitle, ip + " 已連線,正在操作這台電腦", Forms.ToolTipIcon.Info);
    }

    void ShowStatus(string text, Color color)
    {
        (Status, StatusColor) = (text, color);
        _tray.Text = AppTitle + " - " + text;
        _tray.Icon = _trayIcons[color];
        Changed?.Invoke();
    }

    /// <summary>連線視窗關閉時,第一次提醒服務仍在執行。</summary>
    public void OnWindowClosed()
    {
        if (!Running || _trayTipShown) return;
        _tray.ShowBalloonTip(3000, AppTitle, "遠端操作服務仍在執行,可從這裡再次開啟或結束。", Forms.ToolTipIcon.Info);
        _trayTipShown = true;
    }

    public void DisposeTray() => _tray.Dispose();

    /// <summary>程式圖示右下角加上代表狀態的色點。</summary>
    static Gdi.Icon DrawTrayIcon(Color color)
    {
        using var source = typeof(RemoteHost).Assembly.GetManifestResourceStream("icon.png")!;
        using var logo = new Gdi.Bitmap(source);
        using var bitmap = new Gdi.Bitmap(32, 32);
        using (var g = Gdi.Graphics.FromImage(bitmap))
        using (var brush = new Gdi.SolidBrush(Gdi.Color.FromArgb(color.R, color.G, color.B)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo, 0, 0, 32, 32);
            g.FillEllipse(Gdi.Brushes.White, 17, 17, 15, 15);
            g.FillEllipse(brush, 19, 19, 11, 11);
        }
        return Gdi.Icon.FromHandle(bitmap.GetHicon());
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
