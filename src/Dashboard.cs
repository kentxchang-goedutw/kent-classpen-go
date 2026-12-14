using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LanPen
{
    // ==========================================
    // 儀表板元件
    // ==========================================
    public class AnswerCard : Border
    {
        public readonly string Key;
        readonly string kind;
        readonly Border body;
        readonly Image image;
        readonly TextBlock text, name, time;
        readonly ButtonBase btnReplay;
        readonly ToggleButton btnSel;
        bool silent;
        public event Action<string> OpenRequested, ReplayRequested;
        public event Action<string, bool> SelectToggled;

        public AnswerCard(string key, string kind, double width, double height)
        {
            Key = key;
            this.kind = kind;
            Background = C.B(C.SURFACE);
            BorderBrush = C.B(C.LINE);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Width = width;
            Height = height;
            Padding = new Thickness(12);
            Ui.Shadow(this, 24, 4, 22);
            var v = new Col(8);
            bool img = kind is "draw" or "calc";
            body = new Border
            {
                Background = C.B(C.SURFACE_2), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand,
                Padding = new Thickness(img ? 4 : 14), ClipToBounds = true,
            };
            image = Ui.ScaledImage();
            text = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            body.Child = img ? image : text;
            body.MouseLeftButtonUp += (_, __) => OpenRequested?.Invoke(Key);
            v.Add(body, 1);

            var foot = new Row(8) { Height = 44 };
            name = foot.Add(new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            time = foot.Add(Ui.Lbl("", "muted"));
            time.FontSize = 13;
            foot.Stretch();
            if (kind == "draw")  // 計算題沒有重播
            {
                btnReplay = foot.Add(Ui.Square("🎬", 48, 44, "繪圖重播", "sky", 18));
                Th.SetRadius(btnReplay, new CornerRadius(6));
                btnReplay.Click += (_, __) => ReplayRequested?.Invoke(Key);
            }
            if (img)
            {
                btnSel = (ToggleButton)foot.Add(Ui.Btn("☆ 選取", height: 44, checkable: true, font: 14));
                btnSel.Height = 22;
                btnSel.Padding = new Thickness(6, 0, 6, 0);
                Th.SetRadius(btnSel, new CornerRadius(6));
                btnSel.Checked += (_, __) => OnToggle(true);
                btnSel.Unchecked += (_, __) => OnToggle(false);
            }
            v.Add(foot);
            Child = v;
        }

        void OnToggle(bool on)
        {
            Ui.SetText(btnSel, on ? "★ 已選" : "☆ 選取");
            if (!silent) SelectToggled?.Invoke(Key, on);
        }

        public void SetSelected(bool on)
        {
            if (btnSel == null) return;
            silent = true;
            btnSel.IsChecked = on;
            Ui.SetText(btnSel, on ? "★ 已選" : "☆ 選取");
            silent = false;
        }

        public void SetData(string n, long ts, BitmapSource pm = null, string t = null, bool hasReplay = false)
        {
            name.Text = n;
            if (btnReplay != null) btnReplay.IsEnabled = hasReplay;
            time.Text = DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime().ToString("HH:mm:ss");
            if (kind is "draw" or "calc")
            {
                if (pm != null) { image.Source = pm; body.Child = image; }
                else { body.Child = Ui.Lbl("圖片載入失敗", "muted", align: TextAlignment.Center); }
            }
            else
            {
                text.Text = t ?? "";
            }
        }
    }

    public class ChoiceStats : StackPanel
    {
        static readonly (string opt, string bg, string deep)[] OPTS =
        {
            ("A", C.PINK, C.PINK_D), ("B", C.MINT, C.MINT_D), ("C", C.SKY, C.SKY_D), ("D", C.LEMON, C.LEMON_D),
        };
        bool showNames = true;
        readonly Dictionary<string, List<(string key, string name)>> stats = new();
        readonly Dictionary<string, (Border track, Border fill, TextBlock names, TextBlock count)> rows = new();
        readonly Dictionary<string, double> values = new();

        public ChoiceStats()
        {
            foreach (var (opt, bg, deep) in OPTS)
            {
                stats[opt] = new List<(string, string)>();
                var card = Ui.Card();
                card.Padding = new Thickness(18, 14, 22, 14);
                card.Margin = new Thickness(0, 0, 0, 14);
                var h = new Row(20);
                h.Add(new Border
                {
                    Width = 72, Height = 72, Background = C.B(bg), CornerRadius = new CornerRadius(8),
                    Child = Ui.Text(opt, 34, FontWeights.SemiBold).Also(t => t.VerticalAlignment = VerticalAlignment.Center),
                });
                var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var track = new Border { Height = 34, CornerRadius = new CornerRadius(6), Background = C.B(C.SURFACE_2) };
                var fill = new Border
                {
                    Height = 34, CornerRadius = new CornerRadius(6), Background = C.B(deep),
                    HorizontalAlignment = HorizontalAlignment.Left, Width = 0,
                };
                var tg = new Grid();
                tg.Children.Add(track);
                tg.Children.Add(fill);
                string o = opt;
                tg.SizeChanged += (_, __) => UpdateBar(o);
                mid.Children.Add(tg);
                var names = Ui.Lbl("", "muted", true);
                names.FontSize = 15;
                names.Margin = new Thickness(0, 8, 0, 0);
                mid.Children.Add(names);
                h.Add(mid, 1);
                var count = new TextBlock { MinWidth = 110, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                h.Add(count);
                card.Child = h;
                Children.Add(card);
                rows[opt] = (track, fill, names, count);
                values[opt] = 0;
            }
            Refresh();
        }

        void UpdateBar(string opt)
        {
            var (track, fill, _, _) = rows[opt];
            double v = values[opt];
            fill.Width = v > 0 ? Math.Max(track.ActualHeight, track.ActualWidth * v) : 0;
        }

        public void ResetStats()
        {
            foreach (var l in stats.Values) l.Clear();
            Refresh();
        }

        public void SetAnswer(string key, string option, string name)
        {
            foreach (var l in stats.Values) l.RemoveAll(x => x.key == key);
            if (stats.ContainsKey(option)) stats[option].Add((key, name));
            Refresh();
        }

        public void SetShowNames(bool on)
        {
            showNames = on;
            Refresh();
        }

        void Refresh()
        {
            int total = stats.Values.Sum(l => l.Count);
            foreach (var (opt, (_, _, names, count)) in rows)
            {
                int n = stats[opt].Count;
                values[opt] = total > 0 ? (double)n / total : 0;
                UpdateBar(opt);
                count.Inlines.Clear();
                count.Inlines.Add(new Run(n.ToString()) { FontSize = 34, FontWeight = FontWeights.SemiBold });
                count.Inlines.Add(new Run($" {(total > 0 ? Math.Round(n * 100.0 / total) : 0)}%") { FontSize = 15, Foreground = C.B(C.MUTED) });
                names.Text = showNames ? string.Join("、", stats[opt].Select(x => x.name)) : "";
                names.Visibility = showNames && n > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    static class Ext
    {
        public static T Also<T>(this T o, Action<T> f) { f(o); return o; }
    }

    public class CloudView : Border
    {
        static readonly string[] COLORS = { C.PINK_D, C.MINT_D, C.LAV_D, C.PEACH_D, C.SKY_D, C.LEMON_D };
        readonly Dictionary<string, string> answers = new();
        readonly TextBlock tb;

        public CloudView()
        {
            Background = C.B(C.SURFACE);
            BorderBrush = C.B(C.LINE);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(24);
            tb = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            Child = new ScrollViewer { Content = tb, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Render();
        }

        public void ResetCloud()
        {
            answers.Clear();
            Render();
        }

        public void SetAnswer(string key, string text)
        {
            answers[key] = text;
            Render();
        }

        void Render()
        {
            tb.Inlines.Clear();
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            foreach (var t in answers.Values)
            {
                var k = t.Trim();
                if (!counts.ContainsKey(k)) { counts[k] = 0; order.Add(k); }
                counts[k]++;
            }
            if (counts.Count == 0)
            {
                tb.Inlines.Add(new Run("\n\n等待學生作答…") { FontSize = 20, Foreground = C.B(C.MUTED) });
                return;
            }
            int i = 0;
            foreach (var text in order.OrderByDescending(k => counts[k]))  // 穩定排序：同數量保持先後
            {
                int n = counts[text];
                if (i > 0) tb.Inlines.Add(new Run("      ") { FontSize = 22 });
                tb.Inlines.Add(new Run(text)
                {
                    FontSize = Math.Min(22 + (n - 1) * 12, 72), Foreground = C.B(COLORS[i % COLORS.Length]),
                    FontWeight = FontWeights.SemiBold,
                });
                if (n > 1)
                    tb.Inlines.Add(new Run($" ×{n}")
                    {
                        FontSize = 14, Foreground = C.B(C.MUTED), BaselineAlignment = BaselineAlignment.Superscript,
                    });
                i++;
            }
        }
    }

    public class StudentChip : Border
    {
        readonly TextBlock dot, name;
        readonly Border state;
        readonly TextBlock stateText;

        public StudentChip()
        {
            Background = C.B(C.SURFACE);
            BorderBrush = C.B(C.LINE);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Width = 230;
            Height = 72;
            Padding = new Thickness(16, 8, 14, 8);
            var h = new Row(10);
            dot = h.Add(new TextBlock { Text = "●", FontSize = 16 });
            name = h.Add(new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, 1);
            stateText = new TextBlock { FontSize = 13 };
            state = h.Add(new Border { CornerRadius = new CornerRadius(4), Child = stateText });
            Child = h;
        }

        public void SetInfo(Student st)
        {
            name.Text = st.Name ?? "";
            dot.Foreground = C.B(st.Online ? C.MINT_D : "#C8C8C8");
            if (st.Answered)
            {
                stateText.Text = "✓ 已作答";
                stateText.Foreground = C.B(C.INK);
                stateText.FontWeight = FontWeights.SemiBold;
                state.Background = C.B(C.MINT);
                state.Padding = new Thickness(10, 4, 10, 4);
            }
            else
            {
                stateText.Text = st.Online ? "作答中" : "離線";
                stateText.Foreground = C.B(C.MUTED);
                stateText.FontWeight = FontWeights.Normal;
                state.Background = null;
                state.Padding = new Thickness(0);
            }
        }
    }

    // ==========================================
    // 計算題檢視：每位學生的計算紙，可逐頁放大
    // ==========================================
    public class CalcViewerDialog : MacWindow
    {
        readonly List<(string name, List<BitmapSource> pages, List<bool> empty)> entries;
        int index;
        int? page;   // null = 全部頁總覽；0~N-1 = 單頁放大
        readonly TextBlock nameLabel, singleEmpty;
        readonly Chip counter, pageLabel, singleBadge;
        readonly ButtonBase btnGrid, btnPrevStu, btnNextStu, btnPrevPage, btnNextPage;
        readonly Grid gridHost;
        readonly Border singleCard;
        readonly Image single;

        public CalcViewerDialog(Window owner, List<(string, List<BitmapSource>, List<bool>)> entries, int index = 0, int? page = null)
            : base("計算過程", owner)
        {
            this.entries = entries;
            this.index = index;
            this.page = page;
            var v = new Col(14) { Margin = Pad(28, 20) };
            var top = new Row(10);
            nameLabel = top.Add(Ui.Lbl("", "h1"));
            counter = top.Add(new Chip());
            top.Stretch();
            btnGrid = top.Add(Ui.Btn("⊞ 回總覽", "lav", 56));
            btnGrid.Click += (_, __) => ShowPage(null);
            var close = top.Add(Ui.Btn("✕ 關閉", "pink", 56));
            close.MinWidth = 70;
            close.Click += (_, __) => Close();
            v.Add(top);

            var stack = new Grid();
            gridHost = new Grid();
            stack.Children.Add(gridHost);
            singleCard = Ui.Card(pad: 12);
            var sg = new Grid();
            single = Ui.ScaledImage();
            sg.Children.Add(single);
            singleBadge = new Chip("", "#A0000000", "#00000000")
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Padding = new Thickness(16, 6, 16, 6),
            };
            ((TextBlock)singleBadge.Child).Foreground = Brushes.White;
            ((TextBlock)singleBadge.Child).FontSize = 18;
            sg.Children.Add(singleBadge);
            singleEmpty = Ui.Lbl("（空白頁）", "muted", align: TextAlignment.Center);
            singleEmpty.FontSize = 24;
            singleEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            sg.Children.Add(singleEmpty);
            singleCard.Child = sg;
            stack.Children.Add(singleCard);
            v.Add(stack, 1);

            var nav = new Row(10);
            btnPrevStu = nav.Add(Ui.Btn("◀ 上一位", "sky", 60));
            btnPrevStu.Click += (_, __) => GoStudent(-1);
            nav.Stretch();
            btnPrevPage = nav.Add(Ui.Btn("◀ 上一頁", height: 60, font: 18));
            btnPrevPage.Click += (_, __) => GoPage(-1);
            pageLabel = nav.Add(new Chip());
            btnNextPage = nav.Add(Ui.Btn("下一頁 ▶", height: 60, font: 18));
            btnNextPage.Click += (_, __) => GoPage(1);
            nav.Stretch();
            btnNextStu = nav.Add(Ui.Btn("下一位 ▶", "sky", 60));
            btnNextStu.Click += (_, __) => GoStudent(1);
            v.Add(nav);
            Body = v;

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Left) { if (this.page != null) GoPage(-1); else GoStudent(-1); }
                else if (e.Key == Key.Right) { if (this.page != null) GoPage(1); else GoStudent(1); }
                else if (e.Key == Key.Escape) { if (this.page != null) ShowPage(null); else Close(); }
            };
            Render();
            WindowState = WindowState.Maximized;
        }

        void GoStudent(int d)
        {
            if (entries.Count <= 1) return;
            index = ((index + d) % entries.Count + entries.Count) % entries.Count;
            Render();
        }

        void GoPage(int d)
        {
            if (page == null) return;
            int n = entries[index].pages.Count;
            page = ((page.Value + d) % n + n) % n;
            Render();
        }

        void ShowPage(int? p)
        {
            page = p;
            Render();
        }

        void Render()
        {
            var (name, pages, empty) = entries[index];
            int n = pages.Count;
            if (page != null && page >= n) page = n - 1;
            nameLabel.Text = $"🧮 {name} 的計算過程（共 {n} 頁）";
            counter.Text = $"{index + 1} / {entries.Count}";
            var multi = entries.Count > 1 ? Visibility.Visible : Visibility.Hidden;
            btnPrevStu.Visibility = btnNextStu.Visibility = multi;
            bool isSingle = page != null;
            var sv = isSingle ? Visibility.Visible : Visibility.Collapsed;
            btnPrevPage.Visibility = btnNextPage.Visibility = pageLabel.Visibility = btnGrid.Visibility = sv;
            if (isSingle)
            {
                int p = page.Value;
                single.Source = pages[p];
                singleBadge.Text = $"第 {p + 1} 頁";
                singleEmpty.Visibility = p < empty.Count && empty[p] ? Visibility.Visible : Visibility.Collapsed;
                pageLabel.Text = $"第 {p + 1} / {n} 頁";
                singleCard.Visibility = Visibility.Visible;
                gridHost.Visibility = Visibility.Collapsed;
            }
            else
            {
                BuildTiles(pages, empty);
                singleCard.Visibility = Visibility.Collapsed;
                gridHost.Visibility = Visibility.Visible;
            }
        }

        // 總覽：4 頁以內 2 欄填滿；超過 4 頁改 3 欄並可捲動
        void BuildTiles(List<BitmapSource> pages, List<bool> empty)
        {
            int n = pages.Count;
            int cols = n <= 4 ? 2 : 3;
            var ug = new UniformGrid { Columns = cols, Margin = new Thickness(0, 0, -10, -10) };
            if (n <= 4) ug.Rows = (n + 1) / 2;
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                var card = Ui.Card(pad: 8);
                card.Margin = new Thickness(0, 0, 10, 10);
                card.Cursor = Cursors.Hand;
                if (n > 4) card.Height = 280;
                var g = new Grid();
                g.Children.Add(Ui.ScaledImage(pages[i]));
                g.Children.Add(new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = Ui.Text((i + 1).ToString(), 16, FontWeights.SemiBold, "#FFFFFF")
                        .Also(t => t.VerticalAlignment = VerticalAlignment.Center),
                });
                if (i < empty.Count && empty[i])
                    g.Children.Add(Ui.Lbl("（空白）", "muted", align: TextAlignment.Center)
                        .Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
                card.Child = g;
                card.MouseLeftButtonUp += (_, __) => ShowPage(idx);
                ug.Children.Add(card);
            }
            gridHost.Children.Clear();
            if (n > 4)
                gridHost.Children.Add(new ScrollViewer { Content = ug, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            else
                gridHost.Children.Add(ug);
        }
    }

    // ==========================================
    // 儀表板
    // ==========================================
    public class DashboardWindow : MacWindow
    {
        readonly ClassroomServer server;
        readonly ControlPanel cp;
        string missionType = MissionType.NONE;
        int missionNo;
        public readonly Dictionary<string, Answer> Answers = new();
        public readonly Dictionary<string, BitmapSource> Pixmaps = new();
        readonly Dictionary<string, AnswerCard> cards = new();
        readonly List<string> selected = new();
        readonly Dictionary<string, StudentChip> chips = new();
        public HashSet<string> Drawn = new();   // 本題已抽過的學生
        readonly Dictionary<string, (List<BitmapSource>, List<bool>)> calcPages = new();
        BitmapSource missionBg;

        TextBlock subtitle, studentSummary, emptyLabel;
        Chip chipPaused, chipOnline, chipAnswered;
        ToggleButton btnPause, segCard, segCloud, btnNames, tabResult, tabStudents;
        ButtonBase btnRetry, btnDrawLot, btnCompare, btnClearSel, btnReplayAll, btnShowAll, btnDownload;
        CardGrid drawGrid, textGrid, studentGrid;
        ChoiceStats choice;
        ScrollViewer choiceScroll;
        CloudView cloud;
        Grid stack, resultPage, studentPage;
        bool pauseSilent;

        public DashboardWindow(ClassroomServer server, ControlPanel cp) : base("課堂互動儀表板")
        {
            this.server = server;
            this.cp = cp;
            InitUi();
            server.AnswerReceived += OnAnswer;
            server.MissionChanged += (_, t, r) => OnMission(t, r);
            server.PausedChanged += OnPaused;
            server.StudentJoined += _ => RefreshStudents();
            OnMission(server.MissionTypeNow, false);
            foreach (var a in server.SnapshotAnswers()) OnAnswer(a);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, __) => { if (IsVisible) RefreshStudents(); };
            timer.Start();
            RefreshStudents();
        }

        ToggleButton Seg(string text, double h = 52)
        {
            var b = (ToggleButton)Ui.Btn(text, height: h, checkable: true);
            Th.SetRadius(b, new CornerRadius(6));
            return b;
        }

        void InitUi()
        {
            var v = new Col(18) { Margin = Pad(32, 24) };
            var header = new Row(12);
            var tcol = new StackPanel();
            tcol.Children.Add(Ui.Lbl("📊 課堂互動儀表板", "h1"));
            subtitle = Ui.Lbl("", "muted");
            subtitle.FontSize = 16;
            subtitle.Margin = new Thickness(0, 2, 0, 0);
            tcol.Children.Add(subtitle);
            header.Add(tcol);
            header.Stretch();
            chipPaused = header.Add(new Chip("⏸ 已暫停作答", C.PINK, C.PINK) { Visibility = Visibility.Collapsed });
            chipOnline = header.Add(new Chip());
            chipAnswered = header.Add(new Chip("", C.MINT, C.MINT));
            btnPause = (ToggleButton)header.Add(Ui.Btn("⏸ 暫停作答", height: 56, checkable: true));
            btnPause.Margin = new Thickness(btnPause.Margin.Left + 8, 0, 0, 0);
            btnPause.ToolTip = "暫停後學生無法送出答案，再按一次繼續";
            btnPause.Checked += (_, __) => { if (!pauseSilent) server.SetPaused(true); };
            btnPause.Unchecked += (_, __) => { if (!pauseSilent) server.SetPaused(false); };
            btnRetry = header.Add(Ui.Btn("🔁 重新作答", "peach", 56));
            btnRetry.ToolTip = "同一張截圖讓學生重新作答，並清空目前的作答紀錄";
            btnRetry.Click += (_, __) => RetryMission();
            var lib = header.Add(Ui.Btn("📚 題庫", "lemon", 56));
            lib.Click += (_, __) => cp.ShowLibrary();
            var conn = header.Add(Ui.Btn("📱 學生連線", "sky", 56));
            conn.Click += (_, __) => cp.ShowConnection();
            var end = header.Add(Ui.Btn("🛑 結束作答", "pink", 56));
            end.ToolTip = "結束本次出題並關閉儀表板；繪圖中會一併結束繪圖";
            end.Click += (_, __) => cp.EndMission();
            v.Add(header);

            // --- 分頁 ---
            var tabs = new Row(8);
            tabResult = tabs.Add(Tab("作答結果"));
            tabStudents = tabs.Add(Tab("學生名單"));
            tabs.Stretch();
            tabResult.Click += (_, __) => SetTab(0);
            tabStudents.Click += (_, __) => SetTab(1);
            v.Add(tabs);

            // --- 作答結果頁 ---
            resultPage = new Grid();
            var pv = new Col(14);
            var bar = new Row(10);
            btnDrawLot = bar.Add(Ui.Btn("🎲 抽人", "lemon", 52, font: 17));
            btnDrawLot.ToolTip = "從已回應的學生中隨機抽出一位";
            btnDrawLot.Click += (_, __) => new LuckyDrawDialog(this).ShowDialog();
            segCard = bar.Add(Seg("🗂 卡片"));
            segCloud = bar.Add(Seg("☁️ 文字雲"));
            Ui.Exclusive(new[] { segCard, segCloud });
            segCard.IsChecked = true;
            segCard.Click += (_, __) => ShowStack(textGrid);
            segCloud.Click += (_, __) => ShowStack(cloud);
            btnNames = bar.Add(Seg("👁 顯示姓名"));
            btnNames.IsChecked = true;
            btnNames.Click += (_, __) => choice.SetShowNames(btnNames.IsChecked == true);
            btnCompare = bar.Add(Ui.Btn("🔍 比較已選 (0/4)", "peach", 52));
            btnCompare.Click += (_, __) => CompareSelected();
            btnClearSel = bar.Add(Ui.Btn("取消選取", height: 52));
            btnClearSel.Click += (_, __) => ClearSelection();
            bar.Stretch();
            btnReplayAll = bar.Add(Ui.Btn("🎬 繪圖重播", "sky", 52));
            btnReplayAll.ToolTip = "在截圖背景上重播學生的作畫過程（可 1X / 2X / 3X）";
            btnReplayAll.Click += (_, __) => OpenReplay(null);
            btnShowAll = bar.Add(Ui.Btn("▶ 逐一展示", "lav", 52));
            btnShowAll.Click += (_, __) => OpenShowcase(null);
            btnDownload = bar.Add(Ui.Btn("⬇ 下載作答", "mint", 52));
            btnDownload.Click += (_, __) => DownloadAnswers();
            pv.Add(bar);

            stack = new Grid();
            emptyLabel = Ui.Lbl("還沒有題目\n\n在畫筆工具列按「✂️ 截圖出題」發送給學生", "muted", true, TextAlignment.Center);
            emptyLabel.FontSize = 22;
            emptyLabel.HorizontalAlignment = HorizontalAlignment.Center;
            drawGrid = new CardGrid("等待學生作答…");
            textGrid = new CardGrid("等待學生作答…");
            choice = new ChoiceStats();
            choiceScroll = new ScrollViewer { Content = choice, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            cloud = new CloudView();
            foreach (var w in new FrameworkElement[] { emptyLabel, drawGrid, textGrid, choiceScroll, cloud }) stack.Children.Add(w);
            pv.Add(stack, 1);
            resultPage.Children.Add(pv);

            // --- 學生名單頁 ---
            studentPage = new Grid();
            var sv = new Col(14);
            var srow = new Row(10);
            studentSummary = srow.Add(Ui.Lbl("", "muted"));
            studentSummary.FontSize = 16;
            srow.Stretch();
            var prune = srow.Add(Ui.Btn("🧹 移除離線學生", height: 52));
            prune.Click += (_, __) => { server.RemoveOfflineStudents(); RefreshStudents(); };
            sv.Add(srow);
            studentGrid = new CardGrid("尚無學生加入\n請按「📱 學生連線」顯示 QR Code");
            sv.Add(studentGrid, 1);
            studentPage.Children.Add(sv);

            var pages = new Grid();
            pages.Children.Add(resultPage);
            pages.Children.Add(studentPage);
            v.Add(pages, 1);
            Body = v;
            SetTab(0);
            FitSize(1280, 820);
        }

        ToggleButton Tab(string text)
        {
            var b = (ToggleButton)Ui.Btn(text, height: 52, checkable: true, font: 17);
            b.FontWeight = FontWeights.SemiBold;
            b.Background = Brushes.Transparent;
            b.BorderThickness = new Thickness(0);
            b.Padding = new Thickness(13, 5, 13, 5);
            Th.SetCheckedBg(b, C.B(C.SURFACE));
            Th.SetCheckedBorder(b, C.B(C.LINE));
            Th.SetCheckedThickness(b, new Thickness(1));
            return b;
        }

        void SetTab(int i)
        {
            tabResult.IsChecked = i == 0;
            tabStudents.IsChecked = i == 1;
            tabResult.Foreground = C.B(i == 0 ? C.INK : C.MUTED);
            tabStudents.Foreground = C.B(i == 1 ? C.INK : C.MUTED);
            resultPage.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            studentPage.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowStack(FrameworkElement w)
        {
            foreach (FrameworkElement c in stack.Children) c.Visibility = c == w ? Visibility.Visible : Visibility.Collapsed;
        }

        static Visibility Vis(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

        // ---------- 題目 / 作答 ----------
        void OnMission(string type, bool retry)
        {
            missionType = type;
            if (type != MissionType.NONE && !(retry && missionNo > 0)) missionNo++;
            Drawn = new HashSet<string>();
            Answers.Clear();
            Pixmaps.Clear();
            cards.Clear();
            selected.Clear();
            drawGrid.Clear();
            textGrid.Clear();
            choice.ResetStats();
            cloud.ResetCloud();
            calcPages.Clear();

            var t = type;
            bool img = t is MissionType.DRAW or MissionType.CALC;
            segCard.Visibility = segCloud.Visibility = Vis(t == MissionType.TEXT);
            btnNames.Visibility = Vis(t == MissionType.CHOICE);
            btnCompare.Visibility = btnClearSel.Visibility = Vis(img);
            btnShowAll.Visibility = Vis(t is MissionType.DRAW or MissionType.TEXT or MissionType.CALC);
            btnReplayAll.Visibility = Vis(t == MissionType.DRAW);
            var jpeg = server.MissionImage();
            missionBg = jpeg != null ? Img.FromBytes(jpeg) : null;
            btnDownload.Visibility = btnDrawLot.Visibility = Vis(t != MissionType.NONE);
            btnPause.IsEnabled = btnRetry.IsEnabled = t != MissionType.NONE;

            if (img) ShowStack(drawGrid);
            else if (t == MissionType.CHOICE) ShowStack(choiceScroll);
            else if (t == MissionType.TEXT)
            {
                segCard.IsChecked = true;
                segCloud.IsChecked = false;
                ShowStack(textGrid);
            }
            else ShowStack(emptyLabel);
            subtitle.Text = $"目前任務：{MissionType.Label(t)}" +
                            (t != MissionType.NONE ? $"　·　第 {missionNo} 題" : "") +
                            (retry && t != MissionType.NONE ? "（重新作答）" : "");
            UpdateSelectionUi();
            RefreshStudents();
            SetTab(0);
        }

        void OnAnswer(Answer a)
        {
            if (a.Type != missionType) return;
            string key = a.Key;
            Answers[key] = a;
            switch (missionType)
            {
                case MissionType.CHOICE:
                    choice.SetAnswer(key, a.Content, a.Name);
                    break;
                case MissionType.TEXT:
                    cloud.SetAnswer(key, a.Content);
                    GetCard(key, "text", textGrid).SetData(a.Name, a.Timestamp, t: a.Content);
                    break;
                case MissionType.DRAW:
                {
                    var pm = Img.FromDataUri(a.Content);
                    Pixmaps[key] = pm;
                    GetCard(key, "draw", drawGrid).SetData(a.Name, a.Timestamp, pm, hasReplay: a.Replay != null);
                    break;
                }
                case MissionType.CALC:
                {
                    var pm = Img.FromDataUri(a.Content);
                    Pixmaps[key] = pm;
                    var pages = (a.Pages ?? new List<string>()).Select(Img.FromDataUri).ToList();
                    var empty = new List<bool>(a.Empty ?? new List<bool>());
                    while (empty.Count < pages.Count) empty.Add(false);
                    calcPages[key] = (pages, empty);
                    GetCard(key, "calc", drawGrid).SetData(a.Name, a.Timestamp, pm);
                    break;
                }
            }
            RefreshStudents();
        }

        AnswerCard GetCard(string key, string kind, CardGrid grid)
        {
            if (!cards.TryGetValue(key, out var card))
            {
                card = new AnswerCard(key, kind, 320, kind is "draw" or "calc" ? 270 : 220);
                card.OpenRequested += OpenShowcase;
                card.ReplayRequested += OpenReplay;
                card.SelectToggled += OnSelect;
                cards[key] = card;
                grid.Add(card);
            }
            return card;
        }

        // ---------- 暫停 / 重新作答 ----------
        void OnPaused(bool paused)
        {
            pauseSilent = true;
            btnPause.IsChecked = paused;
            pauseSilent = false;
            Ui.SetText(btnPause, paused ? "▶ 繼續作答" : "⏸ 暫停作答");
            chipPaused.Visibility = Vis(paused);
        }

        void RetryMission()
        {
            int n = Answers.Count;
            var msg = "讓學生針對同一張截圖重新作答？";
            if (n > 0) msg += $"\n\n目前的 {n} 份作答紀錄將會清空（需要的話請先按「⬇ 下載作答」）。";
            if (Msg.Ask(this, "重新作答", msg)) server.RestartMission();
        }

        List<string> OrderedKeys() => Answers.Keys.OrderBy(k => Answers[k].Timestamp).ToList();

        void OpenReplay(string key)
        {
            var keys = OrderedKeys().Where(k => Answers[k].Replay != null).ToList();
            if (keys.Count == 0)
            {
                Msg.Info(this, "繪圖重播", "目前還沒有可以重播的塗鴉作答。");
                return;
            }
            var entries = keys.Select(k => (Answers[k].Name, Answers[k].Replay)).ToList();
            int idx = key != null && keys.Contains(key) ? keys.IndexOf(key) : 0;
            new ReplayDialog(this, missionBg, entries, idx).ShowDialog();
        }

        public void OpenCalc(string key, int? page = null, Window owner = null)
        {
            var keys = OrderedKeys().Where(calcPages.ContainsKey).ToList();
            if (keys.Count == 0)
            {
                Msg.Info(owner ?? this, "計算過程", "目前還沒有學生作答。");
                return;
            }
            var entries = keys.Select(k => (Answers[k].Name, calcPages[k].Item1, calcPages[k].Item2)).ToList();
            int idx = key != null && keys.Contains(key) ? keys.IndexOf(key) : 0;
            new CalcViewerDialog(owner ?? this, entries, idx, page).ShowDialog();
        }

        void OpenShowcase(string key)
        {
            if (missionType == MissionType.CALC)
            {
                OpenCalc(key);
                return;
            }
            var keys = OrderedKeys().Where(k => missionType == MissionType.TEXT || Pixmaps.GetValueOrDefault(k) != null).ToList();
            if (keys.Count == 0)
            {
                Msg.Info(this, "展示", "目前還沒有學生作答。");
                return;
            }
            var items = keys.Select(k => missionType == MissionType.DRAW
                ? new ShowItem { Name = Answers[k].Name, Pixmap = Pixmaps[k] }
                : new ShowItem { Name = Answers[k].Name, Text = Answers[k].Content }).ToList();
            int idx = key != null && keys.Contains(key) ? keys.IndexOf(key) : 0;
            new ShowcaseDialog(this, items, idx).ShowDialog();
        }

        // ---------- 比較 ----------
        void OnSelect(string key, bool on)
        {
            if (on)
            {
                if (selected.Count >= 4)
                {
                    cards[key].SetSelected(false);
                    Msg.Info(this, "最多 4 份", "一次最多選取 4 份作答進行比較。");
                    return;
                }
                selected.Add(key);
            }
            else selected.Remove(key);
            UpdateSelectionUi();
        }

        void ClearSelection()
        {
            foreach (var k in selected) if (cards.TryGetValue(k, out var c)) c.SetSelected(false);
            selected.Clear();
            UpdateSelectionUi();
        }

        void UpdateSelectionUi()
        {
            int n = selected.Count;
            Ui.SetText(btnCompare, $"🔍 比較已選 ({n}/4)");
            btnCompare.IsEnabled = btnClearSel.IsEnabled = n > 0;
        }

        void CompareSelected()
        {
            var items = selected.Where(k => Pixmaps.GetValueOrDefault(k) != null)
                                .Select(k => (Answers[k].Name, Pixmaps[k])).ToList();
            if (items.Count > 0) new CompareDialog(this, items).ShowDialog();
        }

        // ---------- 學生 ----------
        void RefreshStudents()
        {
            var students = server.SnapshotStudents();
            int online = students.Count(s => s.Online);
            int answered = Answers.Count;
            chipOnline.Text = $"👥 在線 {online}";
            chipAnswered.Text = $"✅ 已作答 {answered}" + (online > 0 ? $" / {online}" : "");
            studentSummary.Text = $"共 {students.Count} 位學生加入，{online} 位在線";
            var current = new HashSet<string>(students.Select(s => s.Sid));
            if (chips.Keys.Any(sid => !current.Contains(sid)))
            {
                studentGrid.Clear();
                chips.Clear();
            }
            foreach (var st in students)
            {
                if (!chips.TryGetValue(st.Sid, out var chip))
                {
                    chip = new StudentChip();
                    chips[st.Sid] = chip;
                    studentGrid.Add(chip);
                }
                chip.SetInfo(st);
            }
        }

        // ---------- 下載 ----------
        void DownloadAnswers()
        {
            if (Answers.Count == 0)
            {
                Msg.Info(this, "下載", "目前沒有作答資料。");
                return;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var rows = OrderedKeys().Select(k => Answers[k]).ToList();
            string Pick(string title, string file, string filter)
            {
                var d = new Microsoft.Win32.SaveFileDialog { Title = title, FileName = file, Filter = filter };
                return d.ShowDialog(this) == true ? d.FileName : null;
            }
            try
            {
                string path;
                if (missionType == MissionType.DRAW)
                {
                    path = Pick("儲存塗鴉作答", $"塗鴉作答_{stamp}.zip", "Zip (*.zip)|*.zip");
                    if (path == null) return;
                    if (File.Exists(path)) File.Delete(path);
                    var used = new HashSet<string>();
                    using var zf = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);
                    foreach (var a in rows)
                    {
                        var (data, ext) = Img.DecodeDataUri(a.Content);
                        if (data == null) continue;
                        string b = Consts.SafeFilename(a.Name), fn = $"{b}.{ext}";
                        for (int i = 2; used.Contains(fn); i++) fn = $"{b}_{i}.{ext}";
                        used.Add(fn);
                        using var s = zf.CreateEntry(fn, CompressionLevel.NoCompression).Open();
                        s.Write(data);
                    }
                }
                else if (missionType == MissionType.CALC)
                {
                    path = Pick("儲存計算題作答", $"計算題作答_{stamp}.zip", "Zip (*.zip)|*.zip");
                    if (path == null) return;
                    if (File.Exists(path)) File.Delete(path);
                    var used = new HashSet<string>();
                    using var zf = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);
                    void Put(string name, byte[] data)
                    {
                        using var s = zf.CreateEntry(name, CompressionLevel.NoCompression).Open();
                        s.Write(data);
                    }
                    foreach (var a in rows)
                    {
                        string b = Consts.SafeFilename(a.Name), folder = b;
                        for (int i = 2; used.Contains(folder); i++) folder = $"{b}_{i}";
                        used.Add(folder);
                        var (data, ext) = Img.DecodeDataUri(a.Content);
                        if (data != null) Put($"{folder}/總覽.{ext}", data);
                        int n = 1;
                        foreach (var pg in a.Pages ?? new List<string>())
                        {
                            var (pd, pe) = Img.DecodeDataUri(pg);
                            if (pd != null) Put($"{folder}/第{n}頁.{pe}", pd);
                            n++;
                        }
                    }
                }
                else
                {
                    string label = missionType == MissionType.CHOICE ? "選擇題" : "簡答題";
                    path = Pick("儲存作答", $"{label}作答_{stamp}.csv", "CSV (*.csv)|*.csv");
                    if (path == null) return;
                    static string Q(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
                        ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
                    var sb = new StringBuilder("姓名,送出時間,答案\r\n");
                    foreach (var a in rows)
                    {
                        var t = DateTimeOffset.FromUnixTimeMilliseconds(a.Timestamp).ToLocalTime().ToString("HH:mm:ss");
                        sb.Append($"{Q(a.Name)},{t},{Q(a.Content)}\r\n");
                    }
                    File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                }
                Msg.Info(this, "完成", "已儲存：\n" + path);
            }
            catch (Exception e)
            {
                Msg.Error(this, "錯誤", e.Message);
            }
        }
    }
}
