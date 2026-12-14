using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using D = System.Drawing;
using D2 = System.Drawing.Drawing2D;
using DI = System.Drawing.Imaging;

namespace LanPen
{
    // ==========================================
    // 繪圖重播：依學生回傳的筆畫路徑，在截圖背景上重現作畫過程
    // ==========================================
    public class RStroke
    {
        public string Tool;
        public D.Color Color;
        public float W;
        public List<(float x, float y, double t)> Pts;
    }

    public static class ReplayParser
    {
        const double GAP_IN_STROKE = 250;   // 筆畫內兩點最長間隔（ms），避免停頓太久
        const double GAP_BETWEEN = 600;     // 筆畫之間最長間隔（ms）

        static double Num(JsonNode n, double def)
        {
            if (n is JsonValue v && v.TryGetValue<double>(out var d)) return d;
            if (n is JsonValue s && s.TryGetValue<string>(out var str) && double.TryParse(str, out var d2)) return d2;
            return def;
        }

        static D.Color ParseColor(JsonNode n)
        {
            try
            {
                var s = n is JsonValue v && v.TryGetValue<string>(out var str) ? str : "#2B2B2B";
                return D.ColorTranslator.FromHtml(s);
            }
            catch { return D.Color.Black; }
        }

        /// <summary>把學生端的筆畫資料整理成 (strokes, events, duration)。events = (時間ms, 筆畫序, 點序)</summary>
        public static (List<RStroke>, List<(double T, int si, int j)>, double) Parse(JsonObject replay)
        {
            var strokes = new List<RStroke>();
            if (replay?["strokes"] is JsonArray arr)
            {
                foreach (var sn in arr.Take(5000))
                {
                    if (sn is not JsonObject s || s["pts"] is not JsonArray pa) continue;
                    var pts = new List<(float, float, double)>();
                    bool bad = false;
                    foreach (var pn in pa)
                    {
                        if (pn is not JsonArray p || p.Count < 2) continue;
                        double x = Num(p[0], double.NaN), y = Num(p[1], double.NaN);
                        if (double.IsNaN(x) || double.IsNaN(y)) { bad = true; break; }
                        pts.Add(((float)x, (float)y, p.Count > 2 ? Num(p[2], 0) : 0));
                    }
                    if (bad || pts.Count == 0) continue;
                    var tool = s["tool"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : "pen";
                    double w = Num(s["w"], 4);
                    if (w == 0) w = 4;
                    strokes.Add(new RStroke
                    {
                        Tool = tool is "pen" or "marker" or "eraser" ? tool : "pen",
                        Color = ParseColor(s["color"]),
                        W = (float)Math.Max(0.5, w),
                        Pts = pts,
                    });
                }
            }
            strokes = strokes.OrderBy(s => s.Pts[0].t).ToList();
            bool hasTime = strokes.Any(s => s.Pts.Any(p => p.t != 0));
            var events = new List<(double, int, int)>();
            double T = 0;
            double? last = null;
            for (int si = 0; si < strokes.Count; si++)
            {
                var s = strokes[si];
                for (int j = 0; j < s.Pts.Count; j++)
                {
                    double t = s.Pts[j].t;
                    if (last != null)
                    {
                        if (hasTime)
                        {
                            double cap = j == 0 ? GAP_BETWEEN : GAP_IN_STROKE;
                            T += Math.Min(Math.Max(t - last.Value, 0), cap);
                        }
                        else  // 舊資料沒有時間：每點 8ms
                        {
                            T += j > 0 ? 8.0 : 200.0;
                        }
                    }
                    last = t;
                    events.Add((T, si, j));
                }
            }
            return (strokes, events, T);
        }
    }

    public class ReplayCanvas : Border
    {
        readonly Grid px;
        readonly Image bgImg, inkImg, layerImg;
        List<RStroke> strokes = new();
        List<(double T, int si, int j)> events = new();
        public double Duration { get; private set; }
        public double CurT { get; private set; }
        int idx, W = 1, H = 1;
        int? active;
        WriteableBitmap inkWb, layerWb;
        D.Bitmap ink, layer;

        public ReplayCanvas()
        {
            bgImg = new Image { Stretch = Stretch.Fill };
            inkImg = new Image { Stretch = Stretch.Fill };
            layerImg = new Image { Stretch = Stretch.Fill };
            foreach (var i in new[] { bgImg, inkImg, layerImg })
                RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            px = new Grid { Background = Brushes.White };
            px.Children.Add(bgImg);
            px.Children.Add(inkImg);
            px.Children.Add(layerImg);
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = px, Margin = new Thickness(8) };
        }

        public void Load(BitmapSource bg, JsonObject replay)
        {
            (strokes, events, Duration) = ReplayParser.Parse(replay);
            int w = (int)Num(replay?["w"], bg?.PixelWidth ?? 1200);
            int h = (int)Num(replay?["h"], bg?.PixelHeight ?? 900);
            W = Math.Max(1, w);
            H = Math.Max(1, h);
            px.Width = W;
            px.Height = H;
            bgImg.Source = bg;
            ink?.Dispose();
            layer?.Dispose();
            inkWb = new WriteableBitmap(W, H, 96, 96, PixelFormats.Pbgra32, null);
            layerWb = new WriteableBitmap(W, H, 96, 96, PixelFormats.Pbgra32, null);
            ink = new D.Bitmap(W, H, inkWb.BackBufferStride, DI.PixelFormat.Format32bppPArgb, inkWb.BackBuffer);
            layer = new D.Bitmap(W, H, layerWb.BackBufferStride, DI.PixelFormat.Format32bppPArgb, layerWb.BackBuffer);
            inkImg.Source = inkWb;
            layerImg.Source = layerWb;
            Reset();
        }

        static double Num(JsonNode n, double def)
        {
            if (n is JsonValue v && v.TryGetValue<double>(out var d) && d != 0) return d;
            return def;
        }

        public void Reset()
        {
            Batch(() =>
            {
                using (var g = D.Graphics.FromImage(ink)) g.Clear(D.Color.Transparent);
                using (var g = D.Graphics.FromImage(layer)) g.Clear(D.Color.Transparent);
            });
            idx = 0;
            CurT = 0;
            active = null;
            layerImg.Opacity = 1;
        }

        static float Opacity(RStroke s) => s.Tool == "marker" ? 0.38f : 1f;

        void Batch(Action a)
        {
            inkWb.Lock();
            layerWb.Lock();
            try { a(); }
            finally
            {
                inkWb.AddDirtyRect(new Int32Rect(0, 0, W, H));
                layerWb.AddDirtyRect(new Int32Rect(0, 0, W, H));
                inkWb.Unlock();
                layerWb.Unlock();
            }
        }

        void Process(int si, int j)
        {
            var s = strokes[si];
            var (x, y, _) = s.Pts[j];
            bool eraser = s.Tool == "eraser";
            var target = eraser ? ink : layer;
            if (j == 0 && !eraser)
            {
                using (var g0 = D.Graphics.FromImage(layer)) g0.Clear(D.Color.Transparent);
                active = si;
            }
            using (var g = D.Graphics.FromImage(target))
            {
                g.SmoothingMode = eraser ? D2.SmoothingMode.None : D2.SmoothingMode.AntiAlias;
                var col = eraser ? D.Color.Transparent : s.Color;
                if (eraser) g.CompositingMode = D2.CompositingMode.SourceCopy;
                if (j == 0)
                {
                    using var br = new D.SolidBrush(col);
                    g.FillEllipse(br, x - s.W / 2, y - s.W / 2, s.W, s.W);
                }
                else
                {
                    var (px0, py0, _) = s.Pts[j - 1];
                    using var pen = new D.Pen(col, s.W)
                    {
                        StartCap = D2.LineCap.Round, EndCap = D2.LineCap.Round, LineJoin = D2.LineJoin.Round,
                    };
                    g.DrawLine(pen, px0, py0, x, y);
                }
            }
            if (j == s.Pts.Count - 1 && !eraser)  // 筆畫結束：合併到墨水層
            {
                using (var g = D.Graphics.FromImage(ink))
                using (var attr = new DI.ImageAttributes())
                {
                    attr.SetColorMatrix(new DI.ColorMatrix { Matrix33 = Opacity(s) });
                    g.DrawImage(layer, new D.Rectangle(0, 0, W, H), 0, 0, W, H, D.GraphicsUnit.Pixel, attr);
                }
                using (var g = D.Graphics.FromImage(layer)) g.Clear(D.Color.Transparent);
                active = null;
            }
        }

        public void AdvanceTo(double t)
        {
            if (inkWb == null) return;
            if (t < CurT) Reset();
            if (idx < events.Count && events[idx].T <= t)
            {
                Batch(() =>
                {
                    while (idx < events.Count && events[idx].T <= t)
                    {
                        var (_, si, j) = events[idx];
                        Process(si, j);
                        idx++;
                    }
                });
            }
            CurT = t;
            layerImg.Opacity = active != null ? Opacity(strokes[active.Value]) : 1;
        }
    }

    /// <summary>全螢幕重播學生作畫過程，可 1X / 2X / 3X，並可切換上一位 / 下一位。</summary>
    public class ReplayDialog : MacWindow
    {
        static readonly int[] SPEEDS = { 1, 2, 3 };
        readonly BitmapSource bg;
        readonly List<(string name, JsonObject replay)> entries;
        int index, speed;
        bool playing, seeking;
        readonly TextBlock nameLabel, timeLabel;
        readonly Chip counter;
        readonly ReplayCanvas canvas;
        readonly ButtonBase btnPrev, btnNext, btnPlay;
        readonly Slider slider;
        readonly DispatcherTimer timer;
        readonly Stopwatch clock = new();

        public ReplayDialog(Window owner, BitmapSource bg, List<(string, JsonObject)> entries, int index = 0) : base("繪圖重播", owner)
        {
            this.bg = bg;
            this.entries = entries;
            this.index = index;
            speed = Settings.GetInt("replay_speed", 1);
            if (!SPEEDS.Contains(speed)) speed = 1;

            var v = new Col(14) { Margin = Pad(28, 20) };
            var top = new Row(12);
            top.Add(Ui.Lbl("🎬", "h1"));
            nameLabel = top.Add(Ui.Lbl("", "h1"));
            counter = top.Add(new Chip());
            top.Stretch();
            var close = top.Add(Ui.Btn("✕ 關閉", "pink", 56));
            close.MinWidth = 70;
            close.Click += (_, __) => Close();
            v.Add(top);

            var card = Ui.Card(pad: 12);
            canvas = new ReplayCanvas();
            card.Child = canvas;
            v.Add(card, 1);

            var ctrl = new Row(10);
            btnPrev = ctrl.Add(Ui.Btn("◀ 上一位", "sky", 60));
            btnPrev.Click += (_, __) => Go(-1);
            var restart = ctrl.Add(Ui.Square("↺", 64, 60, "從頭重播", font: 22));
            restart.Click += (_, __) => Restart();
            btnPlay = ctrl.Add(Ui.Square("⏸", 80, 60, null, "lav", 22));
            btnPlay.Click += (_, __) => TogglePlay();
            slider = ctrl.Add(new Slider { MinWidth = 260, Minimum = 0 }, 1);
            slider.PreviewMouseLeftButtonDown += (_, __) => Pause();
            slider.ValueChanged += (_, e) => { if (!seeking) OnSeek(e.NewValue); };
            timeLabel = ctrl.Add(Ui.Lbl("", "muted"));
            timeLabel.MinWidth = 130;
            timeLabel.FontSize = 16;
            var speedBtns = new List<ToggleButton>();
            foreach (int sp in SPEEDS)
            {
                var b = (ToggleButton)Ui.Btn($"{sp}X", height: 60, checkable: true, font: 18);
                b.Width = 35;
                b.Padding = new Thickness(0);
                Th.SetRadius(b, new CornerRadius(6));
                int s = sp;
                b.Click += (_, __) => SetSpeed(s);
                b.IsChecked = sp == speed;
                speedBtns.Add(b);
                ctrl.Add(b);
            }
            Ui.Exclusive(speedBtns);
            btnNext = ctrl.Add(Ui.Btn("下一位 ▶", "sky", 60));
            btnNext.Click += (_, __) => Go(1);
            v.Add(ctrl);
            Body = v;

            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, __) => Tick();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Space) { TogglePlay(); e.Handled = true; }
                else if (e.Key == Key.Left) { Go(-1); e.Handled = true; }
                else if (e.Key == Key.Right) { Go(1); e.Handled = true; }
                else if (e.Key == Key.Escape) Close();
            };
            Closed += (_, __) => timer.Stop();
            WindowState = WindowState.Maximized;
            Loaded += (_, __) => LoadEntry();
        }

        void LoadEntry()
        {
            var (name, replay) = entries[index];
            nameLabel.Text = $"{name} 的作畫過程";
            counter.Text = $"{index + 1} / {entries.Count}";
            var multi = entries.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            btnPrev.Visibility = btnNext.Visibility = multi;
            canvas.Load(bg, replay);
            seeking = true;
            slider.Maximum = Math.Max(1, (int)canvas.Duration);
            slider.Value = 0;
            seeking = false;
            UpdateTime();
            int at = index;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            t.Tick += (_, __) => { t.Stop(); if (at == index && IsVisible) Play(); };
            t.Start();
        }

        void Go(int d)
        {
            if (entries.Count <= 1) return;
            Pause();
            index = ((index + d) % entries.Count + entries.Count) % entries.Count;
            LoadEntry();
        }

        void SetSpeed(int sp)
        {
            speed = sp;
            Settings.Set("replay_speed", sp);
        }

        void Play()
        {
            if (canvas.CurT >= canvas.Duration) canvas.Reset();
            playing = true;
            Ui.SetText(btnPlay, "⏸");
            clock.Restart();
            timer.Start();
        }

        void Pause()
        {
            playing = false;
            Ui.SetText(btnPlay, "▶");
            timer.Stop();
        }

        void TogglePlay()
        {
            if (playing) Pause(); else Play();
        }

        void Restart()
        {
            canvas.Reset();
            seeking = true;
            slider.Value = 0;
            seeking = false;
            Play();
        }

        void Tick()
        {
            double dt = clock.Elapsed.TotalMilliseconds * speed;
            clock.Restart();
            double t = Math.Min(canvas.CurT + dt, canvas.Duration);
            canvas.AdvanceTo(t);
            seeking = true;
            slider.Value = (int)t;
            seeking = false;
            UpdateTime();
            if (t >= canvas.Duration) Pause();
        }

        void OnSeek(double value)
        {
            canvas.AdvanceTo(value);
            UpdateTime();
        }

        void UpdateTime() => timeLabel.Text = $"{canvas.CurT / 1000:0.0} / {canvas.Duration / 1000:0.0} 秒";
    }
}
