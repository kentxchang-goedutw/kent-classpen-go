using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using D = System.Drawing;
using D2 = System.Drawing.Drawing2D;
using DI = System.Drawing.Imaging;
using WF = System.Windows.Forms;

namespace LanPen
{
    /// <summary>全螢幕畫記層：凍結畫面後畫記，或框選範圍出題。座標一律為實體像素。</summary>
    public class Overlay : Window
    {
        readonly ControlPanel cp;
        public string Tool { get; private set; } = "pen";
        D.Color color = D.ColorTranslator.FromHtml(Consts.PEN_COLORS[0].hex);
        int thickness = 6;

        D.Bitmap background, original;   // 背景（截圖，或白板、黑板、格線）
        WriteableBitmap inkWb;           // 畫記層（WPF 顯示用）
        D.Bitmap ink;                    // 同一塊記憶體的 GDI+ 包裝，用來畫線與擦除
        int W, H;
        double phys = 1;                 // 1 個介面單位 = 多少實體像素
        public string Board { get; private set; }   // null = 截圖畫面
        readonly List<byte[]> undo = new();

        readonly Grid pxGrid;
        readonly Image bgImg, inkImg;
        readonly Canvas preview;
        readonly Border toast;
        readonly TextBlock toastText;
        readonly Button btnCancelRegion;
        readonly DispatcherTimer toastTimer;

        bool shapeActive;
        Point shapeStart, shapeEnd;
        Point? lastPoint, eraserPos;

        public Overlay(ControlPanel panel)
        {
            cp = panel;
            Title = Consts.APP_TITLE;
            Icon = App.IconImage;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Black;
            FontFamily = Ui.Font;
            Stylus.SetIsPressAndHoldEnabled(this, false);
            Stylus.SetIsFlicksEnabled(this, false);
            Stylus.SetIsTapFeedbackEnabled(this, false);

            bgImg = new Image { Stretch = Stretch.Fill };
            inkImg = new Image { Stretch = Stretch.Fill };
            preview = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            pxGrid = new Grid { Background = Brushes.Transparent };
            pxGrid.Children.Add(bgImg);
            pxGrid.Children.Add(inkImg);
            pxGrid.Children.Add(preview);
            var vb = new Viewbox { Stretch = Stretch.Fill, Child = pxGrid };

            toastText = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 20 };
            toast = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 44, 44, 44)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(28, 14, 28, 14),
                Child = toastText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 60),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            // 框選出題時顯示的「取消」按鈕（觸控大屏沒有 Esc 鍵）
            btnCancelRegion = (Button)Ui.Btn("✕ 取消框選", "pink", 64, font: 20);
            btnCancelRegion.Padding = new Thickness(14, 0, 14, 0);
            Th.SetRadius(btnCancelRegion, new CornerRadius(8));
            btnCancelRegion.HorizontalAlignment = HorizontalAlignment.Center;
            btnCancelRegion.VerticalAlignment = VerticalAlignment.Top;
            btnCancelRegion.Margin = new Thickness(0, 28, 0, 0);
            btnCancelRegion.Visibility = Visibility.Collapsed;
            btnCancelRegion.Click += (_, __) => CancelRegion();
            var uiLayer = new Grid { LayoutTransform = new ScaleTransform(1, 1) };
            uiLayer.Children.Add(toast);
            uiLayer.Children.Add(btnCancelRegion);
            this.uiLayer = uiLayer;

            var root = new Grid();
            root.Children.Add(vb);
            root.Children.Add(uiLayer);
            Content = root;

            toastTimer = new DispatcherTimer();
            toastTimer.Tick += (_, __) => { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };

            pxGrid.MouseDown += OnDown;
            pxGrid.MouseMove += OnMove;
            pxGrid.MouseUp += OnUp;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Undo(); e.Handled = true; }
                else if (e.Key == Key.Escape) { CancelRegion(); e.Handled = true; }
            };
        }

        readonly Grid uiLayer;

        // ---------- 截圖 ----------
        public void CaptureScreenshot(WF.Screen screen)
        {
            var b = screen.Bounds;
            var bmp = new D.Bitmap(b.Width, b.Height, DI.PixelFormat.Format32bppPArgb);
            using (var g = D.Graphics.FromImage(bmp))
                g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, D.CopyPixelOperation.SourceCopy);
            ink?.Dispose();
            if (original != null && !ReferenceEquals(original, background)) background?.Dispose();
            original?.Dispose();
            original = background = bmp;
            W = b.Width;
            H = b.Height;
            Board = null;
            bgImg.Source = Img.FromGdi(bmp);
            inkWb = new WriteableBitmap(W, H, 96, 96, PixelFormats.Pbgra32, null);
            ink = new D.Bitmap(W, H, inkWb.BackBufferStride, DI.PixelFormat.Format32bppPArgb, inkWb.BackBuffer);
            inkImg.Source = inkWb;
            pxGrid.Width = W;
            pxGrid.Height = H;
            undo.Clear();
            phys = Ui.Scale * Native.DpiScale(screen);
            var sc = (ScaleTransform)uiLayer.LayoutTransform;
            sc.ScaleX = sc.ScaleY = Ui.Scale;
            targetBounds = b;
        }

        D.Rectangle targetBounds;

        /// <summary>顯示在指定螢幕（實體像素範圍）</summary>
        public void ShowOnScreen()
        {
            WindowState = WindowState.Normal;
            Show();
            Native.SetBounds(this, targetBounds);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Native.SetBounds(this, targetBounds)));
            Activate();
            Focus();
        }

        // ---------- 工具 ----------
        public void SetTool(string tool)
        {
            Tool = tool;
            eraserPos = null;
            shapeActive = false;
            bool region = tool == "region_screenshot";
            Cursor = region ? Cursors.Cross : Cursors.Arrow;
            btnCancelRegion.Visibility = region ? Visibility.Visible : Visibility.Collapsed;
            RedrawPreview();
        }

        public void CancelRegion()
        {
            if (Tool == "region_screenshot")
            {
                shapeActive = false;
                ShowMessage("已取消框選");
                cp.RegionFinished();
            }
        }

        public void SetColor(string hex) => color = D.ColorTranslator.FromHtml(hex);
        public void SetThickness(int t) => thickness = t;

        void PushUndo()
        {
            if (inkWb == null) return;
            var buf = new byte[inkWb.BackBufferStride * H];
            Marshal.Copy(inkWb.BackBuffer, buf, 0, buf.Length);
            undo.Add(buf);
            if (undo.Count > 30) undo.RemoveAt(0);
        }

        public void Undo()
        {
            if (undo.Count > 0 && inkWb != null)
            {
                var buf = undo[^1];
                undo.RemoveAt(undo.Count - 1);
                inkWb.Lock();
                Marshal.Copy(buf, 0, inkWb.BackBuffer, buf.Length);
                inkWb.AddDirtyRect(new Int32Rect(0, 0, W, H));
                inkWb.Unlock();
            }
            else
            {
                ShowMessage("沒有可以復原的步驟");
            }
        }

        public void ClearAll()
        {
            if (inkWb == null) return;
            PushUndo();
            Paint(g => g.Clear(D.Color.Transparent), new D.Rectangle(0, 0, W, H));
        }

        /// <summary>切換背景：null = 截圖畫面，white / black / grid（方格）/ english（英語四線格）/ staff（五線譜）。</summary>
        public void SetBoard(string kind)
        {
            if (original == null) return;
            if (!ReferenceEquals(background, original)) background.Dispose();
            Board = kind;
            if (kind == null)
                background = original;
            else
            {
                background = new D.Bitmap(W, H, DI.PixelFormat.Format32bppPArgb);
                using var g = D.Graphics.FromImage(background);
                g.Clear(D.ColorTranslator.FromHtml(kind == "black" ? "#23463C" : "#FFFFFF"));
                DrawLines(g, kind);
            }
            bgImg.Source = Img.FromGdi(background);
        }

        /// <summary>畫格線。間距依螢幕高度計算，不同解析度看起來一樣大。</summary>
        void DrawLines(D.Graphics g, string kind)
        {
            double u = H / 1080.0;   // 1080p 時 = 1
            float lw = (float)Math.Max(1, Math.Round(1.5 * u));
            using var blue = new D.Pen(D.ColorTranslator.FromHtml("#A9CBEA"), lw);
            switch (kind)
            {
                case "grid":
                {
                    float s = (float)(60 * u);
                    for (float x = s; x < W; x += s) g.DrawLine(blue, x, 0, x, H);
                    for (float y = s; y < H; y += s) g.DrawLine(blue, 0, y, W, y);
                    break;
                }
                case "english":   // 四線三格：第三條（基線）紅色、第二條虛線
                {
                    float a = (float)(30 * u), gap = (float)(70 * u), m = (float)(W * 0.04);
                    using var red = new D.Pen(D.ColorTranslator.FromHtml("#E58A8E"), lw);
                    using var dash = new D.Pen(D.ColorTranslator.FromHtml("#A9CBEA"), lw) { DashStyle = D2.DashStyle.Dash };
                    for (float y = gap; y + 3 * a < H - gap / 2; y += 3 * a + gap)
                    {
                        g.DrawLine(blue, m, y, W - m, y);
                        g.DrawLine(dash, m, y + a, W - m, y + a);
                        g.DrawLine(red, m, y + 2 * a, W - m, y + 2 * a);
                        g.DrawLine(blue, m, y + 3 * a, W - m, y + 3 * a);
                    }
                    break;
                }
                case "staff":   // 五線譜
                {
                    float a = (float)(18 * u), gap = (float)(110 * u), m = (float)(W * 0.04);
                    using var gray = new D.Pen(D.ColorTranslator.FromHtml("#6B6478"), lw);
                    for (float y = gap; y + 4 * a < H - gap / 2; y += 4 * a + gap)
                    {
                        for (int i = 0; i < 5; i++) g.DrawLine(gray, m, y + i * a, W - m, y + i * a);
                        g.DrawLine(gray, m, y, m, y + 4 * a);
                        g.DrawLine(gray, W - m, y, W - m, y + 4 * a);
                    }
                    break;
                }
            }
        }

        public D.Bitmap Composite()
        {
            var o = new D.Bitmap(W, H, DI.PixelFormat.Format32bppArgb);
            using var g = D.Graphics.FromImage(o);
            g.Clear(D.Color.White);
            var r = new D.Rectangle(0, 0, W, H);
            g.DrawImage(background, r);
            g.DrawImage(ink, r);
            return o;
        }

        // ---------- 繪製 ----------
        void Paint(Action<D.Graphics> f, D.Rectangle dirty, bool antialias = true)
        {
            inkWb.Lock();
            try
            {
                using (var g = D.Graphics.FromImage(ink))
                {
                    g.SmoothingMode = antialias ? D2.SmoothingMode.AntiAlias : D2.SmoothingMode.None;
                    f(g);
                }
                dirty.Intersect(new D.Rectangle(0, 0, W, H));
                if (dirty.Width > 0 && dirty.Height > 0)
                    inkWb.AddDirtyRect(new Int32Rect(dirty.X, dirty.Y, dirty.Width, dirty.Height));
            }
            finally { inkWb.Unlock(); }
        }

        D.Pen MakePen(D.Color c, float w) => new D.Pen(c, w)
        {
            StartCap = D2.LineCap.Round, EndCap = D2.LineCap.Round, LineJoin = D2.LineJoin.Round,
        };

        static D.Rectangle Around(Point a, Point b, double pad)
        {
            int x0 = (int)Math.Floor(Math.Min(a.X, b.X) - pad), y0 = (int)Math.Floor(Math.Min(a.Y, b.Y) - pad);
            int x1 = (int)Math.Ceiling(Math.Max(a.X, b.X) + pad), y1 = (int)Math.Ceiling(Math.Max(a.Y, b.Y) + pad);
            return D.Rectangle.FromLTRB(x0, y0, x1, y1);
        }

        static D.RectangleF Norm(Point a, Point b) => D.RectangleF.FromLTRB(
            (float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Max(a.X, b.X), (float)Math.Max(a.Y, b.Y));

        void DrawShape(Point s, Point e)
        {
            var r = Norm(s, e);
            Paint(g =>
            {
                switch (Tool)
                {
                    case "rect":
                        using (var br = new D.SolidBrush(color)) g.FillRectangle(br, r.X, r.Y, r.Width + 1, r.Height + 1);
                        break;
                    case "line":
                        using (var p = MakePen(color, thickness)) g.DrawLine(p, (float)s.X, (float)s.Y, (float)e.X, (float)e.Y);
                        break;
                    case "solid_circle":
                    case "hollow_circle":
                        if (Tool == "solid_circle")
                            using (var br = new D.SolidBrush(color)) g.FillEllipse(br, r);
                        using (var p = MakePen(color, thickness)) g.DrawEllipse(p, r);
                        break;
                }
            }, Around(s, e, thickness + 4));
        }

        // ---------- 滑鼠 / 觸控 ----------
        void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Right && Tool == "region_screenshot")
            {
                CancelRegion();
                return;
            }
            if (e.ChangedButton != MouseButton.Left || inkWb == null) return;
            var pos = e.GetPosition(pxGrid);
            pxGrid.CaptureMouse();
            if (Tool == "region_screenshot")
            {
                btnCancelRegion.Visibility = Visibility.Collapsed;
                shapeActive = true;
                shapeStart = shapeEnd = pos;
            }
            else if (Tool == "pen" || Tool == "eraser")
            {
                PushUndo();
                lastPoint = pos;
                if (Tool == "eraser")
                {
                    eraserPos = pos;
                }
                else  // 點一下也留下一個點
                {
                    float d = thickness;
                    Paint(g =>
                    {
                        using var br = new D.SolidBrush(color);
                        g.FillEllipse(br, (float)pos.X - d / 2, (float)pos.Y - d / 2, d, d);
                    }, Around(pos, pos, d));
                }
            }
            else
            {
                PushUndo();
                shapeActive = true;
                shapeStart = shapeEnd = pos;
            }
            RedrawPreview();
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (inkWb == null) return;
            var pos = e.GetPosition(pxGrid);
            if (e.LeftButton != MouseButtonState.Pressed) return;
            if ((Tool == "pen" || Tool == "eraser") && lastPoint != null)
            {
                var a = lastPoint.Value;
                if (Tool == "pen")
                {
                    Paint(g =>
                    {
                        using var p = MakePen(color, thickness);
                        g.DrawLine(p, (float)a.X, (float)a.Y, (float)pos.X, (float)pos.Y);
                    }, Around(a, pos, thickness));
                }
                else
                {
                    int w = thickness + 16;
                    Paint(g =>
                    {
                        g.CompositingMode = D2.CompositingMode.SourceCopy;
                        using var p = MakePen(D.Color.Transparent, w);
                        g.DrawLine(p, (float)a.X, (float)a.Y, (float)pos.X, (float)pos.Y);
                    }, Around(a, pos, w), false);
                    eraserPos = pos;
                    RedrawPreview();
                }
                lastPoint = pos;
            }
            else if (shapeActive)
            {
                shapeEnd = pos;
                RedrawPreview();
            }
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || inkWb == null) return;
            pxGrid.ReleaseMouseCapture();
            var pos = e.GetPosition(pxGrid);
            if (Tool == "region_screenshot" && shapeActive)
            {
                shapeActive = false;
                var r = Norm(shapeStart, pos);
                var rect = D.Rectangle.Intersect(D.Rectangle.Round(r), new D.Rectangle(0, 0, W, H));
                RedrawPreview();
                if (rect.Width > 10 && rect.Height > 10)
                {
                    BitmapSource region;
                    using (var all = Composite())
                    using (var crop = all.Clone(rect, DI.PixelFormat.Format32bppPArgb))
                        region = Img.FromGdi(crop);
                    OpenMissionDialog(region);
                }
                else
                {
                    ShowMessage("範圍太小，請重新拖曳框選");
                    SetTool("region_screenshot");
                    return;
                }
                cp.RegionFinished();
            }
            else if (shapeActive)
            {
                shapeActive = false;
                DrawShape(shapeStart, pos);
                RedrawPreview();
            }
            lastPoint = null;
            if (Tool == "eraser")
            {
                eraserPos = null;
                RedrawPreview();
            }
        }

        void OpenMissionDialog(BitmapSource region)
        {
            try
            {
                var dlg = new MissionConfigDialog(this, region, cp.Server, cp);
                dlg.ShowDialog();
                if (dlg.Result == 1) ShowMessage("🚀 已發送題目給學生");
                else if (dlg.Result == 2) ShowMessage("💾 已存入題庫");
            }
            catch (Exception ex)
            {
                Msg.Error(this, "錯誤", "無法開啟出題視窗：" + ex.Message);
            }
        }

        // ---------- 預覽（框選範圍、形狀、橡皮擦游標）----------
        void RedrawPreview()
        {
            preview.Children.Clear();
            var stroke = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
            if (shapeActive && Tool == "region_screenshot")
            {
                var sel = new Rect(shapeStart, shapeEnd);
                double rad = 8 * phys;
                var path = new Path
                {
                    Fill = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)),
                    Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, W, H)),
                        new RectangleGeometry(sel, rad, rad)),
                };
                preview.Children.Add(path);
                var border = new Rectangle
                {
                    Width = sel.Width, Height = sel.Height, RadiusX = rad, RadiusY = rad,
                    Stroke = C.B(C.LAV_D), StrokeThickness = 3 * phys,
                    StrokeDashArray = new DoubleCollection { 3, 2 },
                };
                Canvas.SetLeft(border, sel.X);
                Canvas.SetTop(border, sel.Y);
                preview.Children.Add(border);
            }
            else if (shapeActive)
            {
                var s = shapeStart;
                var e = shapeEnd;
                var r = new Rect(s, e);
                Shape shp = null;
                switch (Tool)
                {
                    case "rect":
                        shp = new Rectangle { Width = r.Width + 1, Height = r.Height + 1, Fill = stroke };
                        break;
                    case "line":
                        preview.Children.Add(new Line
                        {
                            X1 = s.X, Y1 = s.Y, X2 = e.X, Y2 = e.Y, Stroke = stroke, StrokeThickness = thickness,
                            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                        });
                        return;
                    case "solid_circle":
                    case "hollow_circle":
                        shp = new Ellipse
                        {
                            Width = r.Width, Height = r.Height, Stroke = stroke, StrokeThickness = thickness,
                            Fill = Tool == "solid_circle" ? stroke : null,
                        };
                        break;
                }
                if (shp != null)
                {
                    Canvas.SetLeft(shp, r.X);
                    Canvas.SetTop(shp, r.Y);
                    preview.Children.Add(shp);
                }
            }
            else if (Tool == "eraser" && eraserPos != null)
            {
                double rr = (thickness + 16) / 2.0;
                var el = new Ellipse
                {
                    Width = 2 * rr, Height = 2 * rr, Stroke = C.B(C.MUTED), StrokeThickness = 2,
                    Fill = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                };
                Canvas.SetLeft(el, eraserPos.Value.X - rr);
                Canvas.SetTop(el, eraserPos.Value.Y - rr);
                preview.Children.Add(el);
            }
        }

        public void ShowMessage(string msg, int ms = 2000)
        {
            toastText.Text = msg;
            toast.Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Interval = TimeSpan.FromMilliseconds(ms);
            toastTimer.Start();
        }

        public void SaveJpeg(string path)
        {
            using var bmp = Composite();
            var enc = Array.Find(DI.ImageCodecInfo.GetImageEncoders(), c => c.FormatID == DI.ImageFormat.Jpeg.Guid);
            using var ps = new DI.EncoderParameters(1);
            ps.Param[0] = new DI.EncoderParameter(DI.Encoder.Quality, 92L);
            bmp.Save(path, enc, ps);
        }
    }
}
