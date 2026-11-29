// Alfa Baiak - Updater del cliente Tradicional 8.60 (v3)
// El cliente real conserva su nombre Tibia.exe dentro de la carpeta oculta "cliente"
// (junto a Tibia.dat/.spr/.pic y ddraw.dll), asi ElfBot y otros bots lo siguen viendo igual.
// Este lanzador es el unico .exe visible. Compatible con C# 5 / .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Alfa Baiak")]
[assembly: System.Reflection.AssemblyProduct("Alfa Baiak Updater")]
[assembly: System.Reflection.AssemblyVersion("3.0.0.0")]

namespace AlfaBaiak
{
    class RemoteFile { public string name; public string path; public bool self; public long size; public string sha256; public string url; }

    class UpdaterForm : Form
    {
        const string ManifestUrl = "https://test-baiak.online/updater/tradicional3.php";
        const string ClientDir = "cliente";
        const string GameExe = "Tibia.exe";

        readonly string root;
        readonly string cachePath;
        readonly string selfPath;
        Dictionary<string, string[]> cache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        volatile bool closing;
        volatile bool cancelled;

        string status = "Checking for updates";
        int percent = 0;
        bool hoverCancel, pressCancel;
        Rectangle titleRect, barRect, cancelRect;
        Point dragStart; bool dragging;

        static readonly Color cBack = Color.FromArgb(62, 62, 62);
        static readonly Color cBack2 = Color.FromArgb(54, 54, 54);
        static readonly Color cTitle = Color.FromArgb(44, 44, 44);
        static readonly Color cLight = Color.FromArgb(112, 112, 112);
        static readonly Color cDark = Color.FromArgb(24, 24, 24);
        static readonly Color cText = Color.FromArgb(223, 223, 223);
        readonly Font fTitle = new Font("Verdana", 9f, FontStyle.Bold);
        readonly Font fText = new Font("Verdana", 8.25f, FontStyle.Bold);

        public UpdaterForm()
        {
            root = AppDomain.CurrentDomain.BaseDirectory;
            cachePath = Path.Combine(root, "alfabaiak-update.cache");
            selfPath = Application.ExecutablePath;

            Text = "Alfa Baiak - Updater";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(380, 122);
            BackColor = cBack;
            DoubleBuffered = true;
            ShowInTaskbar = true;
            try
            {
                string exe = Path.Combine(Path.Combine(root, ClientDir), GameExe);
                if (!File.Exists(exe)) exe = selfPath;
                Icon = Icon.ExtractAssociatedIcon(exe);
            }
            catch { }

            titleRect = new Rectangle(3, 3, ClientSize.Width - 6, 22);
            barRect = new Rectangle(22, 58, ClientSize.Width - 44, 14);
            cancelRect = new Rectangle((ClientSize.Width - 136) / 2, 84, 136, 22);

            MouseMove += OnMove;
            MouseDown += OnDown;
            MouseUp += OnUp;
            MouseLeave += delegate { if (hoverCancel) { hoverCancel = false; Invalidate(cancelRect); } };
            FormClosing += delegate { closing = true; };
            Shown += delegate { new Thread(Work) { IsBackground = true }.Start(); };
        }

        // ---------- dibujo estilo Tibia ----------
        static void Bevel(Graphics g, Rectangle r, Color tl, Color br)
        {
            using (Pen a = new Pen(tl)) using (Pen b = new Pen(br))
            {
                g.DrawLine(a, r.Left, r.Top, r.Right - 1, r.Top);
                g.DrawLine(a, r.Left, r.Top, r.Left, r.Bottom - 1);
                g.DrawLine(b, r.Left, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
                g.DrawLine(b, r.Right - 1, r.Top, r.Right - 1, r.Bottom - 1);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle all = ClientRectangle;
            using (LinearGradientBrush bg = new LinearGradientBrush(all, cBack, cBack2, 90f)) g.FillRectangle(bg, all);
            Bevel(g, all, cLight, cDark);
            Bevel(g, Rectangle.Inflate(all, -1, -1), Color.FromArgb(86, 86, 86), Color.FromArgb(36, 36, 36));

            using (LinearGradientBrush tb = new LinearGradientBrush(titleRect, Color.FromArgb(58, 58, 58), cTitle, 90f)) g.FillRectangle(tb, titleRect);
            Bevel(g, titleRect, Color.FromArgb(30, 30, 30), Color.FromArgb(90, 90, 90));
            TextRenderer.DrawText(g, "Updater", fTitle, titleRect, cText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            Rectangle sr = new Rectangle(10, 32, ClientSize.Width - 20, 20);
            TextRenderer.DrawText(g, status, fText, sr, cText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            // barra
            Rectangle br = barRect;
            using (SolidBrush bb = new SolidBrush(Color.FromArgb(20, 20, 30))) g.FillRectangle(bb, br);
            Bevel(g, br, cDark, cLight);
            int w = (int)((br.Width - 2) * (percent / 100.0));
            if (w > 0)
            {
                Rectangle fill = new Rectangle(br.Left + 1, br.Top + 1, w, br.Height - 2);
                using (LinearGradientBrush fb = new LinearGradientBrush(fill, Color.FromArgb(78, 78, 236), Color.FromArgb(22, 22, 150), 90f))
                    g.FillRectangle(fb, fill);
                using (Pen hl = new Pen(Color.FromArgb(120, 120, 255)))
                    g.DrawLine(hl, fill.Left, fill.Top, fill.Right - 1, fill.Top);
            }

            // boton Cancel
            Rectangle cr = cancelRect;
            Color top = pressCancel ? Color.FromArgb(48, 48, 48) : (hoverCancel ? Color.FromArgb(92, 92, 92) : Color.FromArgb(78, 78, 78));
            Color bot = pressCancel ? Color.FromArgb(60, 60, 60) : (hoverCancel ? Color.FromArgb(70, 70, 70) : Color.FromArgb(56, 56, 56));
            using (LinearGradientBrush cb = new LinearGradientBrush(cr, top, bot, 90f)) g.FillRectangle(cb, cr);
            using (Pen dp = new Pen(cDark)) g.DrawRectangle(dp, cr.Left, cr.Top, cr.Width - 1, cr.Height - 1);
            Rectangle inner = Rectangle.Inflate(cr, -1, -1);
            if (pressCancel) Bevel(g, inner, Color.FromArgb(36, 36, 36), Color.FromArgb(96, 96, 96));
            else Bevel(g, inner, Color.FromArgb(118, 118, 118), Color.FromArgb(40, 40, 40));
            Rectangle tr = cr; if (pressCancel) tr.Offset(1, 1);
            TextRenderer.DrawText(g, "Cancel", fText, tr, cText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (dragging) { Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y); return; }
            bool h = cancelRect.Contains(e.Location);
            if (h != hoverCancel) { hoverCancel = h; Invalidate(cancelRect); }
        }
        void OnDown(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (cancelRect.Contains(e.Location)) { pressCancel = true; Invalidate(cancelRect); }
            else if (titleRect.Contains(e.Location)) { dragging = true; dragStart = e.Location; }
        }
        void OnUp(object s, MouseEventArgs e)
        {
            dragging = false;
            if (pressCancel)
            {
                pressCancel = false; Invalidate(cancelRect);
                if (cancelRect.Contains(e.Location)) { cancelled = true; Close(); }
            }
        }

        void UI(Action a) { if (closing || IsDisposed) return; try { BeginInvoke(a); } catch { } }
        void SetStatus(string s) { UI(delegate { status = s; Invalidate(); }); }
        void SetBar(int v) { UI(delegate { int n = Math.Max(0, Math.Min(100, v)); if (n != percent) { percent = n; Invalidate(barRect); } }); }
        static string Mb(long b) { return (b / 1048576.0).ToString("0.0") + " MB"; }
        void Fail(string msg)
        {
            UI(delegate
            {
                MessageBox.Show(this, msg, "Alfa Baiak", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                StartGame();
            });
        }

        // ---------- cache de hashes ----------
        void LoadCache()
        {
            try
            {
                if (!File.Exists(cachePath)) return;
                foreach (string l in File.ReadAllLines(cachePath))
                {
                    string[] p = l.Split('|');
                    if (p.Length == 4) cache[p[0]] = p;
                }
            }
            catch { }
        }
        void SaveCache()
        {
            try
            {
                List<string> lines = new List<string>();
                foreach (string[] p in cache.Values) lines.Add(string.Join("|", p));
                if (File.Exists(cachePath)) File.SetAttributes(cachePath, FileAttributes.Normal);
                File.WriteAllLines(cachePath, lines.ToArray());
                File.SetAttributes(cachePath, FileAttributes.Hidden);
            }
            catch { }
        }
        void Remember(string key, string path, string hash)
        {
            FileInfo fi = new FileInfo(path);
            cache[key] = new string[] { key, fi.Length.ToString(), fi.LastWriteTimeUtc.Ticks.ToString(), hash };
        }

        string HashFile(string path, bool showBar)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            {
                byte[] buf = new byte[1 << 20];
                long total = Math.Max(1, fs.Length), done = 0;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    if (closing) throw new OperationCanceledException();
                    sha.TransformBlock(buf, 0, n, null, 0);
                    done += n;
                    if (showBar) SetBar((int)(100 * done / total));
                }
                sha.TransformFinalBlock(buf, 0, 0);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in sha.Hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        string LocalHash(string key, string path)
        {
            if (!File.Exists(path)) return null;
            FileInfo fi = new FileInfo(path);
            string[] c;
            if (cache.TryGetValue(key, out c) && c[1] == fi.Length.ToString() && c[2] == fi.LastWriteTimeUtc.Ticks.ToString())
                return c[3];
            SetStatus("Checking " + Path.GetFileName(path));
            string h = HashFile(path, true);
            Remember(key, path, h);
            return h;
        }

        static void ForceDelete(string p)
        {
            if (!File.Exists(p)) return;
            File.SetAttributes(p, FileAttributes.Normal);
            File.Delete(p);
        }

        void Download(RemoteFile f, string tmp, long doneBefore, long totalBytes)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(f.url);
            req.UserAgent = "AlfaBaiakUpdater/3";
            req.Timeout = 30000; req.ReadWriteTimeout = 60000;
            using (WebResponse resp = req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream o = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                byte[] buf = new byte[1 << 16];
                long got = 0; int n; int tick = Environment.TickCount;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (closing) throw new OperationCanceledException();
                    o.Write(buf, 0, n); got += n;
                    int now = Environment.TickCount;
                    if (now - tick >= 200 || got == f.size)
                    {
                        tick = now;
                        SetBar((int)(100 * (doneBefore + got) / Math.Max(1, totalBytes)));
                        SetStatus("Downloading " + f.name + " (" + Mb(got) + " / " + Mb(f.size) + ")");
                    }
                }
            }
        }

        // Migracion desde v2 (Tibia-cliente.exe y archivos sueltos en la raiz): mueve en vez de volver a bajar
        void TryMigrate(RemoteFile f)
        {
            if (f.self || File.Exists(f.path)) return;
            string src = string.Equals(f.name, GameExe, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(root, "Tibia-cliente.exe")
                : Path.Combine(root, f.name);
            try
            {
                if (!File.Exists(src)) return;
                if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(selfPath), StringComparison.OrdinalIgnoreCase)) return;
                SetStatus("Checking " + Path.GetFileName(src));
                if (HashFile(src, true) != f.sha256) return;
                File.SetAttributes(src, FileAttributes.Normal);
                File.Move(src, f.path);
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        void Work()
        {
            List<string> errors = new List<string>();
            try
            {
                try { ForceDelete(selfPath + ".old"); } catch { }
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                string clientDir = Path.Combine(root, ClientDir);
                Directory.CreateDirectory(clientDir);
                try { File.SetAttributes(clientDir, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System); } catch { }
                LoadCache();

                string json;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "AlfaBaiakUpdater/3");
                    wc.Encoding = Encoding.UTF8;
                    json = wc.DownloadString(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> m = js.Deserialize<Dictionary<string, object>>(json);
                List<RemoteFile> files = new List<RemoteFile>();
                foreach (object o in (System.Collections.ArrayList)m["files"])
                {
                    Dictionary<string, object> d = (Dictionary<string, object>)o;
                    RemoteFile f = new RemoteFile();
                    f.name = Convert.ToString(d["name"]);
                    f.self = d.ContainsKey("self") && Convert.ToBoolean(d["self"]);
                    f.size = Convert.ToInt64(d["size"]);
                    f.sha256 = Convert.ToString(d["sha256"]).ToUpperInvariant();
                    f.url = Convert.ToString(d["url"]);
                    if (f.name.IndexOfAny(new char[] { '/', '\\', ':' }) >= 0 || f.name.StartsWith(".")) continue;
                    f.path = f.self ? selfPath : Path.Combine(clientDir, f.name);
                    files.Add(f);
                }

                List<RemoteFile> todo = new List<RemoteFile>();
                foreach (RemoteFile f in files)
                {
                    if (closing) return;
                    TryMigrate(f);
                    string key = f.self ? "@self" : ClientDir + "/" + f.name;
                    if (LocalHash(key, f.path) != f.sha256) todo.Add(f);
                }
                SaveCache();

                long total = 0; foreach (RemoteFile f in todo) total += f.size;
                long done = 0;
                foreach (RemoteFile f in todo)
                {
                    string tmp = f.path + ".download";
                    try
                    {
                        Download(f, tmp, done, total);
                        SetStatus("Verifying " + f.name);
                        string h = HashFile(tmp, false);
                        if (h != f.sha256) throw new Exception("checksum mismatch");
                        if (f.self)
                        {
                            string old = f.path + ".old";
                            ForceDelete(old);
                            File.Move(f.path, old); // un .exe en uso se puede renombrar
                        }
                        else ForceDelete(f.path);
                        File.Move(tmp, f.path);
                        Remember(f.self ? "@self" : ClientDir + "/" + f.name, f.path, h);
                        SaveCache();
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        errors.Add(f.name + ": " + ex.Message);
                        try { ForceDelete(tmp); } catch { }
                    }
                    done += f.size;
                }
                // resto de la v2 en la raiz
                try { if (File.Exists(Path.Combine(clientDir, GameExe))) ForceDelete(Path.Combine(root, "Tibia-cliente.exe")); } catch { }

                SetBar(100);
                if (errors.Count > 0)
                {
                    Fail("Some files could not be updated:\n" + string.Join("\n", errors.ToArray()) +
                         "\n\nClose Tibia if it is open and run the updater again.");
                    return;
                }
                SetStatus(todo.Count == 0 ? "Client is up to date" : "Update complete");
                Thread.Sleep(500);
                UI(delegate { StartGame(); });
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (closing) return;
                SetStatus("Update server unavailable");
                Thread.Sleep(1200);
                UI(delegate { StartGame(); });
            }
        }

        void StartGame()
        {
            if (cancelled) return;
            string dir = Path.Combine(root, ClientDir);
            string exe = Path.Combine(dir, GameExe);
            if (!File.Exists(exe))
            {
                MessageBox.Show(this, "Tibia.exe was not found. Please run the updater again.", "Alfa Baiak", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                string[] args = Environment.GetCommandLineArgs();
                if (args.Length > 1)
                {
                    List<string> rest = new List<string>();
                    for (int i = 1; i < args.Length; i++) rest.Add("\"" + args[i] + "\"");
                    psi.Arguments = string.Join(" ", rest.ToArray());
                }
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not start the game: " + ex.Message, "Alfa Baiak"); }
            Close();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new UpdaterForm());
        }
    }
}
