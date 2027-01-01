using System;
using System.Collections.Generic;
using System.IO;

namespace Sweep.Core
{
    /// <summary>各类"缓存 / 垃圾"的常见落点</summary>
    public class DirsInfo
    {
        public string AppData;
        public string LocalAppData;
        public string Roaming;
        public string Local;
        public string ProgramData;
        public string Desktop;
        public string Downloads;
        public string Documents;
        public string Pictures;
        public string Videos;
        public string Music;
        public string ThumbnailCache;
        public string CrashDumps;
        public string Wer;
        public string InetCache;
        public string MarvisUser;
        public string HuggingfaceCache;
        public string OllamaModels;
        public string LmStudio;
        public string ComfyUI;
        public string StableDiffusion;
    }

    public class PlatformInfo
    {
        public string Platform = "win32";
        public string Label = "Windows";
        public string Home;
        public string SysRoot;
        public string Temp;
        public DirsInfo Dirs = new DirsInfo();
        public List<string> ProtectedRoots = new List<string>();
        public List<string> ProjectDirs = new List<string>();

        /// <summary>是否具备管理员权限</summary>
        public bool IsElevated()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(id);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public class DriveItem
    {
        public string Path;
        public string Label;
        public string Name;
        public string SizeText;
        public string FreeText;
        public long Total;
        public long Free;
        public int UsedPercent;
    }

    public static class Platform
    {
        private static PlatformInfo _cached;

        public static PlatformInfo Current
        {
            get
            {
                if (_cached == null) _cached = Build();
                return _cached;
            }
        }

        private static string Folder(Environment.SpecialFolder folder, string fallback)
        {
            try
            {
                string p = Environment.GetFolderPath(folder);
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            return fallback;
        }

        private static PlatformInfo Build()
        {
            var p = new PlatformInfo();
            string home = Folder(Environment.SpecialFolder.UserProfile, "C:\\Users\\Default");
            p.Home = home;
            p.SysRoot = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(p.SysRoot)) p.SysRoot = "C:\\Windows";
            p.Temp = Path.GetTempPath();
            if (p.Temp != null) p.Temp = p.Temp.TrimEnd('\\');

            string appData = Folder(Environment.SpecialFolder.ApplicationData, Path.Combine(home, "AppData", "Roaming"));
            string localAppData = Folder(Environment.SpecialFolder.LocalApplicationData, Path.Combine(home, "AppData", "Local"));
            string programData = Folder(Environment.SpecialFolder.CommonApplicationData, "C:\\ProgramData");

            var d = p.Dirs;
            d.AppData = appData;
            d.LocalAppData = localAppData;
            d.Roaming = appData;
            d.Local = localAppData;
            d.ProgramData = programData;
            d.Desktop = Folder(Environment.SpecialFolder.Desktop, Path.Combine(home, "Desktop"));
            d.Documents = Folder(Environment.SpecialFolder.MyDocuments, Path.Combine(home, "Documents"));
            d.Pictures = Folder(Environment.SpecialFolder.MyPictures, Path.Combine(home, "Pictures"));
            d.Videos = Folder(Environment.SpecialFolder.MyVideos, Path.Combine(home, "Videos"));
            d.Music = Folder(Environment.SpecialFolder.MyMusic, Path.Combine(home, "Music"));
            d.Downloads = Path.Combine(home, "Downloads");
            d.ThumbnailCache = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer");
            d.CrashDumps = Path.Combine(localAppData, "CrashDumps");
            d.Wer = Path.Combine(localAppData, "Microsoft", "Windows", "WER");
            d.InetCache = Path.Combine(localAppData, "Microsoft", "Windows", "INetCache");
            d.MarvisUser = Path.Combine(appData, "Tencent", "MarvisEngine", "User");
            d.HuggingfaceCache = Path.Combine(home, ".cache", "huggingface");
            d.OllamaModels = Path.Combine(home, ".ollama", "models");
            d.LmStudio = Path.Combine(home, ".lmstudio");
            d.ComfyUI = Path.Combine(home, "ComfyUI");
            d.StableDiffusion = Path.Combine(home, "stable-diffusion-webui");

            d.Desktop = ResolveShellFolder(d.Desktop);
            d.Documents = ResolveShellFolder(d.Documents);
            d.Downloads = ResolveShellFolder(d.Downloads);

            p.ProjectDirs.Add("D:\\Projects");
            p.ProjectDirs.Add(Path.Combine(home, "Projects"));
            p.ProjectDirs.Add(Path.Combine(home, "source", "repos"));

            p.ProtectedRoots.Add(p.SysRoot);
            p.ProtectedRoots.Add("C:\\Program Files");
            p.ProtectedRoots.Add("C:\\Program Files (x86)");
            p.ProtectedRoots.Add(programData);
            p.ProtectedRoots.Add(Path.Combine(appData, "Tencent", "Marvis", "MarvisAgent"));
            p.ProtectedRoots.Add("C:\\System Volume Information");
            p.ProtectedRoots.Add("$Recycle.Bin");
            p.ProtectedRoots.Add("C:\\$Recycle.Bin");

            return p;
        }

        /// <summary>优先采用注册表里的真实外壳文件夹（桌面/文档可能被重定向到 OneDrive）</summary>
        private static string ResolveShellFolder(string fallback)
        {
            try
            {
                string name = Path.GetFileName(fallback);
                string reg = null;
                if (string.Equals(name, "Desktop", StringComparison.OrdinalIgnoreCase))
                    reg = "Desktop";
                else if (string.Equals(name, "Documents", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "My Documents", StringComparison.OrdinalIgnoreCase))
                    reg = "Personal";
                else if (string.Equals(name, "Downloads", StringComparison.OrdinalIgnoreCase))
                    reg = "{374DE290-123F-4565-9164-39C4925E467B}";

                if (reg == null) return fallback;
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\User Shell Folders"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue(reg);
                        string s = v as string;
                        if (!string.IsNullOrEmpty(s))
                        {
                            s = Environment.ExpandEnvironmentVariables(s);
                            if (Directory.Exists(s)) return s;
                        }
                    }
                }
            }
            catch { }
            return fallback;
        }

        /// <summary>列出可扫描的盘符</summary>
        public static List<DriveItem> ListRoots()
        {
            var list = new List<DriveItem>();
            try
            {
                foreach (var drv in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drv.IsReady) continue;
                        string letter = drv.Name.Substring(0, 1);
                        var item = new DriveItem();
                        item.Path = drv.Name;
                        item.Name = letter + ":";
                        item.Label = letter + ":";
                        item.Total = drv.TotalSize;
                        item.Free = drv.AvailableFreeSpace;
                        item.SizeText = FsUtil.FormatBytes(drv.TotalSize);
                        item.FreeText = FsUtil.FormatBytes(drv.AvailableFreeSpace);
                        item.UsedPercent = drv.TotalSize > 0
                            ? (int)Math.Round((drv.TotalSize - drv.AvailableFreeSpace) * 100.0 / drv.TotalSize)
                            : 0;
                        list.Add(item);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        /// <summary>当前系统盘符根（如 C:）</summary>
        public static string SysDrive
        {
            get
            {
                try { return Path.GetPathRoot(Current.SysRoot); }
                catch { return "C:\\"; }
            }
        }
    }
}