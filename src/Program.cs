using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Sweep.Core;

namespace Sweep
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            // 必须最先执行：把内嵌的 WebView2 托管 DLL 接进程序集解析
            Embedded.Install();

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                WriteCrashLog(e.ExceptionObject as Exception);
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                WriteCrashLog(e.Exception);
            };

            try { SetProcessDPIAware(); }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 命令行自检模式：不弹窗，跑完打印结果就退出
            if (args.Length > 0 && args[0] == "--selftest")
            {
                SelfTest.Run(args);
                return;
            }

            // 演示模式：自动点一次扫描，扫完把自己截一张图存盘后退出，用于回归验证界面
            if (args.Length > 1 && args[0] == "--shot")
            {
                DemoShotPath = args[1];
            }

            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                WriteCrashLog(ex);
                MessageBox.Show("AI Sweep 启动失败：" + ex.Message, "AI Sweep",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        internal static string DemoShotPath;

        internal static void LogLine(string msg)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AISweep");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "demo.log"), msg + "\n", Encoding.UTF8);
            }
            catch { }
        }

        internal static void WriteCrashLog(Exception ex)
        {
            try
            {
                if (ex == null) return;
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Sweep");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "crash.log");
                File.AppendAllText(file,
                    "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====\n"
                    + ex.ToString() + "\n\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    internal class MainForm : Form
    {
        private WebView2 _web;
        private volatile bool _scanCancelled;
        private bool _scanning;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HT_CAPTION = 0x2;

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private static readonly Dictionary<string, int> HitTestMap = new Dictionary<string, int>
        {
            { "left", 10 }, { "right", 11 }, { "top", 12 }, { "topleft", 13 },
            { "topright", 14 }, { "bottom", 15 }, { "bottomleft", 16 }, { "bottomright", 17 }
        };

        public MainForm()
        {
            Text = "AI Sweep";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(900, 620);
            Size = new Size(1120, 760);
            BackColor = Color.FromArgb(245, 245, 247);
            DoubleBuffered = true;
            KeyPreview = true;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("icon.ico"))
                {
                    if (s != null) Icon = new Icon(s);
                }
            }
            catch { }

            _web = new WebView2();
            _web.Dock = DockStyle.Fill;
            _web.DefaultBackgroundColor = Color.FromArgb(245, 245, 247);
            Controls.Add(_web);

            Load += async delegate { await InitWebView(); };
        }

        /* ------------------------ 演示 / 截图模式 ------------------------ */

        private void StartDemo()
        {
            var timer = new System.Windows.Forms.Timer();
            timer.Interval = 1500;
            int ticks = 0;
            string lastSig = null;

            timer.Tick += async delegate
            {
                ticks++;
                if (ticks == 1)
                {
                    try
                    {
                        await _web.CoreWebView2.ExecuteScriptAsync(
                            "document.getElementById('btnScan').click();");
                    }
                    catch { }
                    return;
                }

                string sig = "";
                try
                {
                    string r = await _web.CoreWebView2.ExecuteScriptAsync(
                        "(function(){var g=document.getElementById('groups');"
                        + "var p=document.getElementById('progText');"
                        + "return (g?g.children.length:0)+'|'+(p?p.textContent:'');})()");
                    sig = (r ?? "").Trim('"');
                }
                catch { }

                int cnt = 0;
                try { cnt = int.Parse(sig.Split('|')[0]); } catch { }

                if (cnt > 0 && sig == lastSig)
                {
                    timer.Stop();
                    await SaveShot();
                    return;
                }
                lastSig = sig;

                if (ticks > 90)
                {
                    timer.Stop();
                    await SaveShot();
                }
            };
            timer.Start();
        }

        private async Task SaveShot()
        {
            try
            {
                string dir = Path.GetDirectoryName(Program.DemoShotPath);
                string baseName = Path.GetFileNameWithoutExtension(Program.DemoShotPath);
                for (int i = 0; i < 3; i++)
                {
                    string path = i == 0
                        ? Program.DemoShotPath
                        : Path.Combine(dir, baseName + "-" + (i + 1) + ".png");
                    if (i > 0)
                    {
                        await _web.CoreWebView2.ExecuteScriptAsync(
                            "(function(){var s=document.getElementById('resultScroll');"
                            + "if(s) s.scrollTop = " + (i * 820) + ";})()");
                        await Task.Delay(500);
                    }
                    using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                    {
                        await _web.CoreWebView2.CapturePreviewAsync(
                            CoreWebView2CapturePreviewImageFormat.Png, fs);
                    }
                }

                // 另外两页也各拍一张，确认没白屏
                string[] views = new string[] { "vault", "settings" };
                foreach (string v in views)
                {
                    await _web.CoreWebView2.ExecuteScriptAsync(
                        "(function(){var t=document.querySelector('.tab[data-view=\"" + v + "\"]');"
                        + "if(t) t.click();})()");
                    await Task.Delay(700);
                    using (var fs2 = new FileStream(
                        Path.Combine(dir, baseName + "-" + v + ".png"), FileMode.Create, FileAccess.Write))
                    {
                        await _web.CoreWebView2.CapturePreviewAsync(
                            CoreWebView2CapturePreviewImageFormat.Png, fs2);
                    }
                }

                // 最大化按钮验证
                await _web.CoreWebView2.ExecuteScriptAsync(
                    "document.querySelector('.tab[data-view=\"clean\"]').click();");
                await Task.Delay(400);
                await _web.CoreWebView2.ExecuteScriptAsync(
                    "document.getElementById('tlMax').click();");
                await Task.Delay(1200);
                using (var fs3 = new FileStream(
                    Path.Combine(dir, baseName + "-max.png"), FileMode.Create, FileAccess.Write))
                {
                    await _web.CoreWebView2.CapturePreviewAsync(
                        CoreWebView2CapturePreviewImageFormat.Png, fs3);
                }
                Program.LogLine("maximized=" + (WindowState == FormWindowState.Maximized)
                    + " size=" + Width + "x" + Height);
            }
            catch (Exception ex) { Program.WriteCrashLog(ex); }
            Close();
        }

        private async Task InitWebView()
        {
            try
            {
                string dataDir = Path.Combine(Platform.Current.Dirs.Local, "AISweep", "WebView2");
                FsUtil.EnsureDir(dataDir);

                var env = await CoreWebView2Environment.CreateAsync(null, dataDir, null);
                await _web.EnsureCoreWebView2Async(env);

                var settings = _web.CoreWebView2.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.AreBrowserAcceleratorKeysEnabled = false;

                _web.CoreWebView2.WebMessageReceived += OnWebMessage;
                _web.CoreWebView2.NavigationCompleted += delegate
                {
                    SetWindowCorner();
                    if (!string.IsNullOrEmpty(Program.DemoShotPath))
                    {
                        TopMost = true;
                        Activate();
                        StartDemo();
                    }
                };

                _web.CoreWebView2.NavigateToString(LoadHtml());
            }
            catch (Exception ex)
            {
                MessageBox.Show("界面启动失败：" + ex.Message + "\n\n请确认系统已安装 WebView2 运行时（Windows 11 自带）。",
                    "AI Sweep", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        private void SetWindowCorner()
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        private string LoadHtml()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("ui.html"))
            {
                if (s == null) return "<html><body style='font-family:Microsoft YaHei'>界面资源缺失</body></html>";
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    return r.ReadToEnd();
                }
            }
        }

        /* --------------------------- 消息桥 --------------------------- */

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string raw;
            try { raw = e.TryGetWebMessageAsString(); }
            catch { raw = e.WebMessageAsJson; }

            if (string.IsNullOrEmpty(raw))
            {
                try { raw = e.WebMessageAsJson; }
                catch { return; }
            }

            Dictionary<string, object> msg;
            try
            {
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                msg = ser.DeserializeObject(raw) as Dictionary<string, object>;
            }
            catch { return; }
            if (msg == null) return;

            string id = GetStr(msg, "id");
            string type = GetStr(msg, "type");
            object payload;
            msg.TryGetValue("payload", out payload);

            // 轻量窗口操作直接在 UI 线程做
            if (type == "win:minimize") { WindowState = FormWindowState.Minimized; Reply(id, true, null); return; }
            if (type == "win:maximize")
            {
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                var d = new Dictionary<string, object>();
                d["maximized"] = WindowState == FormWindowState.Maximized;
                Reply(id, true, d);
                return;
            }
            if (type == "win:isMaximized")
            {
                var d = new Dictionary<string, object>();
                d["maximized"] = WindowState == FormWindowState.Maximized;
                Reply(id, true, d);
                return;
            }
            if (type == "win:close") { Close(); return; }
            if (type == "win:dragStart")
            {
                try
                {
                    ReleaseCapture();
                    SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HT_CAPTION, IntPtr.Zero);
                }
                catch { }
                return;
            }
            if (type == "win:resizeStart")
            {
                if (WindowState == FormWindowState.Maximized) { Reply(id, true, null); return; }
                string dir = GetStr(payload as Dictionary<string, object>, "dir");
                int hit;
                if (HitTestMap.TryGetValue(dir ?? "right", out hit))
                {
                    try
                    {
                        ReleaseCapture();
                        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)hit, IntPtr.Zero);
                    }
                    catch { }
                }
                return;
            }
            if (type == "shell:open")
            {
                string path = GetStr(payload as Dictionary<string, object>, "path");
                bool ok = false;
                try { ok = FsUtil.OpenInExplorer(path); }
                catch { }
                Reply(id, ok, null);
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    object data = HandleCommand(type, payload as Dictionary<string, object>);
                    Reply(id, true, data);
                }
                catch (Exception ex)
                {
                    Reply(id, false, null, ex.Message);
                }
            });
        }

        private object HandleCommand(string type, Dictionary<string, object> payload)
        {
            if (type == "app:info")
            {
                var p = Platform.Current;
                var d = new Dictionary<string, object>();
                d["name"] = "AI Sweep";
                d["version"] = "0.3.1";
                d["platform"] = p.Label;
                d["elevated"] = p.IsElevated();
                d["quarantineRoot"] = QuarantineService.Root();
                d["configPath"] = Config.Path_;
                d["home"] = p.Home;
                d["engine"] = "WebView2";
                try
                {
                    var fi = new FileInfo(Application.ExecutablePath);
                    d["exeSize"] = FsUtil.FormatBytes(fi.Length);
                }
                catch { d["exeSize"] = ""; }
                return d;
            }

            if (type == "disk:usage")
            {
                var drives = new List<object>();
                foreach (var drv in Platform.ListRoots())
                {
                    var d = new Dictionary<string, object>();
                    d["name"] = drv.Name;
                    d["path"] = drv.Path;
                    d["sizeText"] = drv.SizeText;
                    d["freeText"] = drv.FreeText;
                    d["total"] = drv.Total;
                    d["free"] = drv.Free;
                    d["usedPercent"] = drv.UsedPercent;
                    drives.Add(d);
                }
                var outMap = new Dictionary<string, object>();
                outMap["drives"] = drives;
                return outMap;
            }

            if (type == "rules:list") return Scanner.ListRules();

            if (type == "config:get") return Config.ToMap(Config.Get());

            if (type == "config:save")
            {
                var cfg = Config.Save(payload);
                return Config.ToMap(cfg);
            }

            if (type == "dialog:pickFolder")
            {
                string picked = null;
                var thread = new System.Threading.Thread(() =>
                {
                    using (var dlg = new FolderBrowserDialog())
                    {
                        dlg.Description = "选一个要额外扫描的文件夹";
                        dlg.ShowNewFolderButton = false;
                        if (dlg.ShowDialog() == DialogResult.OK) picked = dlg.SelectedPath;
                    }
                });
                thread.SetApartmentState(System.Threading.ApartmentState.STA);
                thread.Start();
                thread.Join();
                var d = new Dictionary<string, object>();
                d["path"] = picked;
                return d;
            }

            if (type == "scan:start")
            {
                _scanCancelled = false;
                _scanning = true;
                var ctx = new ScanContext();
                ctx.Cancelled = false;
                _currentCtx = ctx;

                List<string> ruleIds = null;
                List<string> cats = null;
                if (payload != null)
                {
                    ruleIds = ToStrList(payload, "ruleIds");
                    cats = ToStrList(payload, "categories");
                }

                var prog = new Action<ScanProgress>(delegate(ScanProgress p)
                {
                    PushEvent("scan:progress", p.ToMap());
                });

                try
                {
                    var result = Scanner.Scan(ruleIds, cats, ctx, prog);
                    return result.ToMap();
                }
                finally
                {
                    _scanning = false;
                    _currentCtx = null;
                }
            }

            if (type == "scan:cancel")
            {
                _scanCancelled = true;
                if (_currentCtx != null) _currentCtx.Cancelled = true;
                return null;
            }

            if (type == "clean:run")
            {
                var items = ToItems(payload, "items");
                var res = QuarantineService.Quarantine(items, delegate(QuarantineService.ItemProgress p)
                {
                    PushEvent("clean:progress", p.ToMap());
                });
                return res.ToMap();
            }

            if (type == "clean:deleteDirect")
            {
                var items = ToItems(payload, "items");
                var res = QuarantineService.PurgeDirect(items, delegate(QuarantineService.ItemProgress p)
                {
                    PushEvent("clean:progress", p.ToMap());
                });
                return res.ToMap();
            }

            if (type == "recycle:empty")
            {
                bool ok = QuarantineService.EmptyRecycleBin();
                var d = new Dictionary<string, object>();
                d["ok"] = ok;
                return d;
            }

            if (type == "quarantine:list") return QuarantineService.Summary();

            if (type == "quarantine:restore")
            {
                string batchId = GetStr(payload, "batchId");
                var paths = ToStrList(payload, "paths");
                var res = QuarantineService.Restore(batchId, paths);
                return res.ToMap();
            }

            if (type == "quarantine:purge")
            {
                string batchId = GetStr(payload, "batchId");
                return QuarantineService.Purge(batchId).ToMap();
            }

            if (type == "quarantine:purgeAll") return QuarantineService.PurgeAll().ToMap();

            if (type == "quarantine:info") return QuarantineService.Info();

            if (type == "quarantine:setDir")
            {
                string newDir = GetStr(payload, "path");
                if (string.IsNullOrEmpty(newDir))
                {
                    // 传空 = 恢复自动选择
                    var patch0 = new Dictionary<string, object>();
                    patch0["quarantineDir"] = "";
                    Config.Save(patch0);
                    return QuarantineService.Info();
                }

                newDir = newDir.Trim().TrimEnd('\\');
                string deny = Safety.DenyReason(newDir);
                if (!string.IsNullOrEmpty(deny))
                    throw new Exception("这个位置不能放隔离区：" + deny);
                if (Safety.IsHardProtected(newDir))
                    throw new Exception("这个位置不能放隔离区：系统或程序目录");

                try { FsUtil.EnsureDir(newDir); }
                catch (Exception ex) { throw new Exception("建不了这个文件夹：" + FsUtil.ErrorText(ex)); }
                if (!Directory.Exists(newDir)) throw new Exception("这个文件夹建不起来，换个位置试试");

                var patch = new Dictionary<string, object>();
                patch["quarantineDir"] = newDir;
                Config.Save(patch);
                return QuarantineService.Info();
            }

            if (type == "quarantine:openFolder")
            {
                FsUtil.EnsureDir(QuarantineService.Root());
                FsUtil.OpenInExplorer(QuarantineService.Root());
                return null;
            }

            throw new Exception("未知操作：" + type);
        }

        private ScanContext _currentCtx;

        private List<ScanItem> ToItems(Dictionary<string, object> payload, string key)
        {
            var list = new List<ScanItem>();
            if (payload == null) return list;
            object v;
            if (!payload.TryGetValue(key, out v) || v == null) return list;
            var arr = v as object[];
            if (arr == null) return list;
            for (int i = 0; i < arr.Length; i++)
            {
                var d = arr[i] as Dictionary<string, object>;
                if (d == null) continue;
                var it = new ScanItem();
                it.Id = GetStr(d, "id");
                it.RuleId = GetStr(d, "ruleId");
                it.RuleName = GetStr(d, "ruleName");
                it.Category = GetStr(d, "category");
                it.Icon = GetStr(d, "icon");
                it.Path = GetStr(d, "path");
                it.Name = GetStr(d, "name");
                it.Sub = GetStr(d, "sub");
                it.Kind = GetStr(d, "kind");
                it.Special = GetStr(d, "special");
                it.Hint = GetStr(d, "hint");
                it.Risk = GetStr(d, "risk");
                try { it.Size = Convert.ToInt64(d.ContainsKey("size") ? d["size"] : 0); }
                catch { it.Size = 0; }
                try { it.FileCount = Convert.ToInt32(d.ContainsKey("fileCount") ? d["fileCount"] : 0); }
                catch { it.FileCount = 0; }
                it.SizeText = FsUtil.FormatBytes(it.Size);
                if (string.IsNullOrEmpty(it.Path)) continue;
                list.Add(it);
            }
            return list;
        }

        private static List<string> ToStrList(Dictionary<string, object> d, string key)
        {
            var list = new List<string>();
            if (d == null) return list;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return list;
            var arr = v as object[];
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i] == null) continue;
                    list.Add(arr[i].ToString());
                }
                return list;
            }
            var al = v as System.Collections.ArrayList;
            if (al != null)
            {
                for (int i = 0; i < al.Count; i++)
                {
                    if (al[i] == null) continue;
                    list.Add(al[i].ToString());
                }
            }
            return list;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return null;
        }

        private void Reply(string id, bool ok, object data, string error = null)
        {
            var sb = new StringBuilder();
            sb.Append("{\"id\":" + Json.Str(id == null ? "" : id));
            sb.Append(",\"ok\":" + (ok ? "true" : "false"));
            sb.Append(",\"data\":" + (data == null ? "null" : Serialize(data)));
            sb.Append(",\"error\":" + (error == null ? "null" : Json.Str(error)));
            sb.Append("}");
            PostRaw(sb.ToString());
        }

        private void PushEvent(string type, object data)
        {
            var sb = new StringBuilder();
            sb.Append("{\"event\":" + Json.Str(type));
            sb.Append(",\"data\":" + (data == null ? "null" : Serialize(data)));
            sb.Append("}");
            PostRaw(sb.ToString());
        }

        private string Serialize(object data)
        {
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            ser.RecursionLimit = 200;
            return ser.Serialize(data);
        }

        private void PostRaw(string json)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired)
                {
                    BeginInvoke(new Action(delegate
                    {
                        try { if (_web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json); }
                        catch { }
                    }));
                }
                else
                {
                    if (_web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json);
                }
            }
            catch { }
        }
    }
}