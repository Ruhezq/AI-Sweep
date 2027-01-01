using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Sweep.Core
{
    /// <summary>
    /// 安全判定层：三道闸门
    ///  1. 硬保护（系统本体、盘符级系统目录）：永远不扫、不删
    ///  2. 软保护（用户资料区）：能扫但默认不勾
    ///  3. 每条候选项带 risk 等级，界面默认只勾 safe
    /// </summary>
    public static class Safety
    {
        public static readonly Regex[] DriveLevelProtected = new Regex[]
        {
            new Regex(@"[\\/]\$Recycle\.Bin([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]System Volume Information([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]\$Windows\.~BT([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]\$Windows\.~WS([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]\$Windows\.~LS([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]\$WinREAgent([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]\$SysReset([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]Recovery([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]Boot([\\/]|$)", RegexOptions.IgnoreCase),
            new Regex(@"[\\/]EFI([\\/]|$)", RegexOptions.IgnoreCase)
        };

        public static bool IsDriveLevelProtected(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string t = FsUtil.Normalize(target);
            for (int i = 0; i < DriveLevelProtected.Length; i++)
            {
                if (DriveLevelProtected[i].IsMatch(t)) return true;
            }
            return false;
        }

        public static List<string> HardProtectedRoots()
        {
            var p = Platform.Current;
            var list = new List<string>();
            list.AddRange(p.ProtectedRoots);

            // 本工具自己所在的目录，绝不能把自己删了
            try
            {
                string own = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(own)) list.Add(own);
            }
            catch { }

            var outList = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.IsNullOrEmpty(list[i])) continue;
                outList.Add(FsUtil.Normalize(list[i]));
            }
            return outList;
        }

        public static List<string> SoftProtectedRoots()
        {
            var p = Platform.Current;
            var list = new List<string>();
            list.Add(p.Dirs.Documents);
            list.Add(p.Dirs.Desktop);
            list.Add(p.Dirs.Pictures);
            list.Add(p.Dirs.Videos);
            list.Add(p.Dirs.Music);
            list.Add("D:\\Projects");
            var outList = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.IsNullOrEmpty(list[i])) continue;
                outList.Add(FsUtil.Normalize(list[i]));
            }
            return outList;
        }

        public static bool IsHardProtected(string target)
        {
            if (string.IsNullOrEmpty(target)) return true;
            string t = FsUtil.Normalize(target);
            for (int i = 0; i < DriveLevelProtected.Length; i++)
            {
                if (DriveLevelProtected[i].IsMatch(t)) return true;
            }
            var roots = HardProtectedRoots();
            for (int i = 0; i < roots.Count; i++)
            {
                if (FsUtil.IsInside(t, roots[i])) return true;
            }
            return false;
        }

        public static bool IsSoftProtected(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string t = FsUtil.Normalize(target);
            var roots = SoftProtectedRoots();
            for (int i = 0; i < roots.Count; i++)
            {
                if (FsUtil.IsInside(t, roots[i])) return true;
            }
            return false;
        }

        /// <summary>计算最终风险等级，返回 null 表示必须丢弃</summary>
        public static string ResolveRisk(string target, string baseRisk)
        {
            if (string.IsNullOrEmpty(baseRisk)) baseRisk = "review";
            if (IsHardProtected(target)) return null;
            if (IsSoftProtected(target))
            {
                // 用户资料区最高只到 review，绝不允许 safe
                return baseRisk == "careful" ? "careful" : "review";
            }
            return baseRisk;
        }

        /// <summary>特殊条目（回收站）不允许走隔离区流程</summary>
        public static string SpecialGuard(ScanItem item)
        {
            if (item == null) return "无效条目";
            if (item.Special == "recycle-bin") return "回收站需要通过「清空回收站」处理";
            return null;
        }

        /// <summary>最后一道防线：是否允许执行删除/隔离</summary>
        public static bool CanTouch(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string t = FsUtil.Normalize(target);

            // 必须是绝对路径
            try
            {
                if (!Path.IsPathRooted(t)) return false;
            }
            catch { return false; }

            for (int i = 0; i < DriveLevelProtected.Length; i++)
            {
                if (DriveLevelProtected[i].IsMatch(t)) return false;
            }

            // 拒绝盘符根、根目录
            if (Regex.IsMatch(t, @"^[a-zA-Z]:\\?$")) return false;

            if (IsHardProtected(t)) return false;
            return true;
        }

        private static readonly HashSet<string> DenyExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sys", "drv", "dll", "ocx", "cpl", "msi", "scr", "efi", "vbs", "ps1", "bat", "cmd", "reg"
        };

        private static readonly HashSet<string> DenyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ntuser.dat", "ntuser.ini", "boot.ini", "pagefile.sys", "hiberfil.sys", "swapfile.sys",
            "bootmgr", "bcd", "desktop.ini",
            // 关键系统程序，任何时候都不参与清理
            "cmd.exe", "powershell.exe", "pwsh.exe", "explorer.exe", "regedit.exe",
            "taskmgr.exe", "services.exe", "lsass.exe", "winlogon.exe", "csrss.exe",
            "smss.exe", "wininit.exe", "svchost.exe", "userinit.exe", "dwm.exe"
        };

        /// <summary>危险特征检查：路径合法也不该被批量清掉的文件</summary>
        public static string DenyReason(string target)
        {
            if (string.IsNullOrEmpty(target)) return "无效路径";
            string name;
            try { name = Path.GetFileName(target); }
            catch { name = target; }
            if (string.IsNullOrEmpty(name)) return "无效文件名";
            string lower = name.ToLowerInvariant();

            if (DenyExt.Contains(FsUtil.Ext(lower))) return "可执行/系统文件，出于安全考虑不参与清理";
            if (DenyNames.Contains(lower)) return "系统关键文件，不参与清理";
            return null;
        }
    }
}