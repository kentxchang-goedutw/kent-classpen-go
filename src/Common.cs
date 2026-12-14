using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using D = System.Drawing;
using DI = System.Drawing.Imaging;
using WF = System.Windows.Forms;

namespace LanPen
{
    public static class MissionType
    {
        public const string NONE = "none", DRAW = "draw", CHOICE = "choice", TEXT = "text", CALC = "calc";

        public static readonly string[] VALID = { DRAW, CHOICE, TEXT, CALC };

        public static string Label(string t) => t switch
        {
            DRAW => "🎨 塗鴉題",
            CALC => "🧮 計算題",
            CHOICE => "🔤 選擇題",
            TEXT => "📝 簡答題",
            _ => "尚未出題",
        };
    }

    public static class Consts
    {
        public const string APP_TITLE = "螢幕畫筆 V7.0 · 區網互動版";
        public const int DEFAULT_PORT = 8000;
        public const double ONLINE_TIMEOUT = 6;   // 秒：超過此時間沒有輪詢即視為離線
        public const int MAX_BODY = 40 * 1024 * 1024;
        public const int MAX_CALC_PAGES = 20;

        public static readonly (string name, string hex)[] PEN_COLORS =
        {
            ("紅", "#E5484D"), ("橙", "#F08C2E"), ("黃", "#F5C518"), ("綠", "#2FA37A"), ("青", "#1BA3B8"),
            ("藍", "#3E7BFA"), ("紫", "#8E5CD9"), ("粉", "#EC6FA5"), ("黑", "#2B2B2B"), ("白", "#FFFFFF"),
        };

        public static readonly int[] PEN_SIZES = { 3, 6, 12, 24, 48 };

        /// <summary>可寫入資料的程式資料夾（exe 所在位置）。</summary>
        public static string AppDir => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

        public static double Now() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

        public static string SafeFilename(string name)
        {
            var s = new string(name.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-').ToArray()).Trim();
            return s.Length > 0 ? s : "student";
        }
    }

    /// <summary>設定存在登錄檔 HKCU\Software\PyLanPen\Config（與 Python 版相同位置，可沿用原設定）。</summary>
    public static class Settings
    {
        const string KEY = @"Software\PyLanPen\Config";

        public static string Get(string name, string def)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(KEY);
                return k?.GetValue(name)?.ToString() ?? def;
            }
            catch { return def; }
        }

        public static void Set(string name, object value)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(KEY);
                k.SetValue(name, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            }
            catch { }
        }

        public static double GetDouble(string name, double def) =>
            double.TryParse(Get(name, ""), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;

        public static int GetInt(string name, int def) => int.TryParse(Get(name, ""), out var v) ? v : def;
    }

    /// <summary>圖片轉換工具</summary>
    public static class Img
    {
        public static BitmapSource FromBytes(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.StreamSource = new MemoryStream(data);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        public static BitmapSource LoadFile(string path)
        {
            try { return FromBytes(File.ReadAllBytes(path)); }
            catch { return null; }
        }

        /// <summary>回傳 (bytes, 副檔名)</summary>
        public static (byte[] data, string ext) DecodeDataUri(string uri)
        {
            try
            {
                int i = uri.IndexOf(',');
                if (i < 0) return (null, null);
                string head = uri.Substring(0, i);
                string ext = head.Contains("png") ? "png" : "jpg";
                return (Convert.FromBase64String(uri.Substring(i + 1)), ext);
            }
            catch { return (null, null); }
        }

        public static BitmapSource FromDataUri(string uri) => FromBytes(DecodeDataUri(uri ?? "").data);

        public static byte[] ToJpeg(BitmapSource src, int maxSide = 1400, int quality = 90)
        {
            BitmapSource s = src;
            if (s.PixelWidth > maxSide || s.PixelHeight > maxSide)
            {
                double k = Math.Min((double)maxSide / s.PixelWidth, (double)maxSide / s.PixelHeight);
                s = new TransformedBitmap(s, new ScaleTransform(k, k));
            }
            s = new FormatConvertedBitmap(s, PixelFormats.Bgr24, null, 0);
            var enc = new JpegBitmapEncoder { QualityLevel = quality };
            enc.Frames.Add(BitmapFrame.Create(s));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }

        public static void SavePng(BitmapSource src, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var fs = File.Create(path);
            enc.Save(fs);
        }

        /// <summary>GDI+ 點陣圖 → WPF 圖片</summary>
        public static BitmapSource FromGdi(D.Bitmap bmp)
        {
            var rect = new D.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, DI.ImageLockMode.ReadOnly, DI.PixelFormat.Format32bppPArgb);
            try
            {
                var bs = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null,
                    data.Scan0, data.Stride * bmp.Height, data.Stride);
                bs.Freeze();
                return bs;
            }
            finally { bmp.UnlockBits(data); }
        }
    }

    /// <summary>螢幕與視窗位置（實體像素）</summary>
    public static class Native
    {
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(D.Point pt, uint flags);

        const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

        public static WF.Screen[] Screens => WF.Screen.AllScreens;

        public static double DpiScale(WF.Screen s)
        {
            try
            {
                var c = new D.Point(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2);
                var mon = MonitorFromPoint(c, 2);
                if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0) return dx / 96.0;
            }
            catch { }
            return 1.0;
        }

        /// <summary>以 1080p 為基準的介面比例；4K（實體高度 ≥ 2000）再放大，觸控大屏較易閱讀與點選。
        /// WPF 已自動套用 Windows 的縮放比例，這裡計算的是額外的倍數。</summary>
        public static double ScreenFactor(WF.Screen s)
        {
            double h = s.Bounds.Height;
            double f = Math.Max(1.0, h / DpiScale(s) / 1080.0);
            if (h >= 2000) f *= 1.25;
            return f;
        }

        public static WF.Screen ScreenOf(Window w)
        {
            var h = new WindowInteropHelper(w).Handle;
            return h != IntPtr.Zero ? WF.Screen.FromHandle(h) : WF.Screen.PrimaryScreen;
        }

        public static void SetBounds(Window w, D.Rectangle r)
        {
            var h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowPos(h, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        }

        public static void MoveTo(Window w, int x, int y)
        {
            var h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_NOZORDER | SWP_NOACTIVATE | 0x0001 /*NOSIZE*/);
        }

        /// <summary>視窗的實體像素範圍</summary>
        public static D.Rectangle PhysBounds(Window w)
        {
            var h = new WindowInteropHelper(w).Handle;
            GetWindowRect(h, out var r);
            return D.Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h, out RECT r);
    }
}
