using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LanPen
{
    /// <summary>Windows 11（Fluent）風格配色：中性灰底＋系統藍強調色；其他色調為低飽和語意色。
    /// 名稱沿用舊版（LAV＝強調色、PINK＝警示紅…），方便其餘程式不需更動。</summary>
    public static class C
    {
        public const string BG = "#F3F3F3", SURFACE = "#FFFFFF", SURFACE_2 = "#F7F7F7", LINE = "#E5E5E5";
        public const string INK = "#1B1B1B", MUTED = "#616161";
        public const string ACCENT = "#005FB8";
        public const string PINK = "#FDE7E9", PINK_D = "#C42B1C";
        public const string MINT = "#DFF6DD", MINT_D = "#0F7B0F";
        public const string LAV = "#E1EDF9", LAV_D = ACCENT;
        public const string LEMON = "#FFF4CE", LEMON_D = "#9D5D00";
        public const string PEACH = "#FCE8DC", PEACH_D = "#CA5010";
        public const string SKY = "#E0F4F4", SKY_D = "#00747A";

        public static readonly Dictionary<string, (string bg, string deep)> TONES = new()
        {
            ["lav"] = (LAV, LAV_D), ["mint"] = (MINT, MINT_D), ["pink"] = (PINK, PINK_D),
            ["peach"] = (PEACH, PEACH_D), ["lemon"] = (LEMON, LEMON_D), ["sky"] = (SKY, SKY_D),
        };

        static readonly Dictionary<string, SolidColorBrush> cache = new();

        public static Color Col(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public static SolidColorBrush B(string hex)
        {
            if (!cache.TryGetValue(hex, out var b))
            {
                b = new SolidColorBrush(Col(hex));
                b.Freeze();
                cache[hex] = b;
            }
            return b;
        }

        /// <summary>與 Qt 的 QColor.darker(f) 相同：HSV 的明度除以 f/100。</summary>
        public static SolidColorBrush Darker(string hex, int factor)
        {
            var c = Col(hex);
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double v = max, d = max - min, s = max == 0 ? 0 : d / max, h = 0;
            if (d > 0)
            {
                if (max == r) h = ((g - b) / d) % 6;
                else if (max == g) h = (b - r) / d + 2;
                else h = (r - g) / d + 4;
                h *= 60;
                if (h < 0) h += 360;
            }
            v = v * 100.0 / factor;
            double cc = v * s, x = cc * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - cc;
            (double r1, double g1, double b1) = h < 60 ? (cc, x, 0.0) : h < 120 ? (x, cc, 0.0) : h < 180 ? (0.0, cc, x)
                : h < 240 ? (0.0, x, cc) : h < 300 ? (x, 0.0, cc) : (cc, 0.0, x);
            var br = new SolidColorBrush(Color.FromRgb((byte)Math.Round((r1 + m) * 255), (byte)Math.Round((g1 + m) * 255),
                (byte)Math.Round((b1 + m) * 255)));
            br.Freeze();
            return br;
        }
    }

    /// <summary>按鈕樣式用的附加屬性（圓角、滑過、按下、選取時的顏色）。</summary>
    public static class Th
    {
        public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
            "Radius", typeof(CornerRadius), typeof(Th), new PropertyMetadata(new CornerRadius(6)));
        public static void SetRadius(DependencyObject o, CornerRadius v) => o.SetValue(RadiusProperty, v);
        public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);

        public static readonly DependencyProperty HoverProperty = DependencyProperty.RegisterAttached(
            "Hover", typeof(Brush), typeof(Th), new PropertyMetadata(null));
        public static void SetHover(DependencyObject o, Brush v) => o.SetValue(HoverProperty, v);
        public static Brush GetHover(DependencyObject o) => (Brush)o.GetValue(HoverProperty);

        public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached(
            "Press", typeof(Brush), typeof(Th), new PropertyMetadata(null));
        public static void SetPress(DependencyObject o, Brush v) => o.SetValue(PressProperty, v);
        public static Brush GetPress(DependencyObject o) => (Brush)o.GetValue(PressProperty);

        public static readonly DependencyProperty CheckedBgProperty = DependencyProperty.RegisterAttached(
            "CheckedBg", typeof(Brush), typeof(Th), new PropertyMetadata(null));
        public static void SetCheckedBg(DependencyObject o, Brush v) => o.SetValue(CheckedBgProperty, v);
        public static Brush GetCheckedBg(DependencyObject o) => (Brush)o.GetValue(CheckedBgProperty);

        public static readonly DependencyProperty CheckedBorderProperty = DependencyProperty.RegisterAttached(
            "CheckedBorder", typeof(Brush), typeof(Th), new PropertyMetadata(null));
        public static void SetCheckedBorder(DependencyObject o, Brush v) => o.SetValue(CheckedBorderProperty, v);
        public static Brush GetCheckedBorder(DependencyObject o) => (Brush)o.GetValue(CheckedBorderProperty);

        public static readonly DependencyProperty CheckedThicknessProperty = DependencyProperty.RegisterAttached(
            "CheckedThickness", typeof(Thickness), typeof(Th), new PropertyMetadata(new Thickness(2)));
        public static void SetCheckedThickness(DependencyObject o, Thickness v) => o.SetValue(CheckedThicknessProperty, v);
        public static Thickness GetCheckedThickness(DependencyObject o) => (Thickness)o.GetValue(CheckedThicknessProperty);
    }

    /// <summary>介面元件工廠（對應原 Python 版的 make_button / make_label / make_card）。</summary>
    public static class Ui
    {
        /// <summary>介面比例（以 1080p 為基準，4K 自動放大，並乘上使用者的 A－／A＋）。</summary>
        public static double Scale = 1.0;

        public static readonly FontFamily Font =
            new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI Emoji, Segoe UI Symbol");

        public static TextBlock Text(string text, double? size = null, FontWeight? weight = null, string color = null)
        {
            var t = new TextBlock { Text = text, TextAlignment = TextAlignment.Center };
            if (size != null) t.FontSize = size.Value;
            if (weight != null) t.FontWeight = weight.Value;
            if (color != null) t.Foreground = C.B(color);
            return t;
        }

        public static ButtonBase Btn(string text, string tone = null, double height = 44, bool checkable = false,
                                     bool tool = false, double? font = null)
        {
            ButtonBase b = checkable ? new ToggleButton() : new Button();
            b.Content = Text(text);
            // 一般視窗的按鈕為原設計的一半大小；文字固定 14，避免縮太小看不清楚（工具列按鈕會另外指定尺寸）
            b.MinHeight = height / 2;
            b.FontSize = 14;
            if (tone == "lav")   // 主要動作：Windows 11 強調色按鈕（實心藍底白字）
            {
                b.Background = C.B(C.ACCENT);
                b.BorderBrush = C.B(C.ACCENT);
                b.Foreground = Brushes.White;
                Th.SetHover(b, C.B("#196EBF"));
                Th.SetPress(b, C.B("#317CC4"));
                Th.SetCheckedBg(b, C.B("#004C93"));
                Th.SetCheckedBorder(b, C.B("#004C93"));
            }
            else if (tone != null)
            {
                var (bg, deep) = C.TONES[tone];
                b.Background = C.B(bg);
                b.BorderBrush = C.B(bg);
                Th.SetHover(b, C.Darker(bg, 104));
                Th.SetPress(b, C.Darker(bg, 110));
                Th.SetCheckedBg(b, C.Darker(bg, 110));
                Th.SetCheckedBorder(b, C.B(deep));
            }
            return b;
        }

        public static void SetText(ButtonBase b, string text)
        {
            if (b.Content is TextBlock t) t.Text = text; else b.Content = Text(text);
        }

        public static string GetText(ButtonBase b) => (b.Content as TextBlock)?.Text ?? "";

        /// <summary>小方塊按鈕（無內距）</summary>
        public static ButtonBase Square(string text, double w, double h, string tip = null, string tone = null, double? font = null)
        {
            var b = Btn(text, tone, h);
            b.Width = w / 2;
            b.Height = h / 2;
            if (font != null) b.FontSize = Math.Max(12, Math.Round(font.Value * 0.6));
            b.Padding = new Thickness(0);
            if (tip != null) b.ToolTip = tip;
            return b;
        }

        public static TextBlock Lbl(string text = "", string kind = null, bool wrap = false,
                                    TextAlignment align = TextAlignment.Left)
        {
            var t = new TextBlock { Text = text, TextAlignment = align, VerticalAlignment = VerticalAlignment.Center };
            if (wrap) t.TextWrapping = TextWrapping.Wrap;
            switch (kind)
            {
                case "h1": t.FontSize = 28; t.FontWeight = FontWeights.SemiBold; break;
                case "h2": t.FontSize = 20; t.FontWeight = FontWeights.SemiBold; break;
                case "muted": t.Foreground = C.B(C.MUTED); break;
                case "section": t.Foreground = C.B(C.MUTED); t.FontSize = 13; t.FontWeight = FontWeights.SemiBold; break;
            }
            return t;
        }

        public static Border Card(bool soft = false, double pad = 0)
        {
            var b = new Border
            {
                Background = C.B(soft ? C.SURFACE_2 : C.SURFACE),
                BorderBrush = soft ? null : C.B(C.LINE),
                BorderThickness = new Thickness(soft ? 0 : 1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(pad),
            };
            return b;
        }

        public static void Shadow(UIElement e, double blur = 36, double dy = 8, int alpha = 34)
        {
            e.Effect = new DropShadowEffect
            {
                BlurRadius = blur, ShadowDepth = dy, Direction = 270,
                Color = Colors.Black, Opacity = alpha / 255.0 * 0.6,
            };
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Windows 11：標題列與視窗底色一致、圓角視窗（舊版 Windows 會忽略）。</summary>
        public static void StyleTitleBar(Window w)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            var c = C.Col(C.BG);
            int colorref = c.R | (c.G << 8) | (c.B << 16);
            int round = 2;   // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));      // DWMWA_WINDOW_CORNER_PREFERENCE
            DwmSetWindowAttribute(hwnd, 35, ref colorref, sizeof(int));   // DWMWA_CAPTION_COLOR
        }

        public static Image ScaledImage(ImageSource src = null)
        {
            var img = new Image { Source = src, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        /// <summary>一組互斥的切換按鈕（對應 QButtonGroup）。</summary>
        public static void Exclusive(IEnumerable<ToggleButton> buttons)
        {
            var list = new List<ToggleButton>(buttons);
            foreach (var b in list)
            {
                b.Click += (_, __) =>
                {
                    b.IsChecked = true;
                    foreach (var o in list) if (o != b) o.IsChecked = false;
                };
            }
        }

        /// <summary>題型大卡片</summary>
        public static ToggleButton Tile(string emoji, string title, string sub)
        {
            var b = new ToggleButton
            {
                MinHeight = 75,
                Background = C.B(C.SURFACE),
                BorderBrush = C.B(C.LINE),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 8, 6, 8),
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            Th.SetRadius(b, new CornerRadius(8));
            Th.SetCheckedBg(b, C.B(C.LAV));
            Th.SetCheckedBorder(b, C.B(C.LAV_D));
            Th.SetCheckedThickness(b, new Thickness(2));
            var sp = new StackPanel();
            sp.Children.Add(Text(emoji, 20));
            sp.Children.Add(Text(title, 15, FontWeights.SemiBold));
            sp.Children.Add(Text(sub, 12, FontWeights.Normal, C.MUTED));
            b.Content = sp;
            return b;
        }

        public static Dictionary<string, ToggleButton> TypeTiles(Panel host, string checkedType)
        {
            var tiles = new Dictionary<string, ToggleButton>
            {
                [MissionType.DRAW] = Tile("🎨", "塗鴉題", "在圖上畫畫作答"),
                [MissionType.CHOICE] = Tile("🔤", "選擇題", "A / B / C / D"),
                [MissionType.TEXT] = Tile("📝", "簡答題", "輸入文字回答"),
                [MissionType.CALC] = Tile("🧮", "計算題", "多頁計算紙"),
            };
            foreach (var t in tiles.Values) host.Children.Add(t);
            Exclusive(tiles.Values);
            (tiles.TryGetValue(checkedType ?? "", out var c) ? c : tiles[MissionType.DRAW]).IsChecked = true;
            return tiles;
        }

        public static string CheckedType(Dictionary<string, ToggleButton> tiles)
        {
            foreach (var kv in tiles) if (kv.Value.IsChecked == true) return kv.Key;
            return MissionType.DRAW;
        }
    }

    /// <summary>圓角標籤（對應 QLabel#chip）</summary>
    public class Chip : Border
    {
        readonly TextBlock tb;

        public Chip(string text = "", string bg = C.SURFACE, string border = C.LINE)
        {
            Background = C.B(bg);
            BorderBrush = C.B(border);
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(14);
            Padding = new Thickness(14, 6, 14, 6);
            VerticalAlignment = VerticalAlignment.Center;
            tb = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Child = tb;
        }

        public string Text { get => tb.Text; set => tb.Text = value; }
    }

    /// <summary>水平排列（可加入彈性空白，對應 QHBoxLayout）</summary>
    public class Row : Grid
    {
        readonly double spacing;

        public Row(double spacing = 10) { this.spacing = spacing; }

        public T Add<T>(T el, double star = 0) where T : UIElement
        {
            ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = star > 0 ? new GridLength(star, GridUnitType.Star) : GridLength.Auto
            });
            int i = ColumnDefinitions.Count - 1;
            if (Children.Count > 0 && el is FrameworkElement fe)
            {
                var m = fe.Margin;
                fe.Margin = new Thickness(m.Left + spacing, m.Top, m.Right, m.Bottom);
            }
            if (el is FrameworkElement f2 && f2.VerticalAlignment == VerticalAlignment.Stretch && !(el is Panel))
                f2.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(el, i);
            Children.Add(el);
            return el;
        }

        public void Stretch() => ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    /// <summary>垂直排列（對應 QVBoxLayout）</summary>
    public class Col : Grid
    {
        readonly double spacing;

        public Col(double spacing = 10) { this.spacing = spacing; }

        public T Add<T>(T el, double star = 0) where T : UIElement
        {
            RowDefinitions.Add(new RowDefinition
            {
                Height = star > 0 ? new GridLength(star, GridUnitType.Star) : GridLength.Auto
            });
            int i = RowDefinitions.Count - 1;
            if (Children.Count > 0 && el is FrameworkElement fe)
            {
                var m = fe.Margin;
                fe.Margin = new Thickness(m.Left, m.Top + spacing, m.Right, m.Bottom);
            }
            SetRow(el, i);
            Children.Add(el);
            return el;
        }

        public void Stretch() => RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
    }

    /// <summary>所有視窗的基底：Windows 11 底色、字型、依介面比例縮放。</summary>
    public class MacWindow : Window
    {
        readonly ScaleTransform st;
        readonly Border host;

        public MacWindow(string title, Window owner = null)
        {
            Title = title;
            Background = C.B(C.BG);
            FontFamily = Ui.Font;
            FontSize = 15;
            Foreground = C.B(C.INK);
            Icon = App.IconImage;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            if (owner != null && owner.IsVisible && new WindowInteropHelper(owner).Handle != IntPtr.Zero)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            st = new ScaleTransform(Ui.Scale, Ui.Scale);
            host = new Border { LayoutTransform = st };
            Content = host;
            SourceInitialized += (_, __) => Ui.StyleTitleBar(this);
        }

        protected UIElement Body { get => host.Child; set => host.Child = value; }

        public void ApplyScale()
        {
            st.ScaleX = st.ScaleY = Ui.Scale;
        }

        /// <summary>依介面比例設定視窗大小，但不超出螢幕可用範圍。</summary>
        protected void FitSize(double w, double h)
        {
            var wa = SystemParameters.WorkArea;
            Width = Math.Min(w * Ui.Scale, wa.Width * 0.94);
            Height = Math.Min(h * Ui.Scale, wa.Height * 0.92);
        }

        protected static Thickness Pad(double h, double v) => new Thickness(h, v, h, v);
    }

    /// <summary>Windows 11 風格的訊息視窗（取代 QMessageBox）</summary>
    public class Msg : MacWindow
    {
        bool result;

        Msg(Window owner, string title, string text, string icon, bool ask) : base(title, owner)
        {
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = owner == null;
            var v = new Col(18) { Margin = Pad(32, 26), MinWidth = 380, MaxWidth = 720 };
            var top = new Row(16);
            top.Add(Ui.Text(icon, 40));
            var t = Ui.Lbl(text, wrap: true);
            t.FontSize = 17;
            top.Add(t, 1);
            v.Add(top);
            var bottom = new Row(10);
            bottom.Stretch();
            if (ask)
            {
                var no = bottom.Add(Ui.Btn("取消", height: 54));
                no.MinWidth = 55;
                no.Click += (_, __) => Close();
                var yes = bottom.Add(Ui.Btn("確定", "lav", 54));
                yes.MinWidth = 55;
                yes.Click += (_, __) => { result = true; Close(); };
            }
            else
            {
                var ok = bottom.Add(Ui.Btn("確定", "lav", 54));
                ok.MinWidth = 55;
                ok.Click += (_, __) => { result = true; Close(); };
            }
            v.Add(bottom);
            Body = v;
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.Enter) { result = true; Close(); }
            };
            if (Owner == null) Topmost = true;
        }

        static bool Run(Window owner, string title, string text, string icon, bool ask)
        {
            var m = new Msg(owner, title, text, icon, ask);
            m.ShowDialog();
            return m.result;
        }

        public static void Info(Window owner, string title, string text) => Run(owner, title, text, "💡", false);
        public static void Warn(Window owner, string title, string text) => Run(owner, title, text, "⚠️", false);
        public static void Error(Window owner, string title, string text) => Run(owner, title, text, "❌", false);
        public static bool Ask(Window owner, string title, string text) => Run(owner, title, text, "❓", true);
    }

    /// <summary>依寬度自動換行的卡片格線（對應 ResponsiveGrid）</summary>
    public class CardGrid : Grid
    {
        readonly WrapPanel wrap;
        readonly TextBlock empty;
        public readonly ScrollViewer Scroll;

        public CardGrid(string emptyText)
        {
            wrap = new WrapPanel { Margin = new Thickness(4) };
            Scroll = new ScrollViewer
            {
                Content = wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            empty = Ui.Lbl(emptyText, "muted", true, TextAlignment.Center);
            empty.FontSize = 20;
            empty.Margin = new Thickness(60);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(Scroll);
            Children.Add(empty);
        }

        public int Count => wrap.Children.Count;

        public void Add(FrameworkElement w)
        {
            w.Margin = new Thickness(0, 0, 18, 18);
            wrap.Children.Add(w);
            empty.Visibility = Visibility.Collapsed;
        }

        public void Clear()
        {
            wrap.Children.Clear();
            empty.Visibility = Visibility.Visible;
        }
    }
}
