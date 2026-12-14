using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace LanPen
{
    public class Answer
    {
        public string Key, Sid, Name, Type, Content;
        public long Timestamp;
        public int Version;
        public JsonObject Replay;          // 繪圖重播用的筆畫路徑
        public List<string> Pages;         // 計算題每一頁（各自完整解析度）
        public List<bool> Empty;
    }

    public class Student
    {
        public string Sid, Name;
        public double Joined, LastSeen;
        public bool Online, Answered;

        public Student Copy() => (Student)MemberwiseClone();
    }

    /// <summary>區網伺服器（取代 Firebase）：在本機提供學生網頁與 API，並在 UI 執行緒發出事件。</summary>
    public class ClassroomServer
    {
        readonly object lk = new();
        readonly Dispatcher ui;
        public readonly string Session = Guid.NewGuid().ToString("N").Substring(0, 10);
        public int Version { get; private set; }
        public string MissionTypeNow { get; private set; } = MissionType.NONE;
        byte[] missionJpeg;
        bool paused, retry;
        readonly Dictionary<string, Student> students = new();
        readonly Dictionary<string, Answer> answers = new();
        TcpListener listener;
        byte[] page;
        public int Port { get; private set; }

        public event Action<Answer> AnswerReceived;
        public event Action<Student> StudentJoined;
        public event Action<int, string, bool> MissionChanged;   // version, type, retry
        public event Action<bool> PausedChanged;

        static readonly JsonSerializerOptions JsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public ClassroomServer(Dispatcher dispatcher)
        {
            ui = dispatcher;
        }

        void Raise(Action a)
        {
            if (ui.CheckAccess()) a();
            else ui.BeginInvoke(a);
        }

        // ----- 生命週期 -----
        public (bool ok, string info) Start(int port)
        {
            string lastErr = null;
            for (int p = port; p < port + 20; p++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Any, p) { ExclusiveAddressUse = true };
                    l.Start(128);
                    listener = l;
                    Port = p;
                    new Thread(AcceptLoop) { IsBackground = true, Name = "lan-accept" }.Start();
                    return (true, p.ToString());
                }
                catch (Exception e) { lastErr = e.Message; }
            }
            return (false, lastErr);
        }

        public void Stop()
        {
            try { listener?.Stop(); } catch { }
            listener = null;
        }

        public bool Running => listener != null;

        public List<string> Urls() => GetLanIps().Select(ip => $"http://{ip}:{Port}/").ToList();

        public static List<string> GetLanIps()
        {
            var ips = new List<string>();
            try
            {
                using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.Connect("10.255.255.255", 1);  // 不會真的送出封包，只用來找出預設網卡
                ips.Add(((IPEndPoint)s.LocalEndPoint).Address.ToString());
            }
            catch { }
            try
            {
                foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = a.ToString();
                    if (!ips.Contains(ip)) ips.Add(ip);
                }
            }
            catch { }
            ips = ips.Where(ip => !ip.StartsWith("127.") && ip != "0.0.0.0").ToList();
            // 將 APIPA (169.254.x.x) 排在最後
            ips = ips.OrderBy(ip => ip.StartsWith("169.254.") ? 1 : 0).ToList();
            return ips.Count > 0 ? ips : new List<string> { "127.0.0.1" };
        }

        // ----- HTTP -----
        void AcceptLoop()
        {
            var l = listener;
            while (l != null)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch { return; }
                _ = Task.Run(() => HandleClient(c));
            }
        }

        static int IndexOfHeaderEnd(byte[] b, int len)
        {
            for (int i = 3; i < len; i++)
                if (b[i - 3] == 13 && b[i - 2] == 10 && b[i - 1] == 13 && b[i] == 10) return i - 3;
            return -1;
        }

        static async Task<int> ReadAsync(NetworkStream ns, byte[] buf, int off, int count, int timeoutMs)
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            try { return await ns.ReadAsync(buf.AsMemory(off, count), cts.Token); }
            catch { return 0; }
        }

        async Task HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var ns = client.GetStream();
                    byte[] buf = new byte[16384];
                    int len = 0;
                    while (true)
                    {
                        int he;
                        while ((he = IndexOfHeaderEnd(buf, len)) < 0)
                        {
                            if (len == buf.Length)
                            {
                                if (buf.Length >= 65536) return;
                                Array.Resize(ref buf, buf.Length * 2);
                            }
                            int n = await ReadAsync(ns, buf, len, buf.Length - len, 60000);
                            if (n <= 0) return;
                            len += n;
                        }
                        var lines = Encoding.Latin1.GetString(buf, 0, he).Split("\r\n");
                        var first = lines[0].Split(' ');
                        if (first.Length < 3) return;
                        string method = first[0].ToUpperInvariant(), target = first[1], ver = first[2];
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        for (int i = 1; i < lines.Length; i++)
                        {
                            int c = lines[i].IndexOf(':');
                            if (c > 0) headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
                        }
                        long cl = 0;
                        if (headers.TryGetValue("Content-Length", out var cls)) long.TryParse(cls, out cl);
                        int bodyStart = he + 4;
                        if (cl > Consts.MAX_BODY)
                        {
                            await Write(ns, method, 413, Json(new JsonObject { ["error"] = "資料太大" }),
                                "application/json; charset=utf-8", false);
                            return;
                        }
                        byte[] body = new byte[cl];
                        int have = Math.Min(len - bodyStart, (int)cl);
                        Array.Copy(buf, bodyStart, body, 0, have);
                        while (have < cl)
                        {
                            int n = await ReadAsync(ns, body, have, (int)cl - have, 60000);
                            if (n <= 0) return;
                            have += n;
                        }
                        int used = bodyStart + (int)Math.Min(cl, len - bodyStart);
                        int rest = len - used;
                        if (rest > 0) Array.Copy(buf, used, buf, 0, rest);
                        len = Math.Max(0, rest);

                        headers.TryGetValue("Connection", out var conn);
                        bool keep = ver == "HTTP/1.1"
                            ? !string.Equals(conn, "close", StringComparison.OrdinalIgnoreCase)
                            : string.Equals(conn, "keep-alive", StringComparison.OrdinalIgnoreCase);

                        var (code, data, ctype) = Route(method, target, body);
                        await Write(ns, method, code, data, ctype, keep);
                        if (!keep) return;
                    }
                }
                catch { }
            }
        }

        static async Task Write(NetworkStream ns, string method, int code, byte[] body, string ctype, bool keep)
        {
            string reason = code switch
            {
                200 => "OK", 400 => "Bad Request", 404 => "Not Found", 409 => "Conflict",
                413 => "Payload Too Large", 423 => "Locked", _ => "Error",
            };
            var head = $"HTTP/1.1 {code} {reason}\r\nServer: ClassroomLAN/7.0\r\nContent-Type: {ctype}\r\n" +
                       $"Content-Length: {body.Length}\r\nCache-Control: no-store, no-cache, must-revalidate\r\n" +
                       $"Connection: {(keep ? "keep-alive" : "close")}\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            await ns.WriteAsync(hb);
            if (method != "HEAD") await ns.WriteAsync(body);
            await ns.FlushAsync();
        }

        static byte[] Json(JsonNode o) => Encoding.UTF8.GetBytes(o.ToJsonString(JsonOpt));

        static Dictionary<string, string> ParseQuery(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int i = part.IndexOf('=');
                string k = i < 0 ? part : part.Substring(0, i), v = i < 0 ? "" : part.Substring(i + 1);
                k = Uri.UnescapeDataString(k.Replace('+', ' '));
                if (!d.ContainsKey(k)) d[k] = Uri.UnescapeDataString(v.Replace('+', ' '));
            }
            return d;
        }

        (int, byte[], string) Route(string method, string target, byte[] body)
        {
            const string J = "application/json; charset=utf-8";
            int qi = target.IndexOf('?');
            string path = qi < 0 ? target : target.Substring(0, qi);
            var q = ParseQuery(qi < 0 ? "" : target.Substring(qi + 1));
            if (method == "GET" || method == "HEAD")
            {
                if (path == "/" || path == "/index.html")
                    return (200, StudentPage(), "text/html; charset=utf-8");
                if (path == "/api/poll")
                    return (200, Json(Poll(q.TryGetValue("sid", out var sid) ? sid : "")), J);
                if (path == "/api/mission_image")
                {
                    byte[] img;
                    lock (lk) img = missionJpeg;
                    return img != null ? (200, img, "image/jpeg") : (404, Json(new JsonObject { ["error"] = "no image" }), J);
                }
                if (path == "/favicon.ico")
                {
                    var ico = App.Resource("app_icon.ico");
                    return ico != null ? (200, ico, "image/x-icon") : (404, Array.Empty<byte>(), "text/plain");
                }
                return (404, Json(new JsonObject { ["error"] = "not found" }), J);
            }
            if (method == "POST")
            {
                JsonObject data;
                try
                {
                    var json = new UTF8Encoding(false, true).GetString(body);  // 不合法的 UTF-8 直接視為格式錯誤
                    data = (body.Length == 0 ? new JsonObject() : JsonNode.Parse(json)) as JsonObject;
                    if (data == null) throw new FormatException("bad payload");
                }
                catch
                {
                    return (400, Json(new JsonObject { ["error"] = "格式錯誤" }), J);
                }
                (int code, JsonObject obj) r = path switch
                {
                    "/api/join" => Join(data),
                    "/api/answer" => Submit(data),
                    _ => (404, new JsonObject { ["error"] = "not found" }),
                };
                return (r.code, Json(r.obj), J);
            }
            return (404, Json(new JsonObject { ["error"] = "not found" }), J);
        }

        // ----- 給 HTTP 執行緒呼叫 -----
        byte[] StudentPage()
        {
            page ??= App.Resource("index_lan.html") ?? Encoding.UTF8.GetBytes("<h1>找不到學生端網頁 index_lan.html</h1>");
            return page;
        }

        static string Str(JsonNode n)
        {
            if (n == null) return "";
            if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s;
            return n.ToJsonString();
        }

        static string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) : s;

        static bool Truthy(JsonNode n)
        {
            if (n == null) return false;
            if (n is JsonValue v)
            {
                if (v.TryGetValue<bool>(out var b)) return b;
                if (v.TryGetValue<double>(out var d)) return d != 0;
                if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            }
            if (n is JsonArray a) return a.Count > 0;
            if (n is JsonObject o) return o.Count > 0;
            return true;
        }

        JsonObject Poll(string sid)
        {
            lock (lk)
            {
                students.TryGetValue(sid, out var st);
                if (st != null) st.LastSeen = Consts.Now();
                return new JsonObject
                {
                    ["session"] = Session,
                    ["version"] = Version,
                    ["type"] = MissionTypeNow,
                    ["has_image"] = missionJpeg != null,
                    ["known"] = st != null,
                    ["paused"] = paused,
                    ["retry"] = retry,
                };
            }
        }

        (int, JsonObject) Join(JsonObject data)
        {
            string sid = Cut(Str(data["sid"]), 64);
            string name = Cut(Str(data["name"]).Trim(), 20);
            if (sid.Length == 0 || name.Length == 0) return (400, new JsonObject { ["error"] = "缺少姓名" });
            double now = Consts.Now();
            Student info;
            lock (lk)
            {
                if (!students.TryGetValue(sid, out var st))
                {
                    st = new Student { Sid = sid, Joined = now };
                    students[sid] = st;
                }
                st.Name = name;
                st.LastSeen = now;
                info = st.Copy();
            }
            Raise(() => StudentJoined?.Invoke(info));
            return (200, new JsonObject { ["ok"] = true, ["session"] = Session });
        }

        (int, JsonObject) Submit(JsonObject data)
        {
            string sid = Cut(Str(data["sid"]), 64);
            string name = Cut(Str(data["name"]).Trim(), 20);
            if (name.Length == 0) name = "匿名";
            string atype = data["type"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : null;
            string content = data["content"] is JsonValue cv && cv.TryGetValue<string>(out var cs) ? cs : null;
            Answer ans;
            lock (lk)
            {
                bool sameVersion = data["version"] is JsonValue vv && vv.TryGetValue<double>(out var ver) && ver == Version;
                if (!sameVersion || atype != MissionTypeNow) return (409, new JsonObject { ["error"] = "題目已更新" });
                if (paused) return (423, new JsonObject { ["error"] = "老師已暫停作答" });
                if (string.IsNullOrEmpty(content)) return (400, new JsonObject { ["error"] = "沒有內容" });
                if ((atype == MissionType.DRAW || atype == MissionType.CALC) && !content.StartsWith("data:image/"))
                    return (400, new JsonObject { ["error"] = "圖片格式錯誤" });
                List<string> pages = null;
                if (atype == MissionType.CALC)
                {
                    if (data["pages"] is JsonArray pa && pa.Count >= 1 && pa.Count <= Consts.MAX_CALC_PAGES &&
                        pa.All(pg => pg is JsonValue pv && pv.TryGetValue<string>(out var s) && s.StartsWith("data:image/")))
                        pages = pa.Select(pg => pg.GetValue<string>()).ToList();
                    else
                        return (400, new JsonObject { ["error"] = "計算紙資料不完整" });
                }
                if (atype == MissionType.CHOICE && !(content is "A" or "B" or "C" or "D"))
                    return (400, new JsonObject { ["error"] = "選項錯誤" });
                if (atype == MissionType.TEXT) content = Cut(content.Trim(), 300);
                ans = new Answer
                {
                    Key = sid, Sid = sid, Name = name, Type = atype, Content = content,
                    Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Version = Version,
                };
                if (atype == MissionType.DRAW && data["replay"] is JsonObject rp && rp["strokes"] is JsonArray)
                {
                    data.Remove("replay");
                    ans.Replay = rp;
                }
                if (atype == MissionType.CALC)
                {
                    ans.Pages = pages;
                    int n = pages.Count;
                    ans.Empty = data["empty"] is JsonArray ea && ea.Count == n
                        ? ea.Select(Truthy).ToList()
                        : Enumerable.Repeat(false, n).ToList();
                }
                answers[sid] = ans;
                if (students.TryGetValue(sid, out var st))
                {
                    st.Name = name;
                    st.LastSeen = Consts.Now();
                }
            }
            Raise(() => AnswerReceived?.Invoke(ans));
            return (200, new JsonObject { ["ok"] = true });
        }

        // ----- 給主程式呼叫（UI 執行緒）-----
        public byte[] MissionImage()
        {
            lock (lk) return missionJpeg;
        }

        public void SendMission(string mType, byte[] jpeg, bool isRetry = false)
        {
            int v;
            lock (lk)
            {
                Version++;
                MissionTypeNow = mType;
                missionJpeg = jpeg;
                paused = false;
                retry = isRetry;
                answers.Clear();
                v = Version;
            }
            Raise(() =>
            {
                MissionChanged?.Invoke(v, mType, isRetry);
                PausedChanged?.Invoke(false);
            });
        }

        /// <summary>同一張截圖、同一題型重新作答，清空原作答紀錄。</summary>
        public bool RestartMission()
        {
            string t;
            byte[] j;
            lock (lk) { t = MissionTypeNow; j = missionJpeg; }
            if (t == MissionType.NONE) return false;
            SendMission(t, j, true);
            return true;
        }

        public void SetPaused(bool p)
        {
            bool changed;
            lock (lk)
            {
                if (MissionTypeNow == MissionType.NONE) p = false;
                changed = paused != p;
                paused = p;
            }
            if (changed) Raise(() => PausedChanged?.Invoke(p));
        }

        public void ClearMission() => SendMission(MissionType.NONE, null);

        public List<Student> SnapshotStudents()
        {
            double now = Consts.Now();
            lock (lk)
            {
                var list = students.Values.Select(s =>
                {
                    var d = s.Copy();
                    d.Online = now - s.LastSeen < Consts.ONLINE_TIMEOUT;
                    d.Answered = answers.ContainsKey(s.Sid);
                    return d;
                }).ToList();
                return list.OrderBy(d => d.Joined).ToList();
            }
        }

        public List<Answer> SnapshotAnswers()
        {
            lock (lk) return answers.Values.OrderBy(a => a.Timestamp).ToList();
        }

        public int OnlineCount() => SnapshotStudents().Count(s => s.Online);

        public void RemoveOfflineStudents()
        {
            double now = Consts.Now();
            lock (lk)
            {
                foreach (var sid in students.Where(kv => now - kv.Value.LastSeen >= Consts.ONLINE_TIMEOUT)
                                            .Select(kv => kv.Key).ToList())
                    students.Remove(sid);
            }
        }
    }
}
