using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Sweep.Core
{
    public class ScanProgress
    {
        public int Percent;
        public string Phase = "scanning";
        public string CurrentRule = "";
        public string CurrentPath = "";
        public int FoundCount;
        public long FoundSize;
        public string FoundSizeText = "0 B";
        public int RuleIndex;
        public int RuleTotal;
        public long Elapsed;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["percent"] = Percent;
            d["phase"] = Phase;
            d["currentRule"] = CurrentRule;
            d["currentPath"] = CurrentPath;
            d["foundCount"] = FoundCount;
            d["foundSize"] = FoundSize;
            d["foundSizeText"] = FoundSizeText;
            d["ruleIndex"] = RuleIndex;
            d["ruleTotal"] = RuleTotal;
            d["elapsed"] = Elapsed;
            return d;
        }
    }

    /// <summary>扫描调度核心：跑规则 → 安全过滤 → 统计大小 → 输出进度和结果</summary>
    public static class Scanner
    {
        /// <summary>展开简单 glob（仅支持 * 通配）</summary>
        public static List<string> ExpandGlob(string pattern)
        {
            var result = new List<string>();
            if (pattern.IndexOf('*') < 0)
            {
                result.Add(pattern);
                return result;
            }
            string dir;
            string baseName;
            try
            {
                dir = Path.GetDirectoryName(pattern);
                baseName = Path.GetFileName(pattern);
            }
            catch
            {
                return result;
            }
            if (string.IsNullOrEmpty(dir)) return result;

            string escaped = Regex.Escape(baseName).Replace("\\*", ".*");
            var re = new Regex("^" + escaped + "$", RegexOptions.IgnoreCase);
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { return result; }
            for (int i = 0; i < files.Length; i++)
            {
                if (re.IsMatch(Path.GetFileName(files[i]))) result.Add(files[i]);
            }
            return result;
        }

        private static bool AgeOk(DateTime mtime, int minAgeDays)
        {
            if (minAgeDays <= 0) return true;
            if (mtime == DateTime.MinValue) return false;
            return (DateTime.UtcNow - mtime).TotalDays >= minAgeDays;
        }

        private static ScanItem BuildItem(Rule rule, RawItem raw, PlatformInfo platform)
        {
            if (raw == null || string.IsNullOrEmpty(raw.Path)) return null;
            string target = raw.Path;
            if (!Safety.CanTouch(target)) return null;
            if (Safety.DenyReason(target) != null) return null;

            string risk = Safety.ResolveRisk(target, raw.Risk != null ? raw.Risk : rule.Risk);
            if (risk == null) return null;

            if (raw.NeedAdmin && !platform.IsElevated()) return null;

            if (!FsUtil.Exists(target)) return null;
            DateTime mtime = FsUtil.MTime(target);
            if (!AgeOk(mtime, rule.MinAgeDays)) return null;

            var agg = FsUtil.SizeWithBudget(target, 4000);

            if (agg.Size == 0 && agg.FileCount == 0 && rule.Id != "sys-empty-dirs") return null;

            var item = new ScanItem();
            item.Id = rule.Id + "::" + target;
            item.RuleId = rule.Id;
            item.RuleName = rule.Name;
            item.Category = rule.Category;
            item.Icon = rule.Icon;
            item.Path = target;
            item.Name = !string.IsNullOrEmpty(raw.Name) ? raw.Name : SafeName(target);
            item.Sub = !string.IsNullOrEmpty(raw.Sub) ? raw.Sub : SafeDirName(target);
            item.Kind = (raw.Kind == "file" || File.Exists(target)) ? "file" : "dir";
            item.Size = agg.Size;
            item.FileCount = agg.FileCount;
            item.SizeText = FsUtil.FormatBytes(agg.Size);
            item.Mtime = Json.ToUnixMs(mtime);
            item.Risk = risk;
            item.RiskLabel = Explain.RiskTextOf(risk).Label;
            item.Explain = Explain.Of(rule.Id);
            item.Hint = Explain.HintOf(rule.Id, item.SizeText);
            item.Tags = raw.Tags != null ? raw.Tags : new List<string>();
            return item;
        }

        private static string SafeName(string p)
        {
            try { return Path.GetFileName(p); }
            catch { return p; }
        }

        private static string SafeDirName(string p)
        {
            try { return Path.GetDirectoryName(p); }
            catch { return ""; }
        }

        private static List<ScanItem> RunLocate(Rule rule, PlatformInfo platform, ScanContext ctx)
        {
            var items = new List<ScanItem>();
            List<RawItem> raws;
            try { raws = rule.Locate != null ? rule.Locate(ctx) : new List<RawItem>(); }
            catch { return items; }

            for (int i = 0; i < raws.Count; i++)
            {
                if (ctx.Cancelled) break;
                var raw = raws[i];
                if (raw == null || string.IsNullOrEmpty(raw.Path)) continue;

                List<string> paths;
                if (raw.Kind == "glob") paths = ExpandGlob(raw.Path);
                else { paths = new List<string>(); paths.Add(raw.Path); }

                for (int k = 0; k < paths.Count; k++)
                {
                    var item = BuildItem(rule, new RawItem
                    {
                        Path = paths[k],
                        Kind = raw.Kind,
                        Name = raw.Name,
                        Sub = raw.Sub,
                        Risk = raw.Risk,
                        NeedAdmin = raw.NeedAdmin,
                        Tags = raw.Tags
                    }, platform);
                    if (item != null) items.Add(item);
                }
            }
            return items;
        }

        /// <summary>递归遍历目录（广度优先，跳过符号链接）</summary>
        private static List<WalkEntry> Walk(string root, int maxDepth, int maxEntries, Func<string, bool> shouldSkip, Action<string> onDir, ScanContext ctx)
        {
            var outList = new List<WalkEntry>();
            var queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(root, 0));
            int count = 0;

            while (queue.Count > 0)
            {
                if (ctx.Cancelled) return outList;
                var cur = queue.Dequeue();
                string dir = cur.Key;
                int depth = cur.Value;

                string[] subDirs;
                string[] files;
                try
                {
                    subDirs = Directory.GetDirectories(dir);
                    files = Directory.GetFiles(dir);
                }
                catch { continue; }

                if (onDir != null) onDir(dir);

                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (ctx.Cancelled) return outList;
                    if (count >= maxEntries) return outList;
                    string full = subDirs[i];
                    bool skip = false;
                    if (shouldSkip != null) { try { skip = shouldSkip(full); } catch { skip = false; } }
                    if (skip) continue;
                    try
                    {
                        var di = new DirectoryInfo(full);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }

                    count++;
                    var e = new WalkEntry();
                    e.Path = full;
                    e.Name = SafeName(full);
                    e.IsDir = true;
                    e.IsFile = false;
                    e.Depth = depth + 1;
                    outList.Add(e);

                    if (depth + 1 < maxDepth) queue.Enqueue(new KeyValuePair<string, int>(full, depth + 1));
                }

                for (int i = 0; i < files.Length; i++)
                {
                    if (ctx.Cancelled) return outList;
                    if (count >= maxEntries) return outList;
                    string full = files[i];
                    bool skip = false;
                    if (shouldSkip != null) { try { skip = shouldSkip(full); } catch { skip = false; } }
                    if (skip) continue;

                    count++;
                    var e = new WalkEntry();
                    e.Path = full;
                    e.Name = SafeName(full);
                    e.IsDir = false;
                    e.IsFile = true;
                    e.Depth = depth + 1;
                    outList.Add(e);
                }
            }
            return outList;
        }

        private static List<ScanItem> RunHunt(Rule rule, PlatformInfo platform, ScanContext ctx)
        {
            var items = new List<ScanItem>();
            List<string> dirs;
            try { dirs = rule.Dirs != null ? rule.Dirs(ctx) : new List<string>(); }
            catch { return items; }

            var skipSegs = new List<string>();
            if (rule.SkipDirs != null)
            {
                for (int i = 0; i < rule.SkipDirs.Length; i++) skipSegs.Add(rule.SkipDirs[i].ToLowerInvariant());
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int d = 0; d < dirs.Count; d++)
            {
                if (ctx.Cancelled) break;
                string root = dirs[d];
                if (string.IsNullOrEmpty(root)) continue;
                if (!FsUtil.IsDir(root)) continue;

                var matchedDirs = new List<string>();

                Func<string, bool> shouldSkip = delegate(string full)
                {
                    string low = full.ToLowerInvariant();
                    for (int i = 0; i < ctx.ExcludeDirs.Count; i++)
                    {
                        if (string.IsNullOrEmpty(ctx.ExcludeDirs[i])) continue;
                        if (low.StartsWith(ctx.ExcludeDirs[i].ToLowerInvariant())) return true;
                    }
                    for (int i = 0; i < skipSegs.Count; i++)
                    {
                        string seg = skipSegs[i];
                        if (low.IndexOf("\\" + seg + "\\", StringComparison.Ordinal) >= 0) return true;
                        if (low.IndexOf("/" + seg + "/", StringComparison.Ordinal) >= 0) return true;
                        if (low.EndsWith("\\" + seg, StringComparison.Ordinal)) return true;
                        if (low.EndsWith("/" + seg, StringComparison.Ordinal)) return true;
                    }
                    for (int i = 0; i < matchedDirs.Count; i++)
                    {
                        if (low.StartsWith(matchedDirs[i].ToLowerInvariant() + "\\")) return true;
                    }
                    return false;
                };

                var entries = Walk(root, rule.MaxDepth, 60000, shouldSkip, ctx.OnDir, ctx);

                for (int i = 0; i < entries.Count; i++)
                {
                    if (ctx.Cancelled) break;
                    var entry = entries[i];
                    if (rule.DirsOnly && !entry.IsDir) continue;
                    if (!rule.DirsOnly && !entry.IsFile) continue;

                    var meta = new FileMeta();
                    meta.IsDir = entry.IsDir;
                    meta.IsFile = entry.IsFile;
                    try
                    {
                        if (entry.IsDir)
                        {
                            meta.MTime = Directory.GetLastWriteTimeUtc(entry.Path);
                            meta.Size = 0;
                        }
                        else
                        {
                            var fi = new FileInfo(entry.Path);
                            meta.Size = fi.Length;
                            meta.MTime = fi.LastWriteTimeUtc;
                        }
                    }
                    catch { continue; }

                    if (!AgeOk(meta.MTime, rule.MinAgeDays)) continue;
                    if (rule.MaxFileSize > 0 && meta.Size > rule.MaxFileSize) continue;

                    RawHit hit = null;
                    try { hit = rule.Match != null ? rule.Match(entry.Path, meta) : null; }
                    catch { hit = null; }
                    if (hit == null) continue;

                    if (entry.IsDir) matchedDirs.Add(entry.Path);

                    if (Safety.DenyReason(entry.Path) != null) continue;
                    if (!Safety.CanTouch(entry.Path)) continue;
                    string risk = Safety.ResolveRisk(entry.Path, hit.Risk != null ? hit.Risk : rule.Risk);
                    if (risk == null) continue;

                    long size = hit.Size;
                    int fileCount = 1;
                    if (size < 0)
                    {
                        var agg = entry.IsDir
                            ? FsUtil.SizeWithBudget(entry.Path, 2000)
                            : new FsUtil.SizeAgg { Size = meta.Size, FileCount = 1 };
                        size = agg.Size;
                        fileCount = agg.FileCount;
                    }

                    if (!seen.Add(entry.Path)) continue;

                    var item = new ScanItem();
                    item.Id = rule.Id + "::" + entry.Path;
                    item.RuleId = rule.Id;
                    item.RuleName = rule.Name;
                    item.Category = rule.Category;
                    item.Icon = rule.Icon;
                    item.Path = entry.Path;
                    item.Name = entry.Name;
                    item.Sub = SafeDirName(entry.Path);
                    item.Kind = entry.IsDir ? "dir" : "file";
                    item.Size = size;
                    item.FileCount = fileCount;
                    item.SizeText = FsUtil.FormatBytes(size);
                    item.Mtime = Json.ToUnixMs(meta.MTime);
                    item.Risk = risk;
                    item.RiskLabel = Explain.RiskTextOf(risk).Label;
                    item.Explain = Explain.Of(rule.Id);
                    item.Hint = Explain.HintOf(rule.Id, item.SizeText);
                    item.Tags = hit.Tags != null ? hit.Tags : new List<string>();
                    items.Add(item);
                }
            }

            if (rule.PostFilter != null) return rule.PostFilter(items);
            return items;
        }

        /// <summary>特殊规则：回收站（只统计大小，清空走专用接口）</summary>
        private static List<ScanItem> RunSpecial(Rule rule, PlatformInfo platform, ScanContext ctx)
        {
            var items = new List<ScanItem>();
            if (rule.Special != "recycle-bin") return items;

            foreach (var drive in DriveInfo.GetDrives())
            {
                if (ctx.Cancelled) break;
                try
                {
                    if (!drive.IsReady) continue;
                }
                catch { continue; }

                string bin = Path.Combine(drive.Name, "$Recycle.Bin");
                if (!FsUtil.IsDir(bin)) continue;

                var agg = FsUtil.SizeWithBudget(bin, 3000);
                if (agg.Size <= 0) continue;

                string letter = drive.Name.Substring(0, 1);
                var item = new ScanItem();
                item.Id = rule.Id + "::" + bin;
                item.RuleId = rule.Id;
                item.RuleName = rule.Name;
                item.Category = rule.Category;
                item.Icon = rule.Icon;
                item.Path = bin;
                item.Name = "回收站 (" + letter + ":)";
                item.Sub = "系统回收站";
                item.Kind = "dir";
                item.Size = agg.Size;
                item.FileCount = agg.FileCount;
                item.SizeText = FsUtil.FormatBytes(agg.Size);
                item.Mtime = Json.ToUnixMs(DateTime.UtcNow);
                item.Risk = "careful";
                item.RiskLabel = Explain.RiskTextOf("careful").Label;
                item.Explain = Explain.Of(rule.Id);
                item.Hint = Explain.HintOf(rule.Id, item.SizeText);
                item.Tags = new List<string> { "需通过系统清空" };
                item.Special = "recycle-bin";
                items.Add(item);
            }
            return items;
        }

        public static List<ScanGroup> GroupByRule(List<ScanItem> items)
        {
            var map = new Dictionary<string, ScanGroup>();
            var order = new List<string>();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                ScanGroup g;
                if (!map.TryGetValue(it.RuleId, out g))
                {
                    var risk = Explain.RiskTextOf(it.Risk);
                    g = new ScanGroup();
                    g.RuleId = it.RuleId;
                    g.RuleName = it.RuleName;
                    g.Category = it.Category;
                    g.Icon = it.Icon;
                    g.Risk = it.Risk;
                    g.RiskLabel = risk.Label;
                    g.RiskHint = risk.Hint;
                    g.Explain = Explain.Of(it.RuleId);
                    map[it.RuleId] = g;
                    order.Add(it.RuleId);
                }
                g.Size += it.Size;
                g.Count++;
                g.Items.Add(it);
            }
            var list = new List<ScanGroup>();
            for (int i = 0; i < order.Count; i++)
            {
                var g = map[order[i]];
                g.SizeText = FsUtil.FormatBytes(g.Size);
                list.Add(g);
            }
            list.Sort(delegate(ScanGroup a, ScanGroup b) { return b.Size.CompareTo(a.Size); });
            return list;
        }

        public static ScanResult Scan(List<string> ruleIds, List<string> categories, ScanContext ctx, Action<ScanProgress> onProgress)
        {
            var startedAt = DateTime.UtcNow;
            var platform = Platform.Current;
            var cfg = Config.Get();

            var rules = Rules.All();
            if (ruleIds != null && ruleIds.Count > 0)
                rules = rules.FindAll(delegate(Rule r) { return ruleIds.Contains(r.Id); });
            if (categories != null && categories.Count > 0)
                rules = rules.FindAll(delegate(Rule r) { return categories.Contains(r.Category); });
            if (cfg.DisabledRules != null && cfg.DisabledRules.Count > 0)
                rules = rules.FindAll(delegate(Rule r) { return !cfg.DisabledRules.Contains(r.Id); });

            if (ctx.ExtraDirs == null || ctx.ExtraDirs.Count == 0) ctx.ExtraDirs = cfg.CustomScanDirs;
            if (ctx.ExcludeDirs == null || ctx.ExcludeDirs.Count == 0) ctx.ExcludeDirs = cfg.ExcludeDirs;

            var allItems = new List<ScanItem>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var progress = new ScanProgress();
            progress.RuleTotal = rules.Count;

            for (int i = 0; i < rules.Count; i++)
            {
                if (ctx.Cancelled) break;
                var rule = rules[i];
                progress.RuleIndex = i;
                progress.CurrentRule = rule.Name;
                progress.Percent = (int)Math.Round(i * 100.0 / Math.Max(rules.Count, 1));
                progress.FoundCount = allItems.Count;
                progress.Elapsed = (long)(DateTime.UtcNow - startedAt).TotalMilliseconds;
                if (onProgress != null) onProgress(progress);

                List<ScanItem> result = new List<ScanItem>();
                try
                {
                    if (rule.Type == "locate") result = RunLocate(rule, platform, ctx);
                    else if (rule.Type == "hunt") result = RunHunt(rule, platform, ctx);
                    else if (rule.Type == "special") result = RunSpecial(rule, platform, ctx);
                }
                catch { result = new List<ScanItem>(); }

                for (int k = 0; k < result.Count; k++)
                {
                    var found = result[k];
                    string key = FsUtil.FileKey(found.Path);
                    if (string.IsNullOrEmpty(key))
                        key = "p:" + (found.Path ?? "").TrimEnd('\\').ToLowerInvariant();
                    if (!seenKeys.Add(key)) continue;   // 同一份数据被多个路径指到，只留一条
                    allItems.Add(found);
                }

                long sz = 0;
                for (int k = 0; k < allItems.Count; k++) sz += allItems[k].Size;
                progress.RuleIndex = i + 1;
                progress.Percent = (int)Math.Round((i + 1) * 100.0 / Math.Max(rules.Count, 1));
                progress.FoundCount = allItems.Count;
                progress.FoundSize = sz;
                progress.FoundSizeText = FsUtil.FormatBytes(sz);
                if (onProgress != null) onProgress(progress);
            }

            allItems.Sort(delegate(ScanItem a, ScanItem b) { return b.Size.CompareTo(a.Size); });

            long total = 0;
            for (int i = 0; i < allItems.Count; i++) total += allItems[i].Size;

            var byCat = new Dictionary<string, long>();
            var byCatCount = new Dictionary<string, int>();
            for (int i = 0; i < allItems.Count; i++)
            {
                var it = allItems[i];
                if (!byCat.ContainsKey(it.Category)) { byCat[it.Category] = 0; byCatCount[it.Category] = 0; }
                byCat[it.Category] += it.Size;
                byCatCount[it.Category]++;
            }

            var result2 = new ScanResult();
            result2.StartedAt = Json.ToUnixMs(startedAt);
            result2.DurationMs = (long)(DateTime.UtcNow - startedAt).TotalMilliseconds;
            result2.Aborted = ctx.Cancelled;
            result2.PlatformName = platform.Platform;
            result2.Items = allItems;
            result2.TotalSize = total;
            result2.TotalSizeText = FsUtil.FormatBytes(total);
            result2.TotalCount = allItems.Count;
            result2.Groups = GroupByRule(allItems);

            foreach (var c in Rules.CategoriesOf(rules))
            {
                var cat = new CategoryInfo();
                cat.Key = c.Key; cat.Name = c.Name; cat.Icon = c.Icon; cat.Order = c.Order;
                cat.Color = c.Color; cat.Desc = c.Desc;
                cat.Size = byCat.ContainsKey(c.Key) ? byCat[c.Key] : 0;
                cat.Count = byCatCount.ContainsKey(c.Key) ? byCatCount[c.Key] : 0;
                cat.SizeText = FsUtil.FormatBytes(cat.Size);
                result2.Categories.Add(cat);
            }

            if (onProgress != null)
            {
                var done = new ScanProgress();
                done.Percent = 100;
                done.Phase = "done";
                done.FoundCount = allItems.Count;
                done.FoundSize = total;
                done.FoundSizeText = result2.TotalSizeText;
                done.Elapsed = result2.DurationMs;
                done.RuleTotal = rules.Count;
                done.RuleIndex = rules.Count;
                onProgress(done);
            }

            return result2;
        }

        public static Dictionary<string, object> ListRules()
        {
            var all = Rules.All();
            var cats = new List<object>();
            foreach (var c in Rules.CategoriesOf(all)) cats.Add(c.ToMap());

            var list = new List<object>();
            for (int i = 0; i < all.Count; i++)
            {
                var r = all[i];
                var risk = Explain.RiskTextOf(r.Risk);
                var d = new Dictionary<string, object>();
                d["id"] = r.Id;
                d["name"] = r.Name;
                d["category"] = r.Category;
                d["icon"] = r.Icon;
                d["risk"] = r.Risk;
                d["riskLabel"] = risk.Label;
                d["riskHint"] = risk.Hint;
                d["desc"] = r.Desc;
                d["explain"] = new Dictionary<string, object>
                {
                    { "hint", Explain.Of(r.Id).Hint },
                    { "what", Explain.Of(r.Id).What },
                    { "effect", Explain.Of(r.Id).Effect },
                    { "keep", Explain.Of(r.Id).Keep }
                };
                list.Add(d);
            }

            var outMap = new Dictionary<string, object>();
            outMap["categories"] = cats;
            outMap["rules"] = list;
            return outMap;
        }
    }
}