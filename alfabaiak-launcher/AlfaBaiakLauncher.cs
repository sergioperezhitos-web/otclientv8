// Alfa Baiak - lanzador con auto-update para el cliente Tradicional 8.60
// Se distribuye como Tibia.exe: el cliente real va renombrado como Tibia-cliente.exe (oculto).
// Compilar en Windows (sin instalar nada):  compilar.cmd
// Compatible con C# 5 / .NET Framework 4.x (incluido en Windows 7/8/10/11).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Alfa Baiak")]
[assembly: System.Reflection.AssemblyProduct("Alfa Baiak Launcher")]
[assembly: System.Reflection.AssemblyVersion("2.1.0.0")]

namespace AlfaBaiak
{
    class RemoteFile { public string name; public long size; public string sha256; public string url; }

    class LauncherForm : Form
    {
        const string ManifestUrl = "https://test-baiak.online/updater/tradicional.php";
        const string GameExe = "Tibia-cliente.exe";

        readonly string root;
        readonly string cachePath;
        readonly string selfName;
        readonly Label lblTitle = new Label();
        readonly Label lblStatus = new Label();
        readonly Label lblDetail = new Label();
        readonly ProgressBar barFile = new ProgressBar();
        readonly ProgressBar barTotal = new ProgressBar();
        readonly Button btnPlay = new Button();
        Dictionary<string, string[]> cache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        volatile bool closing;

        public LauncherForm()
        {
            root = AppDomain.CurrentDomain.BaseDirectory;
            cachePath = Path.Combine(root, "alfabaiak-update.cache");
            selfName = Path.GetFileName(Application.ExecutablePath);

            Text = "Alfa Baiak";
            ClientSize = new Size(500, 210);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.Gainsboro;
            try { string exe = Path.Combine(root, GameExe); if (File.Exists(exe)) Icon = Icon.ExtractAssociatedIcon(exe); } catch { }

            lblTitle.Text = "ALFA BAIAK";
            lblTitle.Font = new Font("Segoe UI", 20f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(230, 180, 60);
            lblTitle.SetBounds(20, 12, 460, 42);
            lblStatus.Text = "Comprobando actualizaciones...";
            lblStatus.Font = new Font("Segoe UI", 10f);
            lblStatus.SetBounds(20, 62, 460, 22);
            barFile.SetBounds(20, 88, 460, 20);
            lblDetail.Font = new Font("Segoe UI", 8.5f);
            lblDetail.ForeColor = Color.DarkGray;
            lblDetail.SetBounds(20, 112, 460, 18);
            barTotal.SetBounds(20, 134, 460, 12);
            btnPlay.Text = "JUGAR";
            btnPlay.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnPlay.SetBounds(380, 160, 100, 34);
            btnPlay.FlatStyle = FlatStyle.Flat;
            btnPlay.BackColor = Color.FromArgb(60, 120, 60);
            btnPlay.ForeColor = Color.White;
            btnPlay.Enabled = false;
            btnPlay.Click += delegate { StartGame(); };
            Controls.AddRange(new Control[] { lblTitle, lblStatus, barFile, lblDetail, barTotal, btnPlay });

            FormClosing += delegate { closing = true; };
            Shown += delegate { new Thread(Work) { IsBackground = true }.Start(); };
        }

        void UI(Action a) { if (closing || IsDisposed) return; try { BeginInvoke(a); } catch { } }
        void SetStatus(string s, string d) { UI(delegate { lblStatus.Text = s; if (d != null) lblDetail.Text = d; }); }
        void SetBar(ProgressBar b, int v) { UI(delegate { b.Value = Math.Max(0, Math.Min(100, v)); }); }
        void HideClient()
        {
            try
            {
                string p = Path.Combine(root, GameExe);
                if (File.Exists(p)) File.SetAttributes(p, File.GetAttributes(p) | FileAttributes.Hidden | FileAttributes.System);
            }
            catch { }
        }
        static string Mb(long b) { return (b / 1048576.0).ToString("0.0") + " MB"; }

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
                File.WriteAllLines(cachePath, lines.ToArray());
            }
            catch { }
        }
        void Remember(string name, string path, string hash)
        {
            FileInfo fi = new FileInfo(path);
            cache[name] = new string[] { name, fi.Length.ToString(), fi.LastWriteTimeUtc.Ticks.ToString(), hash };
        }

        string HashFile(string path, string label)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            {
                byte[] buf = new byte[1 << 20];
                long total = Math.Max(1, fs.Length), done = 0;
                int n, last = -1;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    sha.TransformBlock(buf, 0, n, null, 0);
                    done += n;
                    int pct = (int)(100 * done / total);
                    if (label != null && pct != last) { last = pct; SetBar(barFile, pct); }
                }
                sha.TransformFinalBlock(buf, 0, 0);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in sha.Hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        string LocalHash(string name)
        {
            string path = Path.Combine(root, name);
            if (!File.Exists(path)) return null;
            FileInfo fi = new FileInfo(path);
            string[] c;
            if (cache.TryGetValue(name, out c) && c[1] == fi.Length.ToString() && c[2] == fi.LastWriteTimeUtc.Ticks.ToString())
                return c[3];
            SetStatus("Comprobando " + name + "...", "");
            string h = HashFile(path, name);
            Remember(name, path, h);
            return h;
        }

        void Download(RemoteFile f, string tmp, long doneBefore, long totalBytes)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(f.url);
            req.UserAgent = "AlfaBaiakLauncher/1";
            req.Timeout = 30000; req.ReadWriteTimeout = 60000;
            using (WebResponse resp = req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream o = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                byte[] buf = new byte[1 << 16];
                long got = 0; int n; int tick = Environment.TickCount; long lastGot = 0;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (closing) throw new OperationCanceledException();
                    o.Write(buf, 0, n); got += n;
                    int now = Environment.TickCount;
                    if (now - tick >= 250 || got == f.size)
                    {
                        double speed = (got - lastGot) / Math.Max(0.001, (now - tick) / 1000.0);
                        tick = now; lastGot = got;
                        SetBar(barFile, (int)(100 * got / Math.Max(1, f.size)));
                        SetBar(barTotal, (int)(100 * (doneBefore + got) / Math.Max(1, totalBytes)));
                        SetStatus("Descargando " + f.name + "...", Mb(got) + " / " + Mb(f.size) + "   (" + Mb((long)speed) + "/s)");
                    }
                }
            }
        }

        void Work()
        {
            List<string> errors = new List<string>();
            try
            {
                try { File.Delete(Path.Combine(root, selfName + ".old")); } catch { }
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                HideClient();
                LoadCache();
                string json;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "AlfaBaiakLauncher/1");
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
                    f.name = Convert.ToString(d["name"]); f.size = Convert.ToInt64(d["size"]);
                    f.sha256 = Convert.ToString(d["sha256"]).ToUpperInvariant(); f.url = Convert.ToString(d["url"]);
                    if (f.name.IndexOfAny(new char[] { '/', '\\', ':' }) >= 0 || f.name.StartsWith(".")) continue;
                    files.Add(f);
                }

                List<RemoteFile> todo = new List<RemoteFile>();
                foreach (RemoteFile f in files)
                    if (LocalHash(f.name) != f.sha256) todo.Add(f);
                SaveCache();

                long total = 0; foreach (RemoteFile f in todo) total += f.size;
                long done = 0;
                foreach (RemoteFile f in todo)
                {
                    string dest = Path.Combine(root, f.name);
                    string tmp = dest + ".download";
                    try
                    {
                        Download(f, tmp, done, total);
                        SetStatus("Verificando " + f.name + "...", null);
                        string h = HashFile(tmp, null);
                        if (h != f.sha256) throw new Exception("el archivo descargado no coincide");
                        if (string.Equals(f.name, selfName, StringComparison.OrdinalIgnoreCase))
                        {
                            string old = dest + ".old";
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(dest, old); // un .exe en uso se puede renombrar
                        }
                        else if (File.Exists(dest)) File.Delete(dest);
                        File.Move(tmp, dest);
                        Remember(f.name, dest, h);
                        SaveCache();
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        errors.Add(f.name + ": " + ex.Message);
                        try { File.Delete(tmp); } catch { }
                    }
                    done += f.size;
                }
                SetBar(barFile, 100); SetBar(barTotal, 100);
                if (errors.Count > 0)
                {
                    SetStatus("No se pudieron actualizar algunos archivos.", "Cierra el Tibia si esta abierto y vuelve a abrir el lanzador.");
                    UI(delegate
                    {
                        MessageBox.Show(this, "No se pudieron actualizar:\n" + string.Join("\n", errors.ToArray()) +
                            "\n\nCierra el Tibia si esta abierto y vuelve a abrir el lanzador.", "Alfa Baiak");
                        btnPlay.Enabled = true;
                    });
                    return;
                }
                SetStatus(todo.Count == 0 ? "El cliente esta actualizado." : "Actualizacion completada.", "");
                Thread.Sleep(700);
                UI(delegate { StartGame(); });
            }
            catch (Exception ex)
            {
                SetStatus("Sin conexion con el servidor de actualizaciones.", ex.Message);
                UI(delegate { btnPlay.Enabled = true; });
            }
        }

        void StartGame()
        {
            string exe = Path.Combine(root, GameExe);
            if (!File.Exists(exe)) { MessageBox.Show(this, "No se encontro " + GameExe + " en esta carpeta.\nVuelve a abrir el juego para descargarlo.", "Alfa Baiak"); btnPlay.Enabled = true; return; }
            if (string.Equals(Path.GetFullPath(exe), Path.GetFullPath(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase)) return;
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
                psi.WorkingDirectory = root;
                HideClient();
                Process.Start(psi);
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, "No se pudo abrir el juego: " + ex.Message, "Alfa Baiak"); }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherForm());
        }
    }
}
