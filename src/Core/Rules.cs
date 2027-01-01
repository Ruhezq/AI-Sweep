using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Sweep.Core
{
    /// <summary>规则里 locate 函数返回的原始条目</summary>
    public class RawItem
    {
        public string Path;
        public string Kind = "dir";   // dir | file | glob
        public string Name;
        public string Sub;
        public string Risk;
        public bool NeedAdmin;
        public List<string> Tags = new List<string>();
    }

    /// <summary>hunt 匹配结果</summary>
    public class RawHit
    {
        public List<string> Tags = new List<string>();
        public string Risk;
        public long Size = -1;   // -1 表示未指定，需要统计
    }

    public class FileMeta
    {
        public bool IsDir;
        public bool IsFile;
        public long Size;
        public DateTime MTime;
    }

    /// <summary>扫描上下文</summary>
    public class ScanContext
    {
        public List<string> ExtraDirs = new List<string>();
        public List<string> ExcludeDirs = new List<string>();
        public Dictionary<string, object> Options = new Dictionary<string, object>();
        public volatile bool Cancelled;
        public Action<string> OnDir;
    }

    public class Rule
    {
        public string Id;
        public string Name;
        public string Category;
        public string Icon;
        public string Risk = "review";
        public string Desc = "";
        public string Type = "locate";      // locate | hunt | special
        public int MinAgeDays;
        public int MaxDepth = 4;
        public bool DirsOnly;
        public long MaxFileSize;
        public string[] SkipDirs;
        public string Special;

        public Func<ScanContext, List<RawItem>> Locate;
        public Func<ScanContext, List<string>> Dirs;
        public Func<string, FileMeta, RawHit> Match;
        public Func<List<ScanItem>, List<ScanItem>> PostFilter;
    }

    public static class Rules
    {
        public static readonly Dictionary<string, CategoryInfo> Categories = new Dictionary<string, CategoryInfo>
        {
            { "ai", new CategoryInfo { Key = "ai", Name = "AI 垃圾", Icon = "sparkles", Order = 1, Color = "#0A84FF", Desc = "AI 助手留下的临时文件、模型缓存、生成的内容，这个工具专门清这一块" } },
            { "system", new CategoryInfo { Key = "system", Name = "系统垃圾", Icon = "gear", Order = 5, Color = "#8E8E93", Desc = "顺手带走的系统临时文件、缓存、日志，不是主角" } },
            { "dev", new CategoryInfo { Key = "dev", Name = "开发残留", Icon = "code", Order = 2, Color = "#AF52DE", Desc = "写代码时产生的缓存和编译产物" } },
            { "extra", new CategoryInfo { Key = "extra", Name = "其他大件", Icon = "box", Order = 3, Color = "#FF9500", Desc = "占地方的大文件、用过的安装包" } }
        };

        /* ----------------------------- 工具函数 ----------------------------- */

        private static List<string> Ls(string dir)
        {
            var outList = new List<string>();
            try
            {
                if (!Directory.Exists(dir)) return outList;
                string[] subs = Directory.GetDirectories(dir);
                for (int i = 0; i < subs.Length; i++) outList.Add(subs[i]);
            }
            catch { }
            return outList;
        }

        private static bool IsDirExists(string p)
        {
            try { return Directory.Exists(p); }
            catch { return false; }
        }

        private static bool FileExists(string p)
        {
            try { return File.Exists(p); }
            catch { return false; }
        }

        /// <summary>Marvis 各用户的工作区会话目录</summary>
        public static List<string> ListMarvisSessions()
        {
            var outList = new List<string>();
            var p = Platform.Current;

            // 不同版本装的目录名不一样，能找的都找一遍
            var userRoots = new List<string>();
            var seenRoot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<string>();
            candidates.Add(p.Dirs.MarvisUser);
            try
            {
                string tencent = Path.Combine(p.Dirs.AppData, "Tencent");
                if (IsDirExists(tencent))
                {
                    foreach (var sub in Ls(tencent))
                    {
                        candidates.Add(Path.Combine(sub, "User"));
                    }
                }
            }
            catch { }

            for (int ci = 0; ci < candidates.Count; ci++)
            {
                string cand = candidates[ci];
                if (string.IsNullOrEmpty(cand)) continue;
                if (!IsDirExists(cand)) continue;
                if (seenRoot.Add(FsUtil.Normalize(cand))) userRoots.Add(cand);
            }

            foreach (var root0 in userRoots)
            foreach (var userDir in Ls(root0))
            {
                string ws = Path.Combine(userDir, "workspace");
                foreach (var conv in Ls(ws))
                {
                    string name = Path.GetFileName(conv);
                    if (name.StartsWith("conv_", StringComparison.OrdinalIgnoreCase))
                        outList.Add(conv);
                }
            }
            return outList;
        }

        /// <summary>项目目录（开发残留规则用）</summary>
        public static List<string> ProjectRoots()
        {
            var p = Platform.Current;
            var list = new List<string>();
            list.Add("D:\\Projects");
            list.Add("D:\\Code");
            list.Add("D:\\work");
            list.Add(Path.Combine(p.Home, "Projects"));
            list.Add(Path.Combine(p.Dirs.Documents, "GitHub"));
            return list;
        }

        /* ------------------------- AI 项目根目录探测 ------------------------- */

        private static readonly string[] ProjectMarkers = new string[]
        {
            "build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts",
            "package.json", "pom.xml", "Cargo.toml", "go.mod", "pyproject.toml",
            "requirements.txt", "gradlew", ".git"
        };

        private static readonly Regex NotProjectDir = new Regex(
            @"^(windows|program files|program files \(x86\)|programdata|\$recycle\.bin|system volume information|appdata|node_modules|\.git|\.gradle|\.android|\.cache|\.vscode)$",
            RegexOptions.IgnoreCase);

        /// <summary>各盘根 + 用户主目录下扫一层，挑出看起来是项目的目录</summary>
        public static List<string> DetectProjectRoots()
        {
            var p = Platform.Current;
            var bases = new List<string>();
            var roots = Platform.ListRoots();
            for (int i = 0; i < roots.Count; i++) bases.Add(roots[i].Path);
            bases.Add(p.Home);

            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int b = 0; b < bases.Count; b++)
            {
                string[] subs;
                try { subs = Directory.GetDirectories(bases[b]); }
                catch { continue; }

                int checked_ = 0;
                for (int i = 0; i < subs.Length; i++)
                {
                    string name = Path.GetFileName(subs[i]);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (NotProjectDir.IsMatch(name)) continue;
                    if (checked_++ > 120) break;

                    for (int m = 0; m < ProjectMarkers.Length; m++)
                    {
                        string marker = Path.Combine(subs[i], ProjectMarkers[m]);
                        bool hit = ProjectMarkers[m] == ".git" ? Directory.Exists(marker) : FileExists(marker);
                        if (hit)
                        {
                            if (seen.Add(subs[i])) found.Add(subs[i]);
                            break;
                        }
                    }
                }
            }
            return found;
        }

        private static readonly HashSet<string> PkgStrongExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "apk", "aab", "ipa", "exe", "msi", "dmg", "pkg", "appimage", "deb", "rpm", "asar" };

        private static readonly HashSet<string> PkgWeakExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "zip", "7z", "rar", "jar", "war", "aar" };

        private static readonly Regex BuildOutRe = new Regex(
            @"[\\/](build|builds|dist|out|output|outputs|release|releases|target|artifacts|apk|apks)[\\/]",
            RegexOptions.IgnoreCase);

        private static readonly Regex NotArtifactRe = new Regex(
            @"[\\/](assets?|res|resources?|skills?|skill|src|lib|libs|docs?|doc|fonts?|images?|img|icons?|static|public|templates?|locales?|raw)[\\/]",
            RegexOptions.IgnoreCase);

        /* ------------------------------- 规则表 ------------------------------- */

        private static List<Rule> _all;

        public static List<Rule> All()
        {
            if (_all != null) return _all;
            var rules = new List<Rule>();

            /* ------------------------ AI 相关 ------------------------ */

            rules.Add(new Rule
            {
                Id = "ai-session-temp",
                Name = "AI 会话中间文件",
                Category = "ai",
                Icon = "sparkles",
                Risk = "safe",
                MinAgeDays = 0,
                Type = "locate",
                Desc = "AI 助手执行任务时生成的脚本、临时图片、测试文件，任务结束后没有保留价值。",
                Locate = delegate(ScanContext ctx)
                {
                    var items = new List<RawItem>();
                    foreach (var s in ListMarvisSessions())
                    {
                        string temp = Path.Combine(s, "temp");
                        if (!IsDirExists(temp)) continue;
                        // 正在用的会话别动，2 小时内改过的先跳过
                        try
                        {
                            if ((DateTime.Now - Directory.GetLastWriteTime(temp)).TotalHours < 2) continue;
                        }
                        catch { }
                        string conv = Path.GetFileName(s).Substring(5);
                        if (conv.Length > 8) conv = conv.Substring(0, 8);
                        items.Add(new RawItem
                        {
                            Path = temp,
                            Kind = "dir",
                            Name = "会话 " + conv + " 的临时文件",
                            Sub = temp
                        });
                    }
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-session-output",
                Name = "AI 会话产出物",
                Category = "ai",
                Icon = "doc",
                Risk = "review",
                MinAgeDays = 30,
                Type = "locate",
                Desc = "AI 帮你生成的成品文件（报告、图片、表格等）。默认不勾选，超过 30 天才列出。",
                Locate = delegate(ScanContext ctx)
                {
                    var items = new List<RawItem>();
                    foreach (var s in ListMarvisSessions())
                    {
                        string outDir = Path.Combine(s, "output");
                        if (!IsDirExists(outDir)) continue;
                        string conv = Path.GetFileName(s).Substring(5);
                        if (conv.Length > 8) conv = conv.Substring(0, 8);
                        items.Add(new RawItem
                        {
                            Path = outDir,
                            Kind = "dir",
                            Name = "会话 " + conv + " 的产出文件",
                            Sub = outDir
                        });
                    }
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-model-cache",
                Name = "AI 模型缓存",
                Category = "ai",
                Icon = "chip",
                Risk = "review",
                MinAgeDays = 7,
                Type = "locate",
                Desc = "本地跑 AI 时自动下载的模型权重，通常几十 GB。删掉不影响系统，但下次用要重新下载。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var items = new List<RawItem>();
                    items.Add(new RawItem { Path = p.Dirs.HuggingfaceCache, Kind = "dir", Name = "HuggingFace 模型缓存" });
                    items.Add(new RawItem { Path = p.Dirs.OllamaModels, Kind = "dir", Name = "Ollama 本地模型" });
                    items.Add(new RawItem { Path = p.Dirs.LmStudio, Kind = "dir", Name = "LM Studio 缓存" });
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-image-output",
                Name = "AI 绘图输出",
                Category = "ai",
                Icon = "image",
                Risk = "review",
                MinAgeDays = 7,
                Type = "locate",
                Desc = "ComfyUI / Stable Diffusion WebUI 的出图目录，动辄几千张废图。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var items = new List<RawItem>();
                    string a = Path.Combine(p.Dirs.ComfyUI, "output");
                    if (IsDirExists(a)) items.Add(new RawItem { Path = a, Kind = "dir", Name = "ComfyUI 出图" });
                    string b = Path.Combine(p.Dirs.StableDiffusion, "outputs");
                    if (IsDirExists(b)) items.Add(new RawItem { Path = b, Kind = "dir", Name = "SD WebUI 出图" });
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-coding-traces",
                Name = "AI 编程助手痕迹",
                Category = "ai",
                Icon = "code",
                Risk = "careful",
                MinAgeDays = 14,
                Type = "locate",
                Desc = "Aider / Cursor / Continue 等工具留下的历史记录与缓存。删掉会丢失这些工具的对话历史。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    return new List<RawItem>
                    {
                        new RawItem { Path = Path.Combine(p.Home, ".aider"), Kind = "dir", Name = "Aider 历史" },
                        new RawItem { Path = Path.Combine(p.Home, ".aider.input.history"), Kind = "file", Name = "Aider 输入历史" },
                        new RawItem { Path = Path.Combine(p.Home, ".continue"), Kind = "dir", Name = "Continue 缓存" },
                        new RawItem { Path = Path.Combine(p.Home, ".codeium"), Kind = "dir", Name = "Codeium 缓存" },
                        new RawItem { Path = Path.Combine(p.Dirs.AppData, "Cursor"), Kind = "dir", Name = "Cursor 数据" },
                        new RawItem { Path = Path.Combine(p.Dirs.Local, "Cursor", "CachedData"), Kind = "dir", Name = "Cursor 缓存" },
                        new RawItem { Path = Path.Combine(p.Dirs.AppData, "Code", "logs"), Kind = "dir", Name = "VS Code 日志" }
                    };
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-files-by-name",
                Name = "疑似 AI 生成的文件（按命名）",
                Category = "ai",
                Icon = "search",
                Risk = "review",
                Type = "hunt",
                MaxDepth = 4,
                Desc = "文件名带 AI 生成痕迹的文件，散落在下载、桌面、文档等目录。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Downloads);
                    list.Add(p.Dirs.Desktop);
                    list.Add(p.Dirs.Documents);
                    list.Add(p.Dirs.Pictures);
                    for (int i = 0; i < ctx.ExtraDirs.Count; i++) list.Add(ctx.ExtraDirs[i]);
                    var uniq = new List<string>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (string.IsNullOrEmpty(list[i])) continue;
                        if (seen.Add(FsUtil.Normalize(list[i]))) uniq.Add(list[i]);
                    }
                    return uniq;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    var hit = AiTraits.ByName(fullPath);
                    if (hit == null) return null;
                    var r = new RawHit();
                    r.Tags.Add(hit.Tag);
                    return r;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-files-by-content",
                Name = "疑似 AI 生成的文件（按内容）",
                Category = "ai",
                Icon = "scan",
                Risk = "review",
                Type = "hunt",
                MaxDepth = 4,
                MaxFileSize = 20L * 1024 * 1024,
                Desc = "正文写着「内容由AI生成」，或图片里藏着 Stable Diffusion / ComfyUI 生成参数的图片。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Downloads);
                    list.Add(p.Dirs.Desktop);
                    list.Add(p.Dirs.Documents);
                    list.Add(p.Dirs.Pictures);
                    for (int i = 0; i < ctx.ExtraDirs.Count; i++) list.Add(ctx.ExtraDirs[i]);
                    var uniq = new List<string>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (string.IsNullOrEmpty(list[i])) continue;
                        if (seen.Add(FsUtil.Normalize(list[i]))) uniq.Add(list[i]);
                    }
                    return uniq;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    var m = AiTraits.ByMetadata(fullPath);
                    if (m != null)
                    {
                        var r = new RawHit();
                        r.Tags.Add(m.Tag);
                        return r;
                    }
                    var c = AiTraits.ByContent(fullPath);
                    if (c != null)
                    {
                        var r2 = new RawHit();
                        r2.Tags.Add(c.Tag);
                        return r2;
                    }
                    return null;
                }
            });

            rules.Add(new Rule
            {
                Id = "ai-build-artifacts",
                Name = "AI 项目的安装包与构建产物",
                Category = "ai",
                Icon = "box",
                Risk = "review",
                MinAgeDays = 0,
                Type = "hunt",
                MaxDepth = 7,
                SkipDirs = new string[] { "node_modules", ".git", ".gradle", ".idea", ".vscode", "venv", ".venv", "__pycache__", "obj", "DerivedData", "Pods" },
                Desc = "你让 AI 做的项目每构建一次就吐一个安装包，堆在 build / dist / release 或者「我的APK」这类目录里。同一个目录只留最新 1 个，旧的都能清。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < p.ProjectDirs.Count; i++)
                    {
                        if (string.IsNullOrEmpty(p.ProjectDirs[i])) continue;
                        list.Add(p.ProjectDirs[i]);
                        known.Add(FsUtil.Normalize(p.ProjectDirs[i]));
                    }
                    foreach (var d in DetectProjectRoots())
                    {
                        if (known.Add(FsUtil.Normalize(d))) list.Add(d);
                    }
                    for (int i = 0; i < ctx.ExtraDirs.Count; i++)
                    {
                        if (string.IsNullOrEmpty(ctx.ExtraDirs[i])) continue;
                        if (known.Add(FsUtil.Normalize(ctx.ExtraDirs[i]))) list.Add(ctx.ExtraDirs[i]);
                    }
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsFile) return null;
                    string e = FsUtil.Ext(fullPath);
                    bool strong = PkgStrongExt.Contains(e);
                    bool weak = PkgWeakExt.Contains(e);
                    if (!strong && !weak) return null;

                    if (NotArtifactRe.IsMatch(fullPath)) return null;
                    if (!strong && !BuildOutRe.IsMatch(fullPath)) return null;

                    var r = new RawHit();
                    r.Tags.Add(strong ? ("安装包 ." + e) : ("构建输出 ." + e));
                    return r;
                },
                PostFilter = delegate(List<ScanItem> items)
                {
                    const int KEEP_NEWEST = 1;
                    var groups = new Dictionary<string, List<ScanItem>>(StringComparer.OrdinalIgnoreCase);
                    var order = new List<string>();
                    for (int i = 0; i < items.Count; i++)
                    {
                        string dir;
                        try { dir = Path.GetDirectoryName(items[i].Path); }
                        catch { dir = ""; }
                        if (dir == null) dir = "";
                        if (!groups.ContainsKey(dir))
                        {
                            groups[dir] = new List<ScanItem>();
                            order.Add(dir);
                        }
                        groups[dir].Add(items[i]);
                    }
                    var outList = new List<ScanItem>();
                    for (int gi = 0; gi < order.Count; gi++)
                    {
                        var list = groups[order[gi]];
                        list.Sort(delegate(ScanItem a, ScanItem b) { return b.Mtime.CompareTo(a.Mtime); });
                        for (int i = KEEP_NEWEST; i < list.Count; i++) outList.Add(list[i]);
                    }
                    return outList;
                }
            });

            /* ------------------------ 系统垃圾 ------------------------ */

            rules.Add(new Rule
            {
                Id = "sys-temp",
                Name = "临时文件",
                Category = "system",
                Icon = "clock",
                Risk = "safe",
                MinAgeDays = 0,
                Type = "locate",
                Desc = "系统和软件运行产生的临时文件，可以放心清理。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var items = new List<RawItem>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    string t1 = p.Temp;
                    if (!string.IsNullOrEmpty(t1) && seen.Add(FsUtil.Normalize(t1)))
                        items.Add(new RawItem { Path = t1, Kind = "dir", Name = "用户临时文件" });

                    string t2 = Environment.GetEnvironmentVariable("TMP");
                    if (!string.IsNullOrEmpty(t2) && seen.Add(FsUtil.Normalize(t2)))
                        items.Add(new RawItem { Path = t2, Kind = "dir", Name = "用户临时文件（TMP）" });

                    string t3 = Path.Combine(p.SysRoot, "Temp");
                    if (seen.Add(FsUtil.Normalize(t3)))
                        items.Add(new RawItem { Path = t3, Kind = "dir", Name = "系统临时文件", Risk = "review" });

                    string t4 = Path.Combine(p.SysRoot, "Prefetch");
                    if (seen.Add(FsUtil.Normalize(t4)))
                        items.Add(new RawItem { Path = t4, Kind = "dir", Name = "预读取缓存", Risk = "review" });

                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "sys-crash",
                Name = "崩溃转储",
                Category = "system",
                Icon = "alert",
                Risk = "review",
                MinAgeDays = 1,
                Type = "locate",
                Desc = "程序崩溃时留下的转储文件，单个可能几个 GB。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var items = new List<RawItem>();
                    items.Add(new RawItem { Path = p.Dirs.CrashDumps, Kind = "dir", Name = "程序崩溃转储" });
                    items.Add(new RawItem { Path = p.Dirs.Wer, Kind = "dir", Name = "Windows 错误报告" });
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "sys-cache",
                Name = "缩略图缓存",
                Category = "system",
                Icon = "image",
                Risk = "safe",
                MinAgeDays = 3,
                Type = "locate",
                Desc = "系统给图片视频生成的小缩略图，删了会自动重建。",
                Locate = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var items = new List<RawItem>();
                    items.Add(new RawItem { Path = p.Dirs.InetCache, Kind = "dir", Name = "网页缓存" });
                    items.Add(new RawItem
                    {
                        Path = Path.Combine(p.Dirs.ThumbnailCache, "thumbcache_*.db"),
                        Kind = "glob",
                        Name = "缩略图数据库"
                    });
                    return items;
                }
            });

            rules.Add(new Rule
            {
                Id = "sys-logs",
                Name = "旧日志文件",
                Category = "system",
                Icon = "doc",
                Risk = "review",
                MinAgeDays = 30,
                Type = "hunt",
                MaxDepth = 3,
                Desc = "软件写的运行日志，超过 30 天没动过的。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Local);
                    list.Add(p.Dirs.AppData);
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsFile) return null;
                    if (!fullPath.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) return null;
                    if (meta.Size < 1024) return null;
                    var r = new RawHit();
                    r.Tags.Add("日志文件");
                    return r;
                }
            });

            rules.Add(new Rule
            {
                Id = "sys-recycle",
                Name = "回收站",
                Category = "system",
                Icon = "trash",
                Risk = "careful",
                Type = "special",
                Special = "recycle-bin",
                Desc = "回收站里的东西。清空后无法恢复，只能通过系统的清空接口处理。"
            });

            rules.Add(new Rule
            {
                Id = "sys-empty-dirs",
                Name = "空文件夹",
                Category = "system",
                Icon = "folder",
                Risk = "review",
                Type = "hunt",
                MaxDepth = 4,
                DirsOnly = true,
                Desc = "里面什么都没有的空文件夹，一般软件卸载后剩下的空壳。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Downloads);
                    list.Add(p.Dirs.Desktop);
                    list.Add(p.Dirs.Documents);
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsDir) return null;
                    try
                    {
                        var di = new DirectoryInfo(fullPath);
                        if (di.GetFileSystemInfos().Length > 0) return null;
                    }
                    catch { return null; }
                    var r = new RawHit();
                    r.Tags.Add("空文件夹");
                    return r;
                }
            });

            /* ------------------------ 开发残留 ------------------------ */

            rules.Add(new Rule
            {
                Id = "dev-pycache",
                Name = "Python 字节码缓存",
                Category = "dev",
                Icon = "code",
                Risk = "safe",
                MinAgeDays = 1,
                Type = "hunt",
                MaxDepth = 6,
                DirsOnly = true,
                Desc = "__pycache__ / .pytest_cache 等，删掉下次运行自动重建，完全无害。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = ProjectRoots();
                    list.Add(p.Dirs.Documents);
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsDir) return null;
                    string baseName;
                    try { baseName = Path.GetFileName(fullPath).ToLowerInvariant(); }
                    catch { return null; }
                    if (baseName == "__pycache__" || baseName == ".pytest_cache" || baseName == ".mypy_cache"
                        || baseName == ".ruff_cache" || baseName == ".ipynb_checkpoints")
                    {
                        var r = new RawHit();
                        r.Tags.Add("Python 缓存");
                        return r;
                    }
                    return null;
                }
            });

            rules.Add(new Rule
            {
                Id = "dev-build-output",
                Name = "构建输出目录",
                Category = "dev",
                Icon = "box",
                Risk = "careful",
                MinAgeDays = 14,
                Type = "hunt",
                MaxDepth = 4,
                DirsOnly = true,
                Desc = "build / dist / out / target 等编译输出，删掉需要重新编译，源码不受影响。",
                Dirs = delegate(ScanContext ctx)
                {
                    return ProjectRoots();
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsDir) return null;
                    string low = fullPath.ToLowerInvariant();
                    if (low.IndexOf("node_modules", StringComparison.Ordinal) >= 0) return null;
                    if (low.IndexOf(".gradle", StringComparison.Ordinal) >= 0) return null;
                    string baseName;
                    try { baseName = Path.GetFileName(fullPath).ToLowerInvariant(); }
                    catch { return null; }
                    if (baseName == "build" || baseName == "dist" || baseName == "out" || baseName == "target"
                        || baseName == ".next" || baseName == ".nuxt")
                    {
                        var r = new RawHit();
                        r.Tags.Add("构建产物");
                        return r;
                    }
                    return null;
                }
            });

            /* ------------------------ 其他大件 ------------------------ */

            rules.Add(new Rule
            {
                Id = "big-files",
                Name = "超大文件",
                Category = "extra",
                Icon = "alert",
                Risk = "careful",
                Type = "hunt",
                MaxDepth = 5,
                Desc = "单个超过 200 MB 的文件。只列出来给你看，删不删由你决定。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Downloads);
                    list.Add(p.Dirs.Documents);
                    list.Add(p.Dirs.Videos);
                    list.Add(p.Dirs.Desktop);
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsFile) return null;
                    long limit = 200L * 1024 * 1024;
                    var cfg = Config.Get();
                    if (cfg.LargeFileMB > 0) limit = (long)cfg.LargeFileMB * 1024 * 1024;
                    if (meta.Size < limit) return null;
                    var r = new RawHit();
                    r.Tags.Add("超大文件");
                    return r;
                }
            });

            rules.Add(new Rule
            {
                Id = "old-installers",
                Name = "旧安装包",
                Category = "extra",
                Icon = "box",
                Risk = "review",
                MinAgeDays = 30,
                Type = "hunt",
                MaxDepth = 3,
                Desc = "下载目录里超过 30 天的安装包和压缩包，装完基本就不再需要了。",
                Dirs = delegate(ScanContext ctx)
                {
                    var p = Platform.Current;
                    var list = new List<string>();
                    list.Add(p.Dirs.Downloads);
                    return list;
                },
                Match = delegate(string fullPath, FileMeta meta)
                {
                    if (!meta.IsFile) return null;
                    string low = fullPath.ToLowerInvariant();
                    string[] exts = new string[] { ".exe", ".msi", ".msix", ".dmg", ".pkg", ".deb", ".rpm", ".appimage", ".zip", ".7z", ".rar", ".iso" };
                    bool ok = false;
                    for (int i = 0; i < exts.Length; i++)
                    {
                        if (low.EndsWith(exts[i], StringComparison.Ordinal)) { ok = true; break; }
                    }
                    if (!ok) return null;
                    double ageDays = (DateTime.UtcNow - meta.MTime).TotalDays;
                    if (ageDays < 30) return null;
                    var r = new RawHit();
                    r.Tags.Add("旧安装包");
                    return r;
                }
            });

            _all = rules;
            return _all;
        }

        public static List<CategoryInfo> CategoriesOf(List<Rule> rules)
        {
            var seen = new Dictionary<string, CategoryInfo>();
            var order = new List<string>();
            for (int i = 0; i < rules.Count; i++)
            {
                if (!seen.ContainsKey(rules[i].Category))
                {
                    CategoryInfo c;
                    if (Categories.TryGetValue(rules[i].Category, out c)) seen[rules[i].Category] = c;
                    else seen[rules[i].Category] = new CategoryInfo { Key = rules[i].Category, Name = rules[i].Category, Order = 99 };
                    order.Add(rules[i].Category);
                }
            }
            var list = new List<CategoryInfo>();
            for (int i = 0; i < order.Count; i++) list.Add(seen[order[i]]);
            list.Sort(delegate(CategoryInfo a, CategoryInfo b) { return a.Order.CompareTo(b.Order); });
            return list;
        }
    }
}