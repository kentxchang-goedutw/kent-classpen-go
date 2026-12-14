using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace LanPen
{
    /// <summary>圓形顏色按鈕</summary>
    public class SwatchButton : ToggleButton
    {
        public readonly string Hex;

        public SwatchButton(string hex, double size, double ring)
        {
            Hex = hex;
            Template = (ControlTemplate)Application.Current.Resources["PlainToggle"];
            Width = Height = size;
            Cursor = Cursors.Hand;
            Focusable = false;
            var g = new Grid();
            var outer = new Ellipse
            {
                Stroke = C.B(C.INK), StrokeThickness = ring, Margin = new Thickness(1.5), Visibility = Visibility.Hidden,
            };
            var col = C.Col(hex);
            bool light = Math.Max(col.R, Math.Max(col.G, col.B)) / 255.0 > 0.94 && Math.Min(col.R, Math.Min(col.G, col.B)) / 255.0 > 0.94;
            var inner = new Ellipse
            {
                Fill = C.B(hex), Margin = new Thickness(1.5 + ring * 2),
                Stroke = light ? C.B("#D1D1D1") : null, StrokeThickness = 1,
            };
            g.Children.Add(outer);
            g.Children.Add(inner);
            Content = g;
            Checked += (_, __) => outer.Visibility = Visibility.Visible;
            Unchecked += (_, __) => outer.Visibility = Visibility.Hidden;
        }
    }

    /// <summary>主控面板：精簡的浮動工具列。預設直式；拖到螢幕上下邊緣自動轉成橫式，左右邊緣轉成直式並貼齊。
    /// 不常用的功能收在「展開面板」裡，點了才出現。</summary>
    public class ControlPanel : Window
    {
        const double BTN = 60;        // 按鈕邊長（介面單位；1080p 約 45 px）
        const double GAP = 4;
        static readonly double[] ZOOMS = { 0.8, 0.9, 1.0, 1.1, 1.25, 1.4, 1.6 };
        static readonly (string key, string icon, string name)[] SHAPES =
        {
            ("line", "／", "直線"), ("rect", "■", "方塊"), ("solid_circle", "●", "實心圓"), ("hollow_circle", "○", "空心圓"),
        };
        static readonly (string key, string icon, string name)[] BOARDS =
        {
            (null, "🖼", "截圖畫面"), ("white", "⬜", "白板"), ("black", "⬛", "黑板"),
            ("grid", "▦", "方格"), ("english", "Aa", "英語格"), ("staff", "♫", "五線譜"),
        };

        public readonly ClassroomServer Server;
        internal readonly RemoteControl.RemoteHost Remote;   // 教師區域遠端操作
        ConnectionWindow connection;
        public readonly PresetStore Presets;
        public string LivePresetId;
        PresetLibraryDialog library;
        Action afterRegion;   // 框選結束後要執行的動作（例如回到題庫）

        readonly Overlay overlay;
        DashboardWindow dashboard;
        int screenIndex;
        bool drawing, quickMode, collapsed;
        double zoom, k;
        WF.Screen scaleScreen;

        // 工具列方向與貼齊的邊（null = 沒有貼邊，自由浮動）
        bool vertical = true;
        string dock = "right";

        readonly ScaleTransform st = new(1, 1);
        StackPanel bar;
        WrapPanel startItems, drawItems;   // 放不下時自動折成兩欄（兩列）
        Border handle;
        TextBlock shapeIcon, shapeLabel;
        Border penColorBar;
        readonly List<(Border badge, TextBlock text)> connBadges = new();   // 「連線」按鈕角落的在線人數
        ButtonBase btnStart, btnStop;
        ToggleButton penBtn, eraserBtn, shapeBtn, boardBtn;
        readonly List<SwatchButton> penSwatches = new();
        readonly List<ToggleButton> sizeButtons = new(), shapeButtons = new(), screenButtons = new(), boardButtons = new();
        Popup penFly, shapeFly, boardFly;
        Popup lastClosedFly;
        DispatcherTimer idle;   // 閒置自動收合
        DateTime lastClosedAt;

        string curColor = Consts.PEN_COLORS[0].hex;
        int curSize = 6;
        string lastShape = "line";

        public ControlPanel()
        {
            Title = Consts.APP_TITLE;
            Icon = App.IconImage;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -10000;   // 先放在畫面外，載入後再貼齊右側中間
            Top = -10000;
            FontFamily = Ui.Font;
            Foreground = C.B(C.INK);
            UseLayoutRounding = true;
            Stylus.SetIsPressAndHoldEnabled(this, false);
            zoom = Settings.GetDouble("ui_zoom", 1.0);

            Server = new ClassroomServer(Dispatcher);
            int port = Settings.GetInt("port", Consts.DEFAULT_PORT);
            var (ok, info) = Server.Start(port);
            if (!ok) Msg.Error(null, "伺服器啟動失敗", "無法建立區網伺服器：\n" + info);
            Remote = new RemoteControl.RemoteHost(Dispatcher, port, () => ShowConnection(true), Close);

            Presets = new PresetStore(System.IO.Path.Combine(Consts.AppDir, "題庫"));
            overlay = new Overlay(this);
            overlay.IsVisibleChanged += (_, __) => Remote.Drawing = overlay.IsVisible && CurrentScreen().Primary;
            overlay.SetColor(curColor);
            overlay.SetThickness(curSize);
            scaleScreen = WF.Screen.PrimaryScreen;
            BuildUi();
            ApplyScale(scaleScreen, true);
            Loaded += (_, __) => DockAt(WF.Screen.PrimaryScreen, "right");
            Loaded += async (_, __) => { if (Remote.HasPassword) await Remote.StartAsync(Remote.Port); };

            // 工具列閒置 5 秒（沒有點它）就自動收合；繪圖中不收，滑鼠停在工具列上或選單開著時先不收
            idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            idle.Tick += (_, __) =>
            {
                if (drawing) return;
                if (Native.PhysBounds(this).Contains(WF.Cursor.Position)) return;
                if (new[] { penFly, shapeFly, boardFly }.Any(p => p.IsOpen)) return;
                if (!collapsed) SetCollapsed(true);
            };
            PreviewMouseDown += (_, __) => RestartIdle();
            ContentRendered += (_, __) => idle.Start();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, __) => UpdateStatus();
            timer.Start();
            Closing += async (_, e) =>
            {
                if (Remote.Running)
                {
                    // 先停止遠端操作（放開按住的按鍵）再真正關閉
                    e.Cancel = true;
                    if (Remote.Busy) return;
                    await Remote.StopAsync();
                    Close();
                    return;
                }
                Remote.DisposeTray();
                Server.Stop();
                Application.Current.Shutdown();
            };
        }

        static void Later(int ms, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, __) => { t.Stop(); a(); };
            t.Start();
        }

        // ---------- 縮放 ----------
        /// <summary>依所在螢幕重新計算介面比例（4K 自動放大）。</summary>
        void ApplyScale(WF.Screen screen, bool force = false)
        {
            double f = Native.ScreenFactor(screen) * zoom;
            double nk = 0.75 * f;
            scaleScreen = screen;
            if (!force && Math.Abs(nk - k) < 0.01) return;
            k = nk;
            Ui.Scale = f;
            st.ScaleX = st.ScaleY = k;
            if (dashboard != null && !dashboard.IsVisible) dashboard.ApplyScale();
            if (library != null && !library.IsVisible) library.ApplyScale();
            FitToScreen();
            Relayout();
        }

        void ChangeZoom(int step)
        {
            int idx = Enumerable.Range(0, ZOOMS.Length).OrderBy(i => Math.Abs(ZOOMS[i] - zoom)).First();
            idx = Math.Max(0, Math.Min(ZOOMS.Length - 1, idx + step));
            if (ZOOMS[idx] == zoom) return;
            zoom = ZOOMS[idx];
            Settings.Set("ui_zoom", zoom);
            ApplyScale(scaleScreen, true);
        }

        // ---------- 位置：貼邊與方向 ----------
        bool HasHandle => new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero;

        /// <summary>拖曳放開後：靠近螢幕邊緣就貼齊，上下邊緣轉橫式、左右邊緣轉直式。</summary>
        void SnapToEdge()
        {
            var r = Native.PhysBounds(this);
            var scr = WF.Screen.FromRectangle(r);
            var wa = scr.WorkingArea;
            int th = (int)(48 * Native.DpiScale(scr));
            int dl = r.Left - wa.Left, dr = wa.Right - r.Right, dt = r.Top - wa.Top, db = wa.Bottom - r.Bottom;
            int min = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
            dock = min > th ? null : min == dt ? "top" : min == db ? "bottom" : min == dl ? "left" : "right";
            if (dock != null) SetOrientation(dock is "left" or "right");
            Relayout();
        }

        /// <summary>貼齊指定螢幕的某一邊中間。</summary>
        void DockAt(WF.Screen scr, string side)
        {
            dock = side;
            SetOrientation(side is "left" or "right");
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var r = Native.PhysBounds(this);
                var wa = scr.WorkingArea;
                Place(wa, wa.Left + (wa.Width - r.Width) / 2, wa.Top + (wa.Height - r.Height) / 2);
            }));
        }

        /// <summary>大小改變後（切換模式、收合、縮放）：保持貼邊，並確保不超出螢幕。</summary>
        void Relayout()
        {
            if (!HasHandle || !IsVisible) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var r = Native.PhysBounds(this);
                Place(WF.Screen.FromRectangle(r).WorkingArea, r.X, r.Y);
            }));
        }

        void Place(System.Drawing.Rectangle wa, int x, int y)
        {
            var r = Native.PhysBounds(this);
            switch (dock)
            {
                case "left": x = wa.Left; break;
                case "right": x = wa.Right - r.Width; break;
                case "top": y = wa.Top; break;
                case "bottom": y = wa.Bottom - r.Height; break;
            }
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - r.Width));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - r.Height));
            Native.MoveTo(this, x, y);
        }

        void SetOrientation(bool v)
        {
            vertical = v;
            var o = v ? Orientation.Vertical : Orientation.Horizontal;
            bar.Orientation = o;
            handle.Width = v ? BTN : 22;
            handle.Height = v ? 22 : BTN;
            handle.Margin = v ? new Thickness(0, 0, 0, GAP / 2) : new Thickness(0, 0, GAP / 2, 0);
            foreach (var p in new[] { startItems, drawItems })
            {
                if (p == null) continue;   // 建立介面途中
                p.Orientation = o;
                p.Margin = new Thickness(-GAP / 2);
                foreach (FrameworkElement fe in p.Children)
                    fe.Margin = new Thickness(GAP / 2);
            }
            FitToScreen();
        }

        /// <summary>按鈕排成一長條；超過螢幕可用的高度（橫式為寬度）就折成兩欄（兩列）。</summary>
        void FitToScreen()
        {
            if (k <= 0 || startItems == null) return;
            var scr = HasHandle ? Native.ScreenOf(this) : scaleScreen;
            var wa = scr.WorkingArea;
            double unit = Native.DpiScale(scr) * k;   // 1 個介面單位 = 多少實體像素
            double avail = (vertical ? wa.Height : wa.Width) / unit - 70;   // 扣掉外框、陰影空間與把手
            foreach (var p in new[] { startItems, drawItems })
            {
                p.MaxHeight = vertical ? avail : double.PositiveInfinity;
                p.MaxWidth = vertical ? double.PositiveInfinity : avail;
            }
        }

        // ---------- 元件 ----------
        /// <summary>工具列按鈕：圖示＋小字。hint = 右下角小三角，表示再點一次可展開更多選項。</summary>
        ButtonBase ToolBtn(string icon, string label, string tone = null, bool checkable = false, bool hint = false,
                           string tip = null, double size = BTN)
        {
            var b = Ui.Btn("", tone, size, checkable);
            b.Width = b.Height = size;
            b.MinHeight = 0;
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.VerticalContentAlignment = VerticalAlignment.Stretch;
            Glass(b, tone);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = icon, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock
            {
                Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0),
            });
            var g = new Grid();
            g.Children.Add(sp);
            if (hint) g.Children.Add(Hint());
            b.Content = g;
            b.ToolTip = tip ?? label;
            System.Windows.Automation.AutomationProperties.SetName(b, label);
            return b;
        }

        static SolidColorBrush Alpha(Color c, byte a)
        {
            c.A = a;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>工具列按鈕的立體玻璃外觀：半透明底色透出後方畫面，滑過更亮、按下會下沉。</summary>
        static void Glass(ButtonBase b, string tone)
        {
            b.Template = (ControlTemplate)Application.Current.Resources[b is ToggleButton ? "GlassToggleTpl" : "GlassBtnTpl"];
            bool accent = tone == "lav";
            string hex = accent ? C.ACCENT : tone != null ? C.TONES[tone].bg : C.SURFACE;
            var c = C.Col(hex);
            b.Background = Alpha(c, accent ? (byte)0xD9 : (byte)0xB3);
            Th.SetHover(b, Alpha(c, accent ? (byte)0xF2 : (byte)0xE6));
            Th.SetPress(b, Alpha(C.Darker(hex, 112).Color, 0xF2));
            Th.SetCheckedBg(b, Alpha(C.Col(C.LAV), 0xF2));
            Th.SetCheckedBorder(b, C.B(C.ACCENT));
        }

        /// <summary>毛玻璃面板：半透明漸層底、上緣高光、深色細外框與柔和陰影。</summary>
        static Grid GlassPanel(UIElement child, double radius, double pad, byte topAlpha, byte bottomAlpha)
        {
            var panel = new Border
            {
                Background = new LinearGradientBrush(Color.FromArgb(topAlpha, 255, 255, 255),
                    Color.FromArgb(bottomAlpha, 226, 232, 242), 90),
                BorderBrush = new LinearGradientBrush(Color.FromArgb(240, 255, 255, 255),
                    Color.FromArgb(70, 255, 255, 255), 90),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(radius - 1),
                Padding = new Thickness(pad),
                Child = child,
            };
            // 深色細外框：在淺色背景上也看得出邊界
            var edge = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(64, 0, 0, 0)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(radius), Child = panel,
            };
            var shadow = new Border
            {
                CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                Margin = new Thickness(2, 6, 2, -2), Effect = new BlurEffect { Radius = 14 },
            };
            var g = new Grid { Margin = new Thickness(12) };   // 留出陰影的空間
            g.Children.Add(shadow);
            g.Children.Add(edge);
            return g;
        }

        static TextBlock Hint() => new()
        {
            Text = "◢", FontSize = 8, Foreground = C.B(C.MUTED),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 5, 4),
        };

        static TextBlock Section(string text) => Ui.Lbl(text, "section");

        static UniformGrid Uniform(int cols, double gap, IEnumerable<UIElement> items)
        {
            var g = new UniformGrid { Columns = cols, Margin = new Thickness(0, 0, -gap, -gap) };
            foreach (var it in items)
            {
                if (it is FrameworkElement fe) fe.Margin = new Thickness(0, 0, gap, gap);
                g.Children.Add(it);
            }
            return g;
        }

        Popup Flyout(UIElement content)
        {
            var host = new Border { LayoutTransform = st, Child = GlassPanel(content, 16, 12, 0xE0, 0xC0) };
            TextElement.SetFontFamily(host, Ui.Font);
            TextElement.SetFontSize(host, 15);
            TextElement.SetForeground(host, C.B(C.INK));
            var p = new Popup { Child = host, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
            p.Closed += (_, __) => { lastClosedFly = p; lastClosedAt = DateTime.Now; };
            return p;
        }

        /// <summary>開關展開面板；面板往畫面內側開。</summary>
        void ToggleFly(Popup p, UIElement target)
        {
            if (p.IsOpen)
            {
                p.IsOpen = false;
                return;
            }
            // 點按鈕時，面板會因「點到外面」先關掉；這時不要馬上又打開
            if (lastClosedFly == p && (DateTime.Now - lastClosedAt).TotalMilliseconds < 350) return;
            CloseFlyouts();
            var r = Native.PhysBounds(this);
            var wa = WF.Screen.FromRectangle(r).WorkingArea;
            p.Placement = vertical
                ? (r.X + r.Width / 2 > wa.X + wa.Width / 2 ? PlacementMode.Left : PlacementMode.Right)
                : (r.Y + r.Height / 2 > wa.Y + wa.Height / 2 ? PlacementMode.Top : PlacementMode.Bottom);
            p.PlacementTarget = target;
            p.IsOpen = true;
        }

        void CloseFlyouts()
        {
            foreach (var p in new[] { penFly, shapeFly, boardFly })
                if (p != null) p.IsOpen = false;
        }

        // ---------- 介面 ----------
        void BuildUi()
        {
            bar = new StackPanel();
            var frame = new Border { LayoutTransform = st, Child = GlassPanel(bar, 18, 7, 0xA6, 0x73) };
            TextElement.SetFontSize(frame, 15);

            handle = new Border { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = "拖曳移動（拖到螢幕邊緣會自動貼齊）\n點一下收合／展開\n\nMade by 阿剛老師 (LAN Ver)" };
            handle.Child = new TextBlock
            {
                Text = "⠿", FontSize = 18, Foreground = C.B(C.MUTED),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            handle.MouseLeftButtonDown += (_, __) =>
            {
                CloseFlyouts();
                var before = Native.PhysBounds(this);
                try { DragMove(); } catch { }
                var after = Native.PhysBounds(this);
                if (Math.Abs(after.X - before.X) + Math.Abs(after.Y - before.Y) < 6)
                {
                    SetCollapsed(!collapsed);   // 點一下＝收合／展開
                    return;
                }
                var scr = Native.ScreenOf(this);
                if (scr.DeviceName != scaleScreen.DeviceName) ApplyScale(scr);
                SnapToEdge();
                FitToScreen();
            };
            bar.Children.Add(handle);

            startItems = BuildStartItems();
            drawItems = BuildDrawItems();
            bar.Children.Add(startItems);
            bar.Children.Add(drawItems);
            Content = frame;
            SetOrientation(true);
            SetMode(false);
        }

        /// <summary>「連線」按鈕，右上角顯示在線人數（伺服器沒啟動時顯示紅色 !）。</summary>
        ButtonBase ConnBtn()
        {
            var conn = ToolBtn("📱", "連線", "mint", tip: "學生連線、教師區域遠端操作");
            conn.Click += (_, __) => ShowConnection();
            var text = new TextBlock
            {
                FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var badge = new Border
            {
                MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(5, 0, 5, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 3, 3, 0), Child = text, IsHitTestVisible = false,
            };
            ((Grid)conn.Content).Children.Add(badge);
            connBadges.Add((badge, text));
            return conn;
        }

        WrapPanel BuildStartItems()
        {
            var p = new WrapPanel();
            void Add(ButtonBase b, Action a)
            {
                b.Click += (_, __) => a();
                p.Children.Add(b);
            }
            btnStart = ToolBtn("🖊️", "開始繪圖", "lav", tip: "凍結目前畫面，開始畫記");
            Add(btnStart, OnStartClicked);
            Add(ToolBtn("✂️", "截圖出題", "pink", tip: "不進入繪圖，直接框選螢幕畫面出題"), () => OnQuickMissionClicked());
            Add(ToolBtn("📚", "題庫", "lemon", tip: "預先存好的截圖題目，一鍵派送"), ShowLibrary);
            p.Children.Add(ConnBtn());
            Add(ToolBtn("📊", "儀表板", "peach", tip: "即時作答儀表板"), ShowDashboard);
            Add(ToolBtn("📖", "說明", "sky", tip: "使用說明"), () => new HelpDialog(this).ShowDialog());
            Add(ToolBtn("A－", "縮小", tip: "縮小介面"), () => ChangeZoom(-1));
            Add(ToolBtn("A＋", "放大", tip: "放大介面"), () => ChangeZoom(1));

            var screens = Native.Screens;
            if (screens.Length > 1)   // 多台螢幕：選擇要在哪一台畫記和截圖
            {
                for (int i = 0; i < screens.Length; i++)
                {
                    var b = (ToggleButton)ToolBtn("🖥", $"螢幕 {i + 1}", checkable: true, tip: "畫記和截圖使用這台螢幕");
                    int idx = i;
                    b.Click += (_, __) => screenIndex = idx;
                    b.IsChecked = i == screenIndex;
                    screenButtons.Add(b);
                    p.Children.Add(b);
                }
                Ui.Exclusive(screenButtons);
            }

            Add(ToolBtn("✕", "關閉程式", "pink"), Close);
            return p;
        }

        WrapPanel BuildDrawItems()
        {
            var p = new WrapPanel();

            // 結束繪圖放在最上方
            btnStop = ToolBtn("✕", "結束繪圖", "pink");
            btnStop.Click += (_, __) => { CloseFlyouts(); OnStopDrawing(); };
            p.Children.Add(btnStop);

            // 畫筆：下方色條顯示目前顏色；已選取時再點一次 → 顏色＋粗細
            penBtn = (ToggleButton)Ui.Btn("", height: BTN, checkable: true);
            penBtn.Width = penBtn.Height = BTN;
            penBtn.MinHeight = 0;
            penBtn.Padding = new Thickness(0);
            penBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            penBtn.VerticalContentAlignment = VerticalAlignment.Stretch;
            Glass(penBtn, null);
            penColorBar = new Border
            {
                Width = 30, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(0, 4, 0, 0),
                BorderBrush = C.B("#D1D1D1"), BorderThickness = new Thickness(0.5),
            };
            var ps = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ps.Children.Add(new TextBlock { Text = "✏️", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center });
            ps.Children.Add(penColorBar);
            var pg = new Grid();
            pg.Children.Add(ps);
            pg.Children.Add(Hint());
            penBtn.Content = pg;
            penBtn.ToolTip = "畫筆（再點一次可換顏色、粗細）";
            System.Windows.Automation.AutomationProperties.SetName(penBtn, "畫筆");
            penBtn.Click += (_, __) =>
            {
                if (overlay.Tool == "pen") ToggleFly(penFly, penBtn);
                else SelectTool("pen");
                SyncTools();
            };
            p.Children.Add(penBtn);


            eraserBtn = (ToggleButton)ToolBtn("🧽", "橡皮擦", checkable: true);
            eraserBtn.Click += (_, __) => SelectTool("eraser");
            p.Children.Add(eraserBtn);

            // 形狀：顯示上次用的形狀；已選取時再點一次 → 四種形狀
            shapeBtn = (ToggleButton)ToolBtn("／", "直線", checkable: true, hint: true, tip: "形狀（再點一次可換直線、方塊、圓形）");
            var sp = (StackPanel)((Grid)shapeBtn.Content).Children[0];
            shapeIcon = (TextBlock)sp.Children[0];
            shapeLabel = (TextBlock)sp.Children[1];
            shapeBtn.Click += (_, __) =>
            {
                if (overlay.Tool == lastShape) ToggleFly(shapeFly, shapeBtn);
                else SelectTool(lastShape);
                SyncTools();
            };
            p.Children.Add(shapeBtn);

            var undo = ToolBtn("↶", "復原", tip: "復原（Ctrl+Z）");
            undo.Click += (_, __) => overlay.Undo();
            p.Children.Add(undo);
            void Add(ButtonBase b, Action a)
            {
                b.Click += (_, __) => a();
                p.Children.Add(b);
            }
            // 背景：按下後選擇截圖畫面、白板、黑板、方格、英語格、五線譜
            boardBtn = (ToggleButton)ToolBtn("▦", "背景", checkable: true, hint: true,
                tip: "背景：白板、黑板、方格、英語格、五線譜");
            Add(boardBtn, () => { SyncBoard(); ToggleFly(boardFly, boardBtn); });
            Add(ToolBtn("🗑", "清除", tip: "清除全部畫記"), overlay.ClearAll);
            Add(ToolBtn("💾", "存檔", tip: "存到程式資料夾的「畫記存檔」"), OnSaveClicked);
            Add(ToolBtn("✂️", "出題", "lav", tip: "截圖出題：框選畫面範圍發送給學生"), () => { CloseFlyouts(); OnRegionClicked(); });
            Add(ToolBtn("📚", "題庫", "lemon"), ShowLibrary);
            Add(ToolBtn("📊", "儀表板", "peach"), ShowDashboard);
            p.Children.Add(ConnBtn());

            penFly = Flyout(BuildPenFly());
            shapeFly = Flyout(BuildShapeFly());
            boardFly = Flyout(BuildBoardFly());
            RefreshColors();
            return p;
        }

        UIElement BuildPenFly()
        {
            var v = new StackPanel();
            v.Children.Add(Section("顏色").Also(t => t.Margin = new Thickness(2, 0, 0, 6)));
            foreach (var (cname, hex) in Consts.PEN_COLORS)
            {
                var b = new SwatchButton(hex, 46, 3) { ToolTip = cname };
                string h = hex;
                b.Click += (_, __) => { SetColor(h); penFly.IsOpen = false; };
                penSwatches.Add(b);
            }
            v.Children.Add(Uniform(5, 6, penSwatches));
            v.Children.Add(Section("粗細").Also(t => t.Margin = new Thickness(2, 10, 0, 6)));
            foreach (int size in Consts.PEN_SIZES)
            {
                double r = Math.Min(13, 2 + size * 0.3);
                var b = (ToggleButton)Ui.Btn("", height: 44, checkable: true);
                b.Width = b.Height = 46;
                b.MinHeight = 0;
                b.Padding = new Thickness(0);
                Glass(b, null);
                b.Content = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = C.B(C.INK) };
                b.ToolTip = $"{size} px";
                int s = size;
                b.Click += (_, __) =>
                {
                    curSize = s;
                    overlay.SetThickness(s);
                    foreach (var o in sizeButtons) o.IsChecked = o == b;
                    penFly.IsOpen = false;
                };
                b.IsChecked = size == curSize;
                sizeButtons.Add(b);
            }
            v.Children.Add(Uniform(5, 6, sizeButtons));
            return v;
        }

        UIElement BuildShapeFly()
        {
            foreach (var (key, icon, name) in SHAPES)
            {
                var b = (ToggleButton)ToolBtn(icon, name, checkable: true, size: 64);
                string kk = key;
                b.Click += (_, __) =>
                {
                    lastShape = kk;
                    shapeIcon.Text = icon;
                    shapeLabel.Text = name;
                    SelectTool(kk);
                    shapeFly.IsOpen = false;
                };
                shapeButtons.Add(b);
            }
            return Uniform(4, 6, shapeButtons);
        }

        // ---------- 顏色 ----------
        void SetColor(string hex)
        {
            curColor = hex;
            overlay.SetColor(hex);
            RefreshColors();
        }

        /// <summary>更新畫筆色條，以及顏色面板的選取狀態。</summary>
        void RefreshColors()
        {
            penColorBar.Background = C.B(curColor);
            foreach (var b in penSwatches) b.IsChecked = b.Hex == curColor;
        }

        // ---------- 模式切換 ----------
        void SetMode(bool isDrawing)
        {
            drawing = isDrawing;
            CloseFlyouts();
            startItems.Visibility = isDrawing ? Visibility.Collapsed : Visibility.Visible;
            drawItems.Visibility = isDrawing ? Visibility.Visible : Visibility.Collapsed;
            SetCollapsed(false);
            UpdateStatus();
        }

        /// <summary>收合時只留下把手和「開始繪圖」；繪圖中留下「結束繪圖」和「畫筆」。</summary>
        void SetCollapsed(bool c)
        {
            collapsed = c;
            if (!c) RestartIdle();
            foreach (Panel p in new Panel[] { startItems, drawItems })
                foreach (UIElement el in p.Children)
                    el.Visibility = c && el != btnStart && el != btnStop && el != penBtn ? Visibility.Collapsed : Visibility.Visible;
            Relayout();
        }

        void RestartIdle()
        {
            if (idle == null || !idle.IsEnabled) return;   // 工具列還沒出現
            idle.Stop();
            idle.Start();
        }

        void UpdateStatus()
        {
            bool running = Server.Running;
            int n = running ? Server.OnlineCount() : 0;
            foreach (var (badge, text) in connBadges)
            {
                badge.Background = C.B(running ? C.MINT_D : C.PINK_D);
                text.Text = running ? n.ToString() : "!";
                badge.Visibility = !running || n > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // ---------- 工具 ----------
        void SelectTool(string key)
        {
            overlay.SetTool(key);
            SyncTools();
        }

        void SyncTools()
        {
            string t = overlay.Tool;
            penBtn.IsChecked = t == "pen";
            eraserBtn.IsChecked = t == "eraser";
            shapeBtn.IsChecked = SHAPES.Any(s => s.key == t);
            foreach (var (b, s) in shapeButtons.Zip(SHAPES)) b.IsChecked = s.key == lastShape;
        }

        UIElement BuildBoardFly()
        {
            foreach (var (key, icon, name) in BOARDS)
            {
                var b = (ToggleButton)ToolBtn(icon, name, checkable: true, size: 64);
                b.Width = 76;
                string kk = key;
                b.Click += (_, __) =>
                {
                    overlay.SetBoard(kk);
                    SyncBoard();
                    boardFly.IsOpen = false;
                };
                boardButtons.Add(b);
            }
            return Uniform(3, 6, boardButtons);
        }

        /// <summary>依目前背景更新「背景」按鈕與選單的選取狀態（截圖畫面時按鈕不亮）。</summary>
        void SyncBoard()
        {
            boardBtn.IsChecked = overlay.Board != null;
            foreach (var (b, s) in boardButtons.Zip(BOARDS)) b.IsChecked = s.key == overlay.Board;
        }

        // ----- 對話框 -----
        public void ShowConnection(bool remoteTab = false)
        {
            if (connection != null)   // 已經開著（例如從系統匣再次開啟）
            {
                if (remoteTab) connection.ShowRemoteTab();
                return;
            }
            Window parent = dashboard != null && dashboard.IsVisible && dashboard.IsActive ? dashboard : this;
            if (library != null && library.IsActive) parent = library;
            connection = new ConnectionWindow(Server, Remote, parent, remoteTab);
            try { connection.ShowDialog(); }
            finally { connection = null; }
        }

        WF.Screen CurrentScreen()
        {
            var screens = Native.Screens;
            return screens[Math.Min(screenIndex, screens.Length - 1)];
        }

        public void ShowDashboard()
        {
            if (dashboard == null)
            {
                dashboard = new DashboardWindow(Server, this);
                dashboard.Closing += (_, e) =>
                {
                    e.Cancel = true;   // 關閉時只隱藏，保留作答紀錄
                    dashboard.Hide();
                };
            }
            if (!dashboard.IsVisible)
            {
                // 以最大化開啟（先移到所選螢幕，再最大化於該螢幕）
                dashboard.WindowState = WindowState.Normal;
                var wa = CurrentScreen().WorkingArea;
                Native.SetBounds(dashboard, new System.Drawing.Rectangle(wa.X + 40, wa.Y + 40,
                    Math.Max(400, wa.Width - 80), Math.Max(300, wa.Height - 80)));
            }
            dashboard.Show();
            dashboard.WindowState = WindowState.Maximized;
            dashboard.Activate();
        }

        // ----- 題庫 -----
        public void ShowLibrary()
        {
            if (library == null)
            {
                library = new PresetLibraryDialog(this);
                library.Closing += (_, e) =>
                {
                    e.Cancel = true;
                    library.Hide();
                };
            }
            library.Refresh();
            library.Show();
            if (library.WindowState == WindowState.Minimized) library.WindowState = WindowState.Normal;
            library.Activate();
        }

        public bool SendPreset(string pid)
        {
            var it = Presets.Get(pid);
            var pm = it != null ? Presets.Pixmap(it) : null;
            Window owner = library != null && library.IsVisible ? library : this;
            if (pm == null)
            {
                Msg.Warn(owner, "無法派送", "找不到這題的截圖檔案。");
                return false;
            }
            if (!Server.Running)
            {
                Msg.Warn(owner, "伺服器未啟動", "區網伺服器沒有成功啟動，無法派送。");
                return false;
            }
            LivePresetId = pid;
            Server.SendMission(it.Type, Img.ToJpeg(pm));
            if (Settings.Get("open_dash", "true") == "true")
                Dispatcher.BeginInvoke(new Action(ShowDashboardAfterSend));
            return true;
        }

        // ----- 繪圖模式 -----
        void OnStartClicked()
        {
            CloseFlyouts();
            Server.ClearMission();
            var screen = CurrentScreen();
            Hide();
            Later(400, () => EnterDrawingMode(screen));
        }

        void EnterDrawingMode(WF.Screen screen)
        {
            ApplyScale(screen);
            overlay.CaptureScreenshot(screen);
            overlay.ShowOnScreen();
            drawing = true;
            SyncBoard();
            SelectTool("pen");
            SetMode(true);
            ShowPanelOn(screen);
        }

        /// <summary>顯示工具列；如果不在這台螢幕上，貼齊這台螢幕的右側中間。</summary>
        void ShowPanelOn(WF.Screen screen)
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (Native.ScreenOf(this).DeviceName != screen.DeviceName) DockAt(screen, "right");
            else Relayout();
        }

        // ----- 直接截圖出題（不進入繪圖） -----
        public void OnQuickMissionClicked(Action after = null)
        {
            CloseFlyouts();
            if (!Server.Running)
            {
                Msg.Warn(this, "伺服器未啟動", "區網伺服器沒有成功啟動，無法出題。");
                return;
            }
            if (drawing)  // 繪圖中：直接在目前畫面上框選
            {
                OnRegionClicked(after);
                return;
            }
            afterRegion = after;
            var screen = CurrentScreen();
            Hide();
            Later(400, () => EnterQuickMission(screen));
        }

        void EnterQuickMission(WF.Screen screen)
        {
            quickMode = true;
            ApplyScale(screen);
            overlay.CaptureScreenshot(screen);
            overlay.ShowOnScreen();
            overlay.SetTool("region_screenshot");
            overlay.ShowMessage("✂️ 請拖曳框選出題範圍", 2600);
        }

        /// <summary>框選出題結束（已發送或取消）。</summary>
        public void RegionFinished()
        {
            if (quickMode)
            {
                quickMode = false;
                overlay.SetTool("pen");
                overlay.Hide();
                SetMode(false);
                Show();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                Relayout();
            }
            else
            {
                SelectTool("pen");
            }
            var after = afterRegion;
            afterRegion = null;
            if (after != null) Dispatcher.BeginInvoke(after);
        }

        void OnRegionClicked(Action after = null)
        {
            afterRegion = after;
            if (!Server.Running)
            {
                Msg.Warn(this, "伺服器未啟動", "區網伺服器沒有成功啟動，無法出題。");
                return;
            }
            overlay.SetTool("region_screenshot");
            SyncTools();
            overlay.ShowMessage("✂️ 請在畫面上拖曳框選出題範圍", 2600);
            overlay.Activate();
        }

        void OnSaveClicked()
        {
            var dir = System.IO.Path.Combine(Consts.AppDir, "畫記存檔");
            Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, $"畫記存檔_{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
            try
            {
                overlay.SaveJpeg(file);
                overlay.ShowMessage("💾 已存檔：" + System.IO.Path.GetFileName(file));
            }
            catch (Exception e)
            {
                Msg.Error(this, "錯誤", "存檔失敗：" + e.Message);
            }
        }

        /// <summary>儀表板「結束作答」：結束本次出題、關閉儀表板；繪圖中一併結束繪圖。</summary>
        public void EndMission()
        {
            dashboard?.Hide();
            if (drawing) OnStopDrawing();
            else Server.ClearMission();
        }

        /// <summary>派出題目後開啟儀表板；繪圖中會先結束繪圖（保留剛派出的題目），回到開始畫面。</summary>
        public void ShowDashboardAfterSend()
        {
            if (drawing) LeaveDrawing();
            ShowDashboard();
        }

        void OnStopDrawing()
        {
            Server.ClearMission();
            LeaveDrawing();
            Activate();
        }

        void LeaveDrawing()
        {
            overlay.Hide();
            SetMode(false);
            Show();
        }
    }
}
