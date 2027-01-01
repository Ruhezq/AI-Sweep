using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Sweep
{
    /// <summary>
    /// 把 WebView2 的托管 DLL 嵌进 exe，运行时从内存加载；
    /// 原生的 WebView2Loader.dll 必须落到磁盘，启动时释放一次。
    /// 这样最终只有一个 exe 文件。
    /// </summary>
    internal static class Embedded
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string path);

        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
            try { ExtractNativeLoader(); }
            catch { }
        }

        private static Assembly OnResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                string name = new AssemblyName(args.Name).Name;
                if (name == "Microsoft.Web.WebView2.Core")
                    return LoadManaged("lib.Microsoft.Web.WebView2.Core.dll");
                if (name == "Microsoft.Web.WebView2.WinForms")
                    return LoadManaged("lib.Microsoft.Web.WebView2.WinForms.dll");
            }
            catch { }
            return null;
        }

        private static Assembly LoadManaged(string resource)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream(resource))
            {
                if (s == null) return null;
                var buf = new byte[s.Length];
                int read = 0;
                while (read < buf.Length)
                {
                    int n = s.Read(buf, read, buf.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return Assembly.Load(buf);
            }
        }

        private static void ExtractNativeLoader()
        {
            var asm = Assembly.GetExecutingAssembly();
            Stream src = asm.GetManifestResourceStream("lib.WebView2Loader.dll");
            if (src == null) return;

            byte[] data;
            using (src)
            {
                data = new byte[src.Length];
                int read = 0;
                while (read < data.Length)
                {
                    int n = src.Read(data, read, data.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            // 优先落到本机应用数据目录，避免在用户放 exe 的地方多出一个 DLL；
            // 那里写不了才退回 exe 同目录。
            try
            {
                string local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AISweep", "bin");
                Directory.CreateDirectory(local);
                string target = Path.Combine(local, "WebView2Loader.dll");
                if (TryWrite(target, data))
                {
                    SetDllDirectory(local);
                    return;
                }
            }
            catch { }

            string exeDir;
            try { exeDir = Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath); }
            catch { exeDir = AppDomain.CurrentDomain.BaseDirectory; }

            TryWrite(Path.Combine(exeDir, "WebView2Loader.dll"), data);
        }

        private static bool TryWrite(string path, byte[] data)
        {
            try
            {
                if (File.Exists(path))
                {
                    var fi = new FileInfo(path);
                    if (fi.Length == data.Length) return true;
                }
                File.WriteAllBytes(path, data);
                return true;
            }
            catch { return false; }
        }
    }

    }