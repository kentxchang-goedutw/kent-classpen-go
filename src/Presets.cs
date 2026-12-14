using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace LanPen
{
    public class PresetItem
    {
        public string Id, Title, Type, Image, Created;

        public JsonObject ToJson() => new()
        {
            ["id"] = Id, ["title"] = Title, ["type"] = Type, ["image"] = Image, ["created"] = Created,
        };
    }

    /// <summary>題庫資料：題庫/presets.json + 題庫/images/*.png（截圖原檔），格式與 Python 版相同。</summary>
    public class PresetStore
    {
        public const string ZIP_FORMAT = "screen-pen-lan-presets";
        public readonly string Root, ImgDir, IndexPath;
        public List<PresetItem> Items = new();

        static readonly JsonSerializerOptions Opt = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public PresetStore(string root)
        {
            Root = root;
            ImgDir = Path.Combine(root, "images");
            IndexPath = Path.Combine(root, "presets.json");
            Load();
        }

        static string S(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        public void Load()
        {
            Items = new List<PresetItem>();
            try
            {
                var data = JsonNode.Parse(File.ReadAllText(IndexPath, Encoding.UTF8)) as JsonObject;
                if (data?["items"] is not JsonArray arr) return;
                foreach (var n in arr.OfType<JsonObject>())
                {
                    var it = new PresetItem
                    {
                        Id = S(n["id"]), Title = S(n["title"]) ?? "", Type = S(n["type"]),
                        Image = S(n["image"]), Created = S(n["created"]) ?? "",
                    };
                    if (it.Id != null && it.Image != null && MissionType.VALID.Contains(it.Type) && File.Exists(ImagePath(it)))
                        Items.Add(it);
                }
            }
            catch { }
        }

        string IndexJson() => new JsonObject
        {
            ["format"] = ZIP_FORMAT,
            ["version"] = 1,
            ["items"] = new JsonArray(Items.Select(i => (JsonNode)i.ToJson()).ToArray()),
        }.ToJsonString(Opt);

        public void Save()
        {
            Directory.CreateDirectory(Root);
            var tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, IndexJson(), new UTF8Encoding(false));
            File.Move(tmp, IndexPath, true);
        }

        public string ImagePath(PresetItem it) => Path.Combine(ImgDir, it.Image);

        public BitmapSource Pixmap(PresetItem it) => Img.LoadFile(ImagePath(it));

        public PresetItem Get(string pid) => Items.FirstOrDefault(i => i.Id == pid);

        static string CleanTitle(string t)
        {
            t = (t ?? "").Trim();
            if (t.Length > 40) t = t.Substring(0, 40);
            return t.Length > 0 ? t : "未命名題目";
        }

        PresetItem NewItem(string title, string type)
        {
            string pid = Guid.NewGuid().ToString("N").Substring(0, 12);
            return new PresetItem
            {
                Id = pid, Title = CleanTitle(title), Type = type, Image = pid + ".png",
                Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            };
        }

        public PresetItem Add(BitmapSource pm, string type, string title)
        {
            Directory.CreateDirectory(ImgDir);
            var it = NewItem(title, type);
            Img.SavePng(pm, ImagePath(it));
            Items.Add(it);
            Save();
            return it;
        }

        public void Update(string pid, string title, string type)
        {
            var it = Get(pid);
            if (it == null) return;
            it.Title = CleanTitle(title);
            it.Type = type;
            Save();
        }

        public void Delete(string pid)
        {
            var it = Get(pid);
            if (it == null) return;
            try { File.Delete(ImagePath(it)); } catch { }
            Items.Remove(it);
            Save();
        }

        public void Move(string pid, int delta)
        {
            var it = Get(pid);
            if (it == null) return;
            int i = Items.IndexOf(it), j = Math.Max(0, Math.Min(Items.Count - 1, i + delta));
            if (i == j) return;
            Items.RemoveAt(i);
            Items.Insert(j, it);
            Save();
        }

        public int ExportZip(string path)
        {
            if (File.Exists(path)) File.Delete(path);
            using var zf = ZipFile.Open(path, ZipArchiveMode.Create, Encoding.UTF8);
            var e = zf.CreateEntry("presets.json", CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(IndexJson());
            foreach (var it in Items)
                zf.CreateEntryFromFile(ImagePath(it), "images/" + it.Image, CompressionLevel.Optimal);
            return Items.Count;
        }

        /// <summary>匯入 ZIP，回傳 (成功筆數, 略過筆數)。每筆給新的 id，不會覆蓋既有題目。</summary>
        public (int added, int skipped) ImportZip(string path)
        {
            int added = 0, skipped = 0;
            Directory.CreateDirectory(ImgDir);
            using var zf = ZipFile.Open(path, ZipArchiveMode.Read, Encoding.UTF8);
            var metaEntry = zf.GetEntry("presets.json")
                ?? throw new InvalidDataException("ZIP 內找不到 presets.json，這不是題庫匯出檔。");
            JsonObject meta;
            using (var r = new StreamReader(metaEntry.Open(), Encoding.UTF8))
                meta = JsonNode.Parse(r.ReadToEnd()) as JsonObject;
            var items = meta?["items"] as JsonArray ?? new JsonArray();
            foreach (var n in items)
            {
                try
                {
                    var src = (JsonObject)n;
                    string type = S(src["type"]);
                    if (!MissionType.VALID.Contains(type)) throw new Exception("bad type");
                    var entry = zf.GetEntry("images/" + S(src["image"])) ?? throw new Exception("no image");
                    byte[] data;
                    using (var ms = new MemoryStream())
                    {
                        using (var es = entry.Open()) es.CopyTo(ms);
                        data = ms.ToArray();
                    }
                    var img = Img.FromBytes(data) ?? throw new Exception("bad image");
                    var it = NewItem(S(src["title"]) ?? "", type);
                    Img.SavePng(img, ImagePath(it));
                    string created = S(src["created"]);
                    if (!string.IsNullOrEmpty(created)) it.Created = created.Length > 16 ? created.Substring(0, 16) : created;
                    Items.Add(it);
                    added++;
                }
                catch { skipped++; }
            }
            Save();
            return (added, skipped);
        }
    }
}
