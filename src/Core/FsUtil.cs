using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Sweep.Core
{
    public class WalkEntry
    {
        public string Path;
        public string Name;
        public bool IsDir;
        public bool IsFile;
        public int Depth;
    }

    /// <summary>文件系统工具：路径归一化、长路径、移动、大小统计</summary>
    public static class FsUtil
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(IntPtr hFile, int fileInformationClass,
            out FILE_ID_INFO lpFileInformation, uint dwBufferSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct FILE_ID_INFO
        {
            public ulong VolumeSerialNumber;
            public ulong FileIdLow;
            public ulong FileIdHigh;
        }

        /// <summary>物理身份 = 卷序列号 + 文件ID。同一份数据挂在不同路径下时返回值相同，用来去重。</summary>
        public static string FileKey(string path)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                string full = LongPath(path);
                if (string.IsNullOrEmpty(full)) return null;
                h = CreateFileW(full, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
                if (h == IntPtr.Zero || h == new IntPtr(-1)) return null;
                FILE_ID_INFO info;
                uint sz = (uint)Marshal.SizeOf(typeof(FILE_ID_INFO));
                if (!GetFileInformationByHandleEx(h, 18, out info, sz)) return null;
                return info.VolumeSerialNumber.ToString("x") + ":" +
                       info.FileIdHigh.ToString("x16") + info.FileIdLow.ToString("x16");
            }
            catch { return null; }
            finally
            {
                if (h != IntPtr.Zero && h != new IntPtr(-1)) CloseHandle(h);
            }
        }
        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            int i = (int)Math.Floor(Math.Log(bytes) / Math.Log(1024));
            if (i < 0) i = 0;
            if (i > units.Length - 1) i = units.Length - 1;
            double val = bytes / Math.Pow(1024, i);
            return (val >= 100 ? val.ToString("0") : val.ToString("0.0")) + " " + units[i];
        }

        public static string Normalize(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try
            {
                string full = Path.GetFullPath(p);
                full = full.TrimEnd('\\', '/');
                if (full.Length == 2 && full[1] == ':') full = full + "\\";
                return full;
            }
            catch
            {
                return p.TrimEnd('\\', '/');
            }
        }

        /// <summary>child 是否在 parent 之内（含自身），大小写不敏感</summary>
        public static bool IsInside(string child, string parent)
        {
            string c = Normalize(child).ToLowerInvariant();
            string p = Normalize(parent).ToLowerInvariant();
            if (p.Length == 0) return false;
            if (c == p) return true;
            if (p.EndsWith("\\")) return c.StartsWith(p);
            return c.StartsWith(p + "\\");
        }

        public static FileSystemInfo SafeStat(string p)
        {
            try
            {
                var info = new FileInfo(p);
                if (info.Exists) return info;
                var di = new DirectoryInfo(p);
                if (di.Exists) return di;
                return null;
            }
            catch { return null; }
        }

        public static bool Exists(string p)
        {
            try { return File.Exists(p) || Directory.Exists(p); }
            catch { return false; }
        }

        public static bool IsDir(string p)
        {
            try { return Directory.Exists(p); }
            catch { return false; }
        }

        public static long SizeOf(string p)
        {
            try
            {
                var fi = new FileInfo(p);
                if (fi.Exists) return fi.Length;
            }
            catch { }
            long total = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(p);
                while (stack.Count > 0)
                {
                    string dir = stack.Pop();
                    string[] files;
                    try { files = Directory.GetFiles(dir); }
                    catch { files = new string[0]; }
                    for (int i = 0; i < files.Length; i++)
                    {
                        try { total += new FileInfo(files[i]).Length; }
                        catch { }
                    }
                    string[] subs;
                    try { subs = Directory.GetDirectories(dir); }
                    catch { subs = new string[0]; }
                    for (int i = 0; i < subs.Length; i++)
                    {
                        try
                        {
                            var di = new DirectoryInfo(subs[i]);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            stack.Push(subs[i]);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return total;
        }

        public class SizeAgg
        {
            public long Size;
            public int FileCount;
            public bool Truncated;
        }

        /// <summary>带时间预算的大小统计，超大目录不会卡住扫描</summary>
        public static SizeAgg SizeWithBudget(string target, int budgetMs)
        {
            var agg = new SizeAgg();
            var fi = new FileInfo(target);
            if (fi.Exists)
            {
                agg.Size = fi.Length;
                agg.FileCount = 1;
                return agg;
            }
            if (!Directory.Exists(target)) return agg;

            var started = DateTime.UtcNow;
            var stack = new Stack<string>();
            stack.Push(target);
            while (stack.Count > 0)
            {
                if ((DateTime.UtcNow - started).TotalMilliseconds > budgetMs)
                {
                    agg.Truncated = true;
                    break;
                }
                string dir = stack.Pop();
                string[] files;
                try { files = Directory.GetFiles(dir); }
                catch { files = new string[0]; }
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        agg.Size += new FileInfo(files[i]).Length;
                        agg.FileCount++;
                    }
                    catch { }
                }
                string[] subs;
                try { subs = Directory.GetDirectories(dir); }
                catch { subs = new string[0]; }
                for (int i = 0; i < subs.Length; i++)
                {
                    try
                    {
                        var di = new DirectoryInfo(subs[i]);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(subs[i]);
                    }
                    catch { }
                }
            }
            return agg;
        }

        public static DateTime MTime(string p)
        {
            try
            {
                var fi = new FileInfo(p);
                if (fi.Exists) return fi.LastWriteTimeUtc;
                var di = new DirectoryInfo(p);
                if (di.Exists) return di.LastWriteTimeUtc;
            }
            catch { }
            return DateTime.MinValue;
        }

        /// <summary>Windows 长路径前缀</summary>
        public static string LongPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            if (p.StartsWith("\\\\?\\")) return p;
            string abs;
            try { abs = Path.GetFullPath(p); }
            catch { return p; }
            if (abs.Length < 240) return abs;
            if (abs.StartsWith("\\\\")) return "\\\\?\\UNC\\" + abs.Substring(2);
            return "\\\\?\\" + abs;
        }

        /// <summary>把系统异常翻译成用户能看懂的原因</summary>
        public static string ErrorText(Exception ex)
        {
            if (ex == null) return "未知错误";
            string msg = (ex.Message ?? "").ToLowerInvariant();
            if (ex is UnauthorizedAccessException) return "没有权限访问这个位置（可能要用管理员身份运行）";
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return "文件已经不在了（可能已被删除或移动）";
            if (ex is PathTooLongException) return "路径太长，系统不支持";
            if (msg.Contains("being used by another process") || msg.Contains("正由另一进程使用") || msg.Contains("占用"))
                return "文件正被其他程序占用（先关掉相关程序再试）";
            if (msg.Contains("disk full") || msg.Contains("磁盘空间不足")) return "磁盘空间不足";
            if (msg.Contains("directory is not empty") || msg.Contains("目录不是空的")) return "目录里还有内容被占用";
            if (msg.Contains("same disk") || msg.Contains("跨") || msg.Contains("volume")) return "跨磁盘移动失败";
            if (msg.Contains("denied") || msg.Contains("拒绝访问")) return "没有权限访问这个位置（可能要用管理员身份运行）";
            return ex.Message;
        }

        public static void EnsureDir(string p)
        {
            try
            {
                if (!Directory.Exists(p)) Directory.CreateDirectory(p);
            }
            catch { }
        }

        /// <summary>
        /// 移动文件/目录：同盘用 Move（瞬间完成），跨盘或权限受限则复制+删除。
        /// 复制失败会清掉半成品，删除原文件失败会回滚副本，保证不留残缺。
        /// </summary>
        public static void MoveItem(string src, string dest)
        {
            EnsureDir(Path.GetDirectoryName(dest));
            string s = LongPath(src);
            string d = LongPath(dest);

            bool isDir = Directory.Exists(s);
            try
            {
                if (isDir) Directory.Move(s, d);
                else File.Move(s, d);
                return;
            }
            catch (Exception renameErr)
            {
                try
                {
                    if (isDir) CopyDir(s, d);
                    else File.Copy(s, d, true);
                }
                catch (Exception copyErr)
                {
                    TryDeleteDir(d);
                    throw copyErr;
                }
                try
                {
                    if (isDir) Directory.Delete(s, true);
                    else File.Delete(s);
                }
                catch (Exception delErr)
                {
                    TryDeleteDir(d);
                    throw delErr;
                }
            }
        }

        private static void CopyDir(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            string[] files;
            try { files = Directory.GetFiles(src); }
            catch { files = new string[0]; }
            for (int i = 0; i < files.Length; i++)
            {
                File.Copy(files[i], Path.Combine(dest, Path.GetFileName(files[i])), true);
            }
            string[] subs;
            try { subs = Directory.GetDirectories(src); }
            catch { subs = new string[0]; }
            for (int i = 0; i < subs.Length; i++)
            {
                CopyDir(subs[i], Path.Combine(dest, Path.GetFileName(subs[i])));
            }
        }

        private static void TryDeleteDir(string p)
        {
            try
            {
                if (Directory.Exists(p)) Directory.Delete(p, true);
                else if (File.Exists(p)) File.Delete(p);
            }
            catch { }
        }

        /// <summary>删除目录/文件，尽量删；返回没能删掉的子项数量。以删除后是否还存在为准，不看有没有抛异常</summary>
        public static int DeletePartial(string target)
        {
            if (TryDeleteOnce(target)) return 0;
            if (!Exists(target)) return 0;

            // 第二遍：略等再试，应对杀毒、索引服务、刚关闭的句柄造成的瞬时占用
            try { System.Threading.Thread.Sleep(120); } catch { }
            if (TryDeleteOnce(target)) return 0;
            if (!Exists(target)) return 0;

            // 目录没删干净，逐个往下删，能删多少算多少
            if (Directory.Exists(target))
            {
                int n = DeleteDirPartial(target);
                if (!Directory.Exists(target)) return 0;
                return n > 0 ? n : 1;
            }
            return 1;
        }

        /// <summary>尝试删一次，返回是否真的删掉了（以删除后的实际状态为准）</summary>
        private static bool TryDeleteOnce(string target)
        {
            try
            {
                if (File.Exists(target))
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                    File.Delete(target);
                    return !File.Exists(target);
                }
                if (Directory.Exists(target))
                {
                    Directory.Delete(target, true);
                    return !Directory.Exists(target);
                }
                return true;
            }
            catch (Exception)
            {
                return !Exists(target);
            }
        }

        private static int DeleteDirPartial(string dir)
        {
            int skipped = 0;
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { files = new string[0]; }
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    File.SetAttributes(files[i], FileAttributes.Normal);
                    File.Delete(files[i]);
                }
                catch { skipped++; }
            }
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { subs = new string[0]; }
            for (int i = 0; i < subs.Length; i++)
            {
                skipped += DeleteDirPartial(subs[i]);
            }
            try
            {
                var di = new DirectoryInfo(dir);
                di.Attributes = FileAttributes.Directory;
                Directory.Delete(dir, false);
            }
            catch { skipped++; }
            return skipped;
        }

        public static string Ext(string p)
        {
            try { return Path.GetExtension(p).TrimStart('.').ToLowerInvariant(); }
            catch { return ""; }
        }

        public static string ReadTextSafe(string p, int maxBytes)
        {
            try
            {
                var fi = new FileInfo(p);
                if (!fi.Exists) return null;
                int len = (int)Math.Min(fi.Length, maxBytes);
                if (len <= 0) return "";
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    return Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch { return null; }
        }

        public static byte[] ReadHead(string p, int bytes)
        {
            try
            {
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int len = (int)Math.Min(fs.Length, bytes);
                    var buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    if (read < len)
                    {
                        var cut = new byte[read];
                        Array.Copy(buf, cut, read);
                        return cut;
                    }
                    return buf;
                }
            }
            catch { return null; }
        }

        public static string Latin1(byte[] data, int len)
        {
            if (data == null) return "";
            if (len > data.Length) len = data.Length;
            var sb = new StringBuilder(len);
            for (int i = 0; i < len; i++) sb.Append((char)data[i]);
            return sb.ToString();
        }

        public static bool OpenInExplorer(string p)
        {
            try
            {
                if (Directory.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "\"" + p + "\"");
                else if (File.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else System.Diagnostics.Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(p) + "\"");
                return true;
            }
            catch { return false; }
        }
    }
}