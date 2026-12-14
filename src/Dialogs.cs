using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    // 使用說明
    // ==========================================
    public class HelpDialog : MacWindow
    {
        public HelpDialog(Window owner) : base("使用說明", owner)
        {
            var v = new Col(16) { Margin = Pad(28, 24) };
            v.Add(Ui.Lbl("📖 使用說明", "h1"));
            var card = Ui.Card(pad: 16);
            var sp = new StackPanel { Margin = new Thickness(8) };
            void H(string text, string color) => sp.Children.Add(new TextBlock
            {
                Text = text, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = C.B(color),
                Margin = new Thickness(0, sp.Children.Count > 0 ? 18 : 0, 0, 6),
            });
            void P(params (string text, bool bold)[] parts)
            {
                var tb = new TextBlock { FontSize = 17, TextWrapping = TextWrapping.Wrap, LineHeight = 29, Margin = new Thickness(0, 0, 0, 8) };
                foreach (var (t, b) in parts) tb.Inlines.Add(new Run(t) { FontWeight = b ? FontWeights.Bold : FontWeights.Normal });
                sp.Children.Add(tb);
            }
            void T(string text) => P((text, false));

            H("① 讓學生連線", C.LAV_D);
            T("程式開啟時會自動在這台電腦建立課堂伺服器（不需要網際網路、不需要 Firebase）。" +
              "按「📱 連線」顯示 QR Code，學生用 iPad 相機掃描即可在 Safari 開啟並輸入名字加入。");
            H("② 畫記與出題", C.MINT_D);
            P(("按「開始繪圖」後，畫面會凍結為截圖，可用觸控直接畫記。需要出題時按「✂️ 截圖出題」，在畫面上拖曳框選題目範圍，再選擇", false),
              ("塗鴉題／選擇題／簡答題／計算題", true), ("後發送，學生 iPad 會立即收到。", false));
            P(("🧮 計算題", true), ("：學生使用計算紙作答（預設 4 頁、可自行新增到 20 頁；點一格放大書寫、左右滑頁、兩指捏合回全覽），" +
              "儀表板可看每位學生所有頁的總覽，並點任一頁單獨放大。", false));
            T("不需要畫記時，也可以直接在主面板按「✂️ 截圖出題」框選畫面出題（按上方「✕ 取消框選」或右鍵可取消）。");
            P(("工具列", true), ("：已選取的畫筆或形狀再點一次，可換顏色、粗細或形狀；「▦ 背景」可選白板、黑板、方格、英語格、五線譜或回到截圖畫面。" +
              "拖曳「⠿」移動，拖到螢幕邊緣會自動貼齊（上下邊緣變橫式、左右邊緣變直式）；點一下「⠿」可收合。" +
              "「📱 連線」右上角的數字是在線人數，連線網址在連線視窗裡。", false));
            P(("📚 題庫", true), ("：出題視窗按「💾 存入題庫」可先存起來，上課時在題庫按「🚀 派送」即可；題庫可匯出／匯入 ZIP（含截圖原檔）。", false));
            H("③ 查看作答", C.PEACH_D);
            T("「📊 儀表板」會即時顯示學生回答（不需手動更新）。塗鴉與簡答可點卡片放大投影，" +
              "塗鴉可選取最多 4 張並排比較，也可一鍵下載全部作答。" +
              "另有「🎲 抽人」「⏸ 暫停作答」「🔁 重新作答」（同一張截圖重新作答並清空紀錄）。" +
              "塗鴉題可按「🎬 繪圖重播」在截圖上重播學生的作畫過程，可切換 1X／2X／3X 速度。");
            H("④ 教師區域遠端操作", C.LAV_D);
            T("按「📱 連線」切換到「教師區域遠端操作」分頁，第一次使用先設定密碼。老師用手機或平板掃描該分頁的 QR Code、" +
              "輸入密碼，就能看到並操作這台電腦。網址是 https，瀏覽器第一次會顯示憑證警告，選擇繼續前往即可。" +
              "關閉連線視窗後服務仍會執行，可從右下角系統匣圖示中斷連線，或在該分頁按「停止服務」。");
            H("連不上怎麼辦？", C.SKY_D);
            T("• 確認 iPad 與電腦在同一個 Wi-Fi／網段。");
            T("• 第一次執行時 Windows 會詢問防火牆，請允許「私人網路」。若曾按下拒絕，可到" +
              "「Windows 安全性 → 防火牆 → 允許應用程式通過防火牆」中勾選本程式。");
            T("• 電腦有多張網卡時，在「連線」視窗切換其他網址試試。");
            T("• 部分校園 Wi-Fi 會隔離用戶端，請改用同一台無線分享器。");
            T("介面大小會依螢幕解析度自動調整（4K 螢幕自動放大），也可在工具列用「A－／A＋」微調。");
            var last = new TextBlock
            {
                Text = "小技巧：學生可在 Safari「分享 → 加入主畫面」，下次一點就能開啟。",
                FontSize = 17, Foreground = C.B(C.MUTED), TextWrapping = TextWrapping.Wrap,
            };
            sp.Children.Add(last);
            card.Child = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            v.Add(card, 1);
            var btn = Ui.Btn("我知道了", "lav", 56);
            btn.MinWidth = 80;
            btn.HorizontalAlignment = HorizontalAlignment.Right;
            btn.Click += (_, __) => Close();
            v.Add(btn);
            Body = v;
            FitSize(820, 680);
        }
    }

    // ==========================================
    // 出題對話框
    // ==========================================
    public class MissionConfigDialog : MacWindow
    {
        /// <summary>0 = 取消，1 = 已發送，2 = 已存入題庫</summary>
        public int Result;
        readonly BitmapSource shot;
        readonly ClassroomServer server;
        readonly ControlPanel cp;
        readonly Dictionary<string, ToggleButton> tiles;
        readonly TextBox titleEdit;
        readonly CheckBox chkDash;

        public MissionConfigDialog(Window owner, BitmapSource screenshot, ClassroomServer server, ControlPanel cp)
            : base("發送互動任務", owner)
        {
            shot = screenshot;
            this.server = server;
            this.cp = cp;
            var v = new Col(16) { Margin = Pad(32, 28) };
            v.Add(Ui.Lbl("🚀 發送互動任務", "h1"));
            v.Add(Ui.Lbl("學生會在 iPad 上看到這張截圖", "muted"));
            var prev = Ui.Card(true, 12);
            prev.MinHeight = 240;
            prev.Child = Ui.ScaledImage(shot);
            v.Add(prev, 1);
            v.Add(Ui.Lbl("選擇題型", "h2"));
            var tileRow = new UniformGrid { Rows = 1 };
            tiles = Ui.TypeTiles(tileRow, Settings.Get("last_mission", MissionType.DRAW));
            foreach (FrameworkElement t in tileRow.Children) t.Margin = new Thickness(0, 0, 16, 0);
            tileRow.Margin = new Thickness(0, 0, -16, 0);
            v.Add(tileRow);

            var opt = new Row(12);
            opt.Add(Ui.Lbl("題目名稱", "section"));
            titleEdit = opt.Add(new TextBox { Text = $"題目 {cp.Presets.Items.Count + 1}", MaxLength = 40 }, 1);
            titleEdit.ToolTip = "存入題庫時使用的名稱";
            chkDash = opt.Add(new CheckBox { Content = "發送後開啟儀表板", IsChecked = Settings.Get("open_dash", "true") == "true" });
            v.Add(opt);

            var bottom = new Row(10);
            bottom.Add(new Chip($"👥 目前在線 {server.OnlineCount()} 位學生"));
            bottom.Stretch();
            var cancel = bottom.Add(Ui.Btn("取消", height: 60));
            cancel.MinWidth = 70;
            cancel.Click += (_, __) => Close();
            var save = bottom.Add(Ui.Btn("💾 存入題庫", "mint", 60, font: 18));
            save.ToolTip = "先存起來，之後在「📚 題庫」一鍵派送";
            save.Click += (_, __) => SavePreset();
            var send = bottom.Add(Ui.Btn("🚀 發送任務", "lav", 60, font: 19));
            send.MinWidth = 110;
            send.Click += (_, __) => SendMission();
            v.Add(bottom);
            Body = v;
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            Topmost = true;   // 浮動主面板永遠在最上層，出題視窗也要在最上層才不會被擋住
            FitSize(820, 720);
        }

        void SavePreset()
        {
            var t = Ui.CheckedType(tiles);
            try { cp.Presets.Add(shot, t, titleEdit.Text); }
            catch (Exception e)
            {
                Msg.Warn(this, "錯誤", "存入題庫失敗：" + e.Message);
                return;
            }
            Settings.Set("last_mission", t);
            Result = 2;
            Close();
        }

        void SendMission()
        {
            var t = Ui.CheckedType(tiles);
            byte[] jpeg;
            try { jpeg = shot != null ? Img.ToJpeg(shot) : null; }
            catch (Exception e)
            {
                Msg.Warn(this, "錯誤", "圖片壓縮失敗：" + e.Message);
                return;
            }
            bool dash = chkDash.IsChecked == true;
            Settings.Set("last_mission", t);
            Settings.Set("open_dash", dash ? "true" : "false");
            cp.LivePresetId = null;
            server.SendMission(t, jpeg);
            if (dash) Dispatcher.BeginInvoke(new Action(cp.ShowDashboardAfterSend));
            Result = 1;
            Close();
        }
    }

    // ==========================================
    // 放大檢視 / 比較
    // ==========================================
    public class ShowItem
    {
        public string Name;
        public BitmapSource Pixmap;
        public string Text;
    }

    /// <summary>全螢幕逐一瀏覽學生作答（圖片或文字）。</summary>
    public class ShowcaseDialog : MacWindow
    {
        readonly List<ShowItem> items;
        int index;
        readonly TextBlock nameLabel, text;
        readonly Chip counter;
        readonly Image image;
        readonly ButtonBase btnPrev, btnNext;

        public ShowcaseDialog(Window owner, List<ShowItem> items, int index = 0) : base("作答展示", owner)
        {
            this.items = items;
            this.index = index;
            var v = new Col(14) { Margin = Pad(28, 20) };
            var top = new Row(12);
            nameLabel = top.Add(Ui.Lbl("", "h1"));
            counter = top.Add(new Chip());
            top.Stretch();
            var close = top.Add(Ui.Btn("✕ 關閉", "pink", 56));
            close.MinWidth = 70;
            close.Click += (_, __) => Close();
            v.Add(top);

            var card = Ui.Card(pad: 20);
            var g = new Grid();
            image = Ui.ScaledImage();
            text = Ui.Lbl("", wrap: true, align: TextAlignment.Center);
            text.FontSize = 46;
            text.FontWeight = FontWeights.Bold;
            text.Margin = new Thickness(40);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(image);
            g.Children.Add(text);
            card.Child = g;
            v.Add(card, 1);

            var nav = new Row(10);
            btnPrev = nav.Add(Ui.Btn("◀  上一位", "sky", 64, font: 19));
            nav.Stretch();
            btnNext = nav.Add(Ui.Btn("下一位  ▶", "sky", 64, font: 19));
            btnPrev.MinWidth = btnNext.MinWidth = 110;
            btnPrev.Click += (_, __) => Go(-1);
            btnNext.Click += (_, __) => Go(1);
            v.Add(nav);
            Body = v;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Left) Go(-1);
                else if (e.Key == Key.Right) Go(1);
                else if (e.Key == Key.Escape) Close();
            };
            RenderItem();
            WindowState = WindowState.Maximized;
        }

        void Go(int d)
        {
            index = ((index + d) % items.Count + items.Count) % items.Count;
            RenderItem();
        }

        void RenderItem()
        {
            var it = items[index];
            nameLabel.Text = it.Name;
            counter.Text = $"{index + 1} / {items.Count}";
            bool isImg = it.Pixmap != null;
            image.Source = it.Pixmap;
            image.Visibility = isImg ? Visibility.Visible : Visibility.Collapsed;
            text.Text = it.Text ?? "";
            text.Visibility = isImg ? Visibility.Collapsed : Visibility.Visible;
            text.VerticalAlignment = VerticalAlignment.Center;
            var multi = items.Count > 1 ? Visibility.Visible : Visibility.Hidden;
            btnPrev.Visibility = btnNext.Visibility = multi;
        }
    }

    public class CompareDialog : MacWindow
    {
        public CompareDialog(Window owner, List<(string name, BitmapSource pm)> selected) : base("並排比較", owner)
        {
            var v = new Col(14) { Margin = Pad(24, 18) };
            var top = new Row(10);
            top.Add(Ui.Lbl($"🔍 並排比較 {selected.Count} 份作答", "h1"));
            top.Stretch();
            var close = top.Add(Ui.Btn("✕ 關閉", "pink", 56));
            close.MinWidth = 70;
            close.Click += (_, __) => Close();
            v.Add(top);
            int cols = selected.Count == 1 ? 1 : 2;
            var grid = new UniformGrid { Columns = cols, Margin = new Thickness(0, 0, -16, -16) };
            string[] tones = { C.PINK, C.MINT, C.SKY, C.LEMON };
            for (int i = 0; i < selected.Count; i++)
            {
                var card = Ui.Card();
                card.Padding = new Thickness(14, 12, 14, 14);
                card.Margin = new Thickness(0, 0, 16, 16);
                var cv = new Col(8);
                var tag = new Border
                {
                    Background = C.B(tones[i % 4]), CornerRadius = new CornerRadius(8), Padding = new Thickness(8),
                    Child = Ui.Text(selected[i].name, 20, FontWeights.SemiBold),
                };
                cv.Add(tag);
                cv.Add(Ui.ScaledImage(selected[i].pm), 1);
                card.Child = cv;
                grid.Children.Add(card);
            }
            v.Add(grid, 1);
            Body = v;
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            WindowState = WindowState.Maximized;
        }
    }

    // ==========================================
    // 題庫
    // ==========================================
    public class PresetEditDialog : MacWindow
    {
        readonly TextBox titleEdit;
        readonly Dictionary<string, ToggleButton> tiles;
        public bool Ok;

        public PresetEditDialog(Window owner, BitmapSource pm, string title, string type) : base("編輯題目", owner)
        {
            var v = new Col(14) { Margin = Pad(32, 28) };
            v.Add(Ui.Lbl("✏️ 編輯題目", "h1"));
            var card = Ui.Card(true, 12);
            card.MinHeight = 220;
            card.Child = Ui.ScaledImage(pm);
            v.Add(card, 1);
            v.Add(Ui.Lbl("題目名稱", "h2"));
            titleEdit = v.Add(new TextBox { Text = title, MaxLength = 40 });
            v.Add(Ui.Lbl("題型", "h2"));
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -16, 0) };
            tiles = Ui.TypeTiles(row, type);
            foreach (FrameworkElement t in row.Children) t.Margin = new Thickness(0, 0, 16, 0);
            v.Add(row);
            var bottom = new Row(10);
            bottom.Stretch();
            var cancel = bottom.Add(Ui.Btn("取消", height: 60));
            cancel.MinWidth = 70;
            cancel.Click += (_, __) => Close();
            var ok = bottom.Add(Ui.Btn("💾 儲存", "lav", 60, font: 19));
            ok.MinWidth = 100;
            ok.Click += (_, __) => { Ok = true; Close(); };
            v.Add(bottom);
            Body = v;
            FitSize(820, 740);
        }

        public (string title, string type) Values() => (titleEdit.Text, Ui.CheckedType(tiles));
    }

    public class PresetLibraryDialog : MacWindow
    {
        readonly ControlPanel cp;
        readonly PresetStore store;
        readonly TextBlock summary;
        readonly CardGrid grid;

        public PresetLibraryDialog(ControlPanel cp) : base("題庫")
        {
            this.cp = cp;
            store = cp.Presets;
            var v = new Col(16) { Margin = Pad(32, 24) };
            var head = new Row(10);
            var tcol = new StackPanel();
            tcol.Children.Add(Ui.Lbl("📚 題庫", "h1"));
            summary = Ui.Lbl("", "muted");
            summary.FontSize = 16;
            summary.Margin = new Thickness(0, 2, 0, 0);
            tcol.Children.Add(summary);
            head.Add(tcol);
            head.Stretch();
            foreach (var (text, tone, slot) in new (string, string, Action)[]
                     {
                         ("＋ 截圖新增", "lav", CaptureNew), ("⬆ 匯入 ZIP", "sky", ImportZip),
                         ("⬇ 匯出 ZIP", "mint", ExportZip), ("📂 資料夾", null, OpenFolder),
                     })
            {
                var b = head.Add(Ui.Btn(text, tone, 56));
                b.Click += (_, __) => slot();
            }
            v.Add(head);
            grid = new CardGrid("題庫是空的\n\n按「＋ 截圖新增」，或在截圖出題視窗按「💾 存入題庫」即可新增題目");
            v.Add(grid, 1);
            Body = v;
            cp.Server.MissionChanged += (_, __, ___) => { if (IsVisible) Refresh(); };
            FitSize(1200, 820);
        }

        public void Refresh()
        {
            grid.Clear();
            for (int i = 0; i < store.Items.Count; i++) grid.Add(MakeCard(store.Items[i], i));
            int Cnt(string t) => store.Items.Count(it => it.Type == t);
            summary.Text = $"共 {store.Items.Count} 題　·　塗鴉 {Cnt(MissionType.DRAW)}　選擇 {Cnt(MissionType.CHOICE)}" +
                           $"　簡答 {Cnt(MissionType.TEXT)}　計算 {Cnt(MissionType.CALC)}　·　點「🚀 派送」即時發送給學生";
        }

        FrameworkElement MakeCard(PresetItem it, int index)
        {
            var card = Ui.Card();
            card.Width = 340;
            card.Height = 330;
            card.Padding = new Thickness(12);
            Ui.Shadow(card, 24, 4, 22);
            var v = new Col(8);

            var thumb = new Border
            {
                Width = 316, Height = 170, Background = C.B(C.SURFACE_2), CornerRadius = new CornerRadius(4),
                Cursor = Cursors.Hand, Padding = new Thickness(4),
                Child = Ui.ScaledImage(store.Pixmap(it)),
            };
            thumb.MouseLeftButtonUp += (_, __) => EditItem(it.Id);
            v.Add(thumb);

            var row = new Row(8);
            var num = new Border
            {
                Width = 30, Height = 30, Background = C.B(C.LAV), CornerRadius = new CornerRadius(4),
                Child = new TextBlock
                {
                    Text = (index + 1).ToString(), FontWeight = FontWeights.SemiBold, FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            row.Add(num);
            var title = new TextBlock
            {
                Text = it.Title, FontSize = 17, FontWeight = FontWeights.SemiBold, ToolTip = it.Title,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            row.Add(title, 1);
            string tone = it.Type switch
            {
                MissionType.DRAW => C.LAV, MissionType.CHOICE => C.SKY, MissionType.TEXT => C.PEACH, _ => C.MINT,
            };
            row.Add(new Border
            {
                Background = C.B(tone), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 0, 10, 0), Height = 30,
                Child = new TextBlock
                {
                    Text = MissionType.Label(it.Type), FontSize = 13, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
            v.Add(row);

            bool live = cp.LivePresetId == it.Id && cp.Server.MissionTypeNow != MissionType.NONE;
            var btns = new Row(6);
            var send = btns.Add(Ui.Btn(live ? "📡 派送中" : "🚀 派送", live ? "mint" : "lav", 52, font: 17), 1);
            send.Height = 26;
            send.Padding = new Thickness(4, 0, 4, 0);
            send.Click += (_, __) => { if (cp.SendPreset(it.Id)) Refresh(); };
            foreach (var (text, tip, slot) in new (string, string, Action)[]
                     {
                         ("◀", "往前移", () => MoveItem(it.Id, -1)), ("▶", "往後移", () => MoveItem(it.Id, 1)),
                         ("✏️", "編輯", () => EditItem(it.Id)), ("🗑", "刪除", () => DeleteItem(it.Id)),
                     })
            {
                var b = btns.Add(Ui.Square(text, 46, 52, tip));
                b.Click += (_, __) => slot();
            }
            v.Add(btns);
            card.Child = v;
            return card;
        }

        void EditItem(string pid)
        {
            var it = store.Get(pid);
            if (it == null) return;
            var dlg = new PresetEditDialog(this, store.Pixmap(it), it.Title, it.Type);
            dlg.ShowDialog();
            if (dlg.Ok)
            {
                var (title, type) = dlg.Values();
                store.Update(pid, title, type);
                Refresh();
            }
        }

        void MoveItem(string pid, int d)
        {
            store.Move(pid, d);
            Refresh();
        }

        void DeleteItem(string pid)
        {
            var it = store.Get(pid);
            if (it != null && Msg.Ask(this, "刪除題目", $"確定要刪除「{it.Title}」嗎？"))
            {
                store.Delete(pid);
                Refresh();
            }
        }

        void CaptureNew()
        {
            Hide();
            cp.OnQuickMissionClicked(cp.ShowLibrary);
        }

        void ExportZip()
        {
            if (store.Items.Count == 0)
            {
                Msg.Info(this, "匯出", "題庫是空的，沒有可以匯出的題目。");
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "匯出題庫", FileName = $"題庫_{DateTime.Now:yyyyMMdd_HHmm}.zip", Filter = "Zip (*.zip)|*.zip",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                int n = store.ExportZip(dlg.FileName);
                Msg.Info(this, "匯出完成", $"已匯出 {n} 題（含截圖原檔）：\n{dlg.FileName}");
            }
            catch (Exception e) { Msg.Error(this, "匯出失敗", e.Message); }
        }

        void ImportZip()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "匯入題庫", Filter = "Zip (*.zip)|*.zip" };
            if (dlg.ShowDialog(this) != true) return;
            int added, skipped;
            try { (added, skipped) = store.ImportZip(dlg.FileName); }
            catch (InvalidDataException e)
            {
                Msg.Warn(this, "匯入失敗", e.Message.Contains("presets.json") ? e.Message : "檔案不是有效的 ZIP。");
                return;
            }
            catch (Exception e)
            {
                Msg.Error(this, "匯入失敗", e.Message);
                return;
            }
            Refresh();
            var msg = $"已匯入 {added} 題。";
            if (skipped > 0) msg += $"\n有 {skipped} 題資料不完整，已略過。";
            Msg.Info(this, "匯入完成", msg);
        }

        void OpenFolder()
        {
            Directory.CreateDirectory(store.Root);
            try { Process.Start(new ProcessStartInfo(store.Root) { UseShellExecute = true }); } catch { }
        }
    }

    // ==========================================
    // 抽人
    // ==========================================
    public class LuckyDrawDialog : MacWindow
    {
        static readonly Dictionary<string, string> TONES = new() { ["A"] = C.PINK, ["B"] = C.MINT, ["C"] = C.SKY, ["D"] = C.LEMON };
        readonly DashboardWindow dash;
        string final;
        readonly Queue<int> ticks = new();
        List<string> rollNames = new();
        readonly Random rnd = new();
        readonly Chip count;
        readonly TextBlock name, text;
        readonly Image image;
        readonly Border choice;
        readonly TextBlock choiceText;
        readonly CheckBox chkNoRepeat;
        readonly ButtonBase btnReset, btnZoom, btnAgain;
        readonly DispatcherTimer timer = new();

        public LuckyDrawDialog(DashboardWindow dashboard) : base("抽人", dashboard)
        {
            dash = dashboard;
            var v = new Col(14) { Margin = Pad(32, 24) };
            var head = new Row(10);
            head.Add(Ui.Lbl("🎲 從回應中抽一位", "h1"));
            head.Stretch();
            count = head.Add(new Chip());
            v.Add(head);

            var card = Ui.Card();
            card.Padding = new Thickness(24, 18, 24, 24);
            var cv = new Col(12);
            name = new TextBlock
            {
                TextAlignment = TextAlignment.Center, MinHeight = 130, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            cv.Add(name);
            var stack = new Grid();
            image = Ui.ScaledImage();
            text = Ui.Lbl("", wrap: true, align: TextAlignment.Center);
            text.FontSize = 34;
            text.FontWeight = FontWeights.Bold;
            text.Margin = new Thickness(20);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            choiceText = Ui.Text("", 120, FontWeights.SemiBold);
            choiceText.VerticalAlignment = VerticalAlignment.Center;
            choice = new Border { CornerRadius = new CornerRadius(12), Child = choiceText, Width = 300 };
            stack.Children.Add(image);
            stack.Children.Add(text);
            stack.Children.Add(choice);
            cv.Add(stack, 1);
            card.Child = cv;
            v.Add(card, 1);

            chkNoRepeat = v.Add(new CheckBox { Content = "不重複抽（已抽過的同學不會再被抽到）", IsChecked = true });

            var bottom = new Row(10);
            btnReset = bottom.Add(Ui.Btn("↺ 重設已抽名單", height: 60));
            btnReset.Click += (_, __) => { dash.Drawn.Clear(); UpdateCount(); };
            bottom.Stretch();
            btnZoom = bottom.Add(Ui.Btn("🔍 放大作答", "sky", 64, font: 18));
            btnZoom.Click += (_, __) => ZoomAnswer();
            btnAgain = bottom.Add(Ui.Btn("🎲 再抽一次", "lav", 64, font: 20));
            btnAgain.MinWidth = 110;
            btnAgain.Click += (_, __) => Start();
            var close = bottom.Add(Ui.Btn("✕ 關閉", "pink", 64, font: 18));
            close.Click += (_, __) => Close();
            v.Add(bottom);
            Body = v;
            ShowBlank();

            timer.Tick += (_, __) => { timer.Stop(); Tick(); };
            Closed += (_, __) => timer.Stop();
            FitSize(1000, 760);
            var start = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            start.Tick += (_, __) => { start.Stop(); Start(); };
            start.Start();
        }

        void ShowBlank()
        {
            image.Visibility = text.Visibility = choice.Visibility = Visibility.Collapsed;
        }

        void SetName(string t, bool isFinal = false)
        {
            name.Foreground = C.B(isFinal ? C.LAV_D : C.MUTED);
            name.FontSize = isFinal ? 88 : 72;
            name.Text = t;
        }

        void UpdateCount()
        {
            int n = dash.Answers.Count;
            int drawn = dash.Drawn.Count(dash.Answers.ContainsKey);
            count.Text = $"👥 回應 {n} 人　·　已抽 {drawn} 人";
        }

        void Start()
        {
            if (timer.IsEnabled) return;
            var keys = dash.Answers.Keys.ToList();
            if (keys.Count == 0)
            {
                SetName("目前還沒有學生回應");
                ShowBlank();
                UpdateCount();
                return;
            }
            var pool = keys.Where(k => !(chkNoRepeat.IsChecked == true && dash.Drawn.Contains(k))).ToList();
            if (pool.Count == 0)
            {
                dash.Drawn.Clear();
                pool = keys;
            }
            final = pool[rnd.Next(pool.Count)];
            rollNames = keys.Select(k => dash.Answers[k].Name).ToList();
            // 由快到慢的滾動動畫（約 2.7 秒）
            ticks.Clear();
            for (int i = 0; i < 18; i++) ticks.Enqueue((int)(40 + i * i * 1.1));
            ShowBlank();
            btnAgain.IsEnabled = btnZoom.IsEnabled = btnReset.IsEnabled = false;
            UpdateCount();
            Tick();
        }

        void Tick()
        {
            if (ticks.Count > 0)
            {
                SetName(rollNames[rnd.Next(rollNames.Count)]);
                timer.Interval = TimeSpan.FromMilliseconds(ticks.Dequeue());
                timer.Start();
                return;
            }
            if (!dash.Answers.TryGetValue(final, out var a))
            {
                Start();
                return;
            }
            dash.Drawn.Add(final);
            SetName("🎉 " + a.Name, true);
            if ((a.Type == MissionType.DRAW || a.Type == MissionType.CALC) && dash.Pixmaps.TryGetValue(final, out var pm) && pm != null)
            {
                image.Source = pm;
                image.Visibility = Visibility.Visible;
            }
            else if (a.Type == MissionType.TEXT)
            {
                text.Text = a.Content;
                text.Visibility = Visibility.Visible;
            }
            else if (a.Type == MissionType.CHOICE)
            {
                choiceText.Text = a.Content;
                choice.Background = C.B(TONES.TryGetValue(a.Content, out var t) ? t : C.LAV);
                choice.Visibility = Visibility.Visible;
            }
            btnAgain.IsEnabled = btnZoom.IsEnabled = btnReset.IsEnabled = true;
            btnZoom.Visibility = a.Type != MissionType.CHOICE ? Visibility.Visible : Visibility.Collapsed;
            UpdateCount();
        }

        void ZoomAnswer()
        {
            if (final == null || !dash.Answers.TryGetValue(final, out var a)) return;
            if (a.Type == MissionType.CALC)
            {
                dash.OpenCalc(final, null, this);
                return;
            }
            var item = a.Type == MissionType.DRAW
                ? new ShowItem { Name = a.Name, Pixmap = dash.Pixmaps.GetValueOrDefault(final) }
                : new ShowItem { Name = a.Name, Text = a.Content };
            new ShowcaseDialog(this, new List<ShowItem> { item }).ShowDialog();
        }
    }
}
