using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LanPen
{
    public partial class App : Application
    {
        public static ImageSource IconImage { get; private set; }

        public static byte[] Resource(string name)
        {
            using var s = typeof(App).Assembly.GetManifestResourceStream(name);
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (_, ev) =>
            {
                ev.Handled = true;
                try { Msg.Error(null, "錯誤", ev.Exception.Message); } catch { }
            };
            try
            {
                var ico = Resource("app_icon.ico");
                if (ico != null)
                {
                    var dec = new IconBitmapDecoder(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    BitmapFrame best = dec.Frames[0];
                    foreach (var f in dec.Frames) if (f.PixelWidth > best.PixelWidth) best = f;
                    best.Freeze();
                    IconImage = best;
                }
            }
            catch { }
            var panel = new ControlPanel();
            MainWindow = panel;
            panel.Show();
        }
    }
}
