using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Sweep.Core
{
    public class FailureInfo
    {
        public string Name;
        public string Path;
        public string Reason;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["name"] = Name;
            d["path"] = Path;
            d["reason"] = Reason;
            return d;
        }
    }

    public class ManifestEntry
    {
        public string OriginalPath;
        public string StoredPath;
        public string Name;
        public long Size;
        public int FileCount;
        public string RuleId;
        public string RuleName;
        public string Category;
        public long QuarantinedAt;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["originalPath"] = OriginalPath;
            d["storedPath"] = StoredPath;
            d["name"] = Name;
            d["size"] = Size;
            d["fileCount"] = FileCount;
            d["ruleId"] = RuleId;
            d["ruleName"] = RuleName;
            d["category"] = Category;
            d["quarantinedAt"] = QuarantinedAt;
            return d;
        }
    }

    public class BatchInfo
    {
        public string BatchId;
        public string Dir;
        public long CreatedAt;
        public int Count;
        public long Size;
        public string SizeText;
        public List<ManifestEntry> Entries = new List<ManifestEntry>();

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["batchId"] = BatchId;
            d["dir"] = Dir;
            d["createdAt"] = CreatedAt;
            d["count"] = Count;
            d["size"] = Size;
            d["sizeText"] = SizeText;
            var arr = new List<object>();
            for (int i = 0; i < Entries.Count; i++) arr.Add(Entries[i].ToMap());
            d["entries"] = arr;
            return d;
        }
    }

    /// <summary>隔离区：安全删除的核心。一律先搬进来，误删可还原</summary>
    public static class QuarantineService
    {
        /// <summary>自检时可临时改隔离区位置，正常运行时为 null</summary>
        public static string RootOverride;

        public static string Root()
        {
            if (!string.IsNullOrEmpty(RootOverride)) return RootOverride;

            // 1) 用户自己指定过就用用户的
            try
            {
                string custom = Config.Get().QuarantineDir;
                if (!string.IsNullOrEmpty(custom)) return custom;
            }
            catch { }

            // 2) 自动挑一块非系统盘，优先剩余空间最大的那块，别再往系统盘塞
            try
            {
                string best = PickBestDrive();
                if (!string.IsNullOrEmpty(best)) return best;
            }
            catch { }

            // 3) 只有一块盘才退回本机应用数据目录
            var p = Platform.Current;
            return Path.Combine(p.Dirs.Local, "AISweep", "Quarantine");
        }

        /// <summary>自动选一块最合适的非系统盘当作隔离区位置</summary>
        private static string PickBestDrive()
        {
            string sysDrive = null;
            try
            {
                sysDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            }
            catch { }

            var roots = Platform.ListRoots();
            string bestPath = null;
            long bestFree = -1;

            foreach (var r in roots)
            {
                try
                {
                    if (string.IsNullOrEmpty(r.Path)) continue;
                    if (!r.Path.EndsWith("\\") && !r.Path.EndsWith("/")) { }
                    // 跳过系统盘
                    if (!string.IsNullOrEmpty(sysDrive)
                        && r.Path.TrimEnd('\\').Equals(sysDrive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (r.Free <= 0) continue;
                    if (r.Free < 1024L * 1024L * 512L) continue; // 少于 512 MB 不用

                    string candidate = Path.Combine(r.Path, "AISweep-Quarantine");
                    if (r.Free > bestFree)
                    {
                        bestFree = r.Free;
                        bestPath = candidate;
                    }
                }
                catch { }
            }
            return bestPath;
        }

        /// <summary>隔离区信息：当前位置、是不是自动选的、所在盘剩余空间</summary>
        public static Dictionary<string, object> Info()
        {
            var d = new Dictionary<string, object>();
            string root = Root();
            d["path"] = root;
            d["custom"] = false;
            try { d["custom"] = !string.IsNullOrEmpty(Config.Get().QuarantineDir); }
            catch { }
            d["exists"] = false;
            d["usedText"] = "0 B";
            d["used"] = 0L;
            d["driveFreeText"] = "";
            d["driveFree"] = 0L;
            d["writable"] = false;
            try
            {
                d["exists"] = Directory.Exists(root);
                long used = 0;
                if (Directory.Exists(root)) used = DirSize(root);
                d["used"] = used;
                d["usedText"] = FsUtil.FormatBytes(used);
            }
            catch { }
            try
            {
                string dirRoot = Path.GetPathRoot(root);
                if (!string.IsNullOrEmpty(dirRoot))
                {
                    var drv = new DriveInfo(dirRoot);
                    d["driveFree"] = drv.AvailableFreeSpace;
                    d["driveFreeText"] = FsUtil.FormatBytes(drv.AvailableFreeSpace);
                }
            }
            catch { }
            try
            {
                FsUtil.EnsureDir(root);
                d["writable"] = Directory.Exists(root);
            }
            catch { }
            return d;
        }

        private static long DirSize(string dir)
        {
            long total = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        private static string BatchIdFromNow()
        {
            var d = DateTime.Now;
            return d.ToString("yyyyMMdd-HHmmss");
        }

        public class QuarantineResult
        {
            public bool Ok;
            public string BatchId;
            public int Moved;
            public int Failed;
            public List<FailureInfo> Failures = new List<FailureInfo>();
            public List<string> MovedPaths = new List<string>();
            public long FreedBytes;
            public string FreedText = "0 B";

            public Dictionary<string, object> ToMap()
            {
                var d = new Dictionary<string, object>();
                d["ok"] = Ok;
                d["batchId"] = BatchId;
                d["moved"] = Moved;
                d["failed"] = Failed;
                var f = new List<object>();
                for (int i = 0; i < Failures.Count; i++) f.Add(Failures[i].ToMap());
                d["failures"] = f;
                d["movedPaths"] = MovedPaths;
                d["freedBytes"] = FreedBytes;
                d["freedText"] = FreedText;
                return d;
            }
        }

        public class ItemProgress
        {
            public int Done;
            public int Total;
            public string Current = "";
            public int Moved;
            public int Deleted;
            public long FreedBytes;
            public string FreedText = "0 B";

            public Dictionary<string, object> ToMap()
            {
                var d = new Dictionary<string, object>();
                d["done"] = Done;
                d["total"] = Total;
                d["current"] = Current;
                d["moved"] = Moved;
                d["deleted"] = Deleted;
                d["freedBytes"] = FreedBytes;
                d["freedText"] = FreedText;
                return d;
            }
        }

        public static QuarantineResult Quarantine(List<ScanItem> items, Action<ItemProgress> onProgress)
        {
            var result = new QuarantineResult();
            string root = Root();
            string batchId = BatchIdFromNow();
            string batchDir = Path.Combine(root, batchId);
            FsUtil.EnsureDir(batchDir);

            // 同一秒内重复清理时，批次目录会重名
            int suffix = 1;
            while (Directory.Exists(batchDir) && Directory.GetFileSystemEntries(batchDir).Length > 0)
            {
                suffix++;
                batchId = BatchIdFromNow() + "-" + suffix;
                batchDir = Path.Combine(root, batchId);
                FsUtil.EnsureDir(batchDir);
            }

            var entries = new List<ManifestEntry>();
            long freedBytes = 0;

            Action<ScanItem, string> fail = delegate(ScanItem item, string reason)
            {
                result.Failed++;
                result.Failures.Add(new FailureInfo
                {
                    Name = item.Name != null ? item.Name : FsUtil.Normalize(item.Path),
                    Path = item.Path,
                    Reason = reason
                });
            };

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                string src = item.Path;

                if (onProgress != null)
                {
                    var pr = new ItemProgress();
                    pr.Done = i;
                    pr.Total = items.Count;
                    pr.Current = src;
                    pr.Moved = result.Moved;
                    pr.FreedBytes = freedBytes;
                    pr.FreedText = FsUtil.FormatBytes(freedBytes);
                    onProgress(pr);
                }

                string guard = Safety.SpecialGuard(item);
                if (guard != null) { fail(item, guard); continue; }
                if (!Safety.CanTouch(src)) { fail(item, "这个位置受安全规则保护，不能动"); continue; }
                string deny = Safety.DenyReason(src);
                if (deny != null) { fail(item, deny); continue; }
                if (!FsUtil.Exists(src)) { fail(item, "文件已经不在了（可能已被删除或移动）"); continue; }

                string leaf;
                try { leaf = Path.GetFileName(src); }
                catch { leaf = ""; }
                if (string.IsNullOrEmpty(leaf)) leaf = "item";
                string safeName = i.ToString("0000") + "_" + leaf;
                string dest = Path.Combine(batchDir, safeName);

                try
                {
                    FsUtil.MoveItem(src, dest);
                    var entry = new ManifestEntry();
                    entry.OriginalPath = src;
                    entry.StoredPath = dest;
                    entry.Name = leaf;
                    entry.Size = item.Size;
                    entry.FileCount = item.FileCount;
                    entry.RuleId = item.RuleId;
                    entry.RuleName = item.RuleName;
                    entry.Category = item.Category;
                    entry.QuarantinedAt = Json.ToUnixMs(DateTime.UtcNow);
                    entries.Add(entry);
                    result.Moved++;
                    result.MovedPaths.Add(src);
                    freedBytes += item.Size;
                }
                catch (Exception ex)
                {
                    fail(item, FsUtil.ErrorText(ex));
                }
            }

            if (result.Moved == 0)
            {
                FsUtil.DeletePartial(batchDir);
                result.Ok = false;
                result.BatchId = null;
                result.FreedBytes = 0;
                result.FreedText = "0 B";
                if (onProgress != null)
                {
                    var pr = new ItemProgress();
                    pr.Done = items.Count;
                    pr.Total = items.Count;
                    onProgress(pr);
                }
                return result;
            }

            try
            {
                WriteManifest(batchDir, batchId, DateTime.UtcNow, freedBytes, entries);
            }
            catch { }

            result.Ok = true;
            result.BatchId = batchId;
            result.FreedBytes = freedBytes;
            result.FreedText = FsUtil.FormatBytes(freedBytes);

            if (onProgress != null)
            {
                var pr = new ItemProgress();
                pr.Done = items.Count;
                pr.Total = items.Count;
                pr.Moved = result.Moved;
                pr.FreedBytes = freedBytes;
                pr.FreedText = result.FreedText;
                onProgress(pr);
            }
            return result;
        }

        private static void WriteManifest(string batchDir, string batchId, DateTime createdUtc, long totalSize, List<ManifestEntry> entries)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"batchId\": " + Json.Str(batchId) + ",\n");
            sb.Append("  \"createdAt\": " + Json.ToUnixMs(createdUtc) + ",\n");
            sb.Append("  \"platform\": \"win32\",\n");
            sb.Append("  \"totalSize\": " + totalSize + ",\n");
            sb.Append("  \"entries\": [\n");
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                sb.Append("    {");
                sb.Append("\"originalPath\": " + Json.Str(e.OriginalPath) + ", ");
                sb.Append("\"storedPath\": " + Json.Str(e.StoredPath) + ", ");
                sb.Append("\"name\": " + Json.Str(e.Name) + ", ");
                sb.Append("\"size\": " + e.Size + ", ");
                sb.Append("\"fileCount\": " + e.FileCount + ", ");
                sb.Append("\"ruleId\": " + Json.Str(e.RuleId) + ", ");
                sb.Append("\"ruleName\": " + Json.Str(e.RuleName) + ", ");
                sb.Append("\"category\": " + Json.Str(e.Category) + ", ");
                sb.Append("\"quarantinedAt\": " + e.QuarantinedAt);
                sb.Append("}");
                if (i < entries.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(batchDir, "manifest.json"), sb.ToString(), new UTF8Encoding(false));
        }

        private static List<string> ReadManifestPaths(string batchDir)
        {
            var list = new List<string>();
            try
            {
                string file = Path.Combine(batchDir, "manifest.json");
                if (!File.Exists(file)) return list;
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                var dict = ser.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
                if (dict == null) return list;
                object entriesObj;
                if (!dict.TryGetValue("entries", out entriesObj) || entriesObj == null) return list;
                var arr = entriesObj as object[];
                if (arr == null) return list;
                for (int i = 0; i < arr.Length; i++)
                {
                    var e = arr[i] as Dictionary<string, object>;
                    if (e == null) continue;
                    string original = Str(e, "originalPath");
                    string stored = Str(e, "storedPath");
                    string name = Str(e, "name");
                    string ruleId = Str(e, "ruleId");
                    string ruleName = Str(e, "ruleName");
                    string category = Str(e, "category");
                    long size = Long(e, "size");
                    long qa = Long(e, "quarantinedAt");
                    int fc = (int)Long(e, "fileCount");
                    var me = new ManifestEntry();
                    me.OriginalPath = original;
                    me.StoredPath = stored;
                    me.Name = name;
                    me.RuleId = ruleId;
                    me.RuleName = ruleName;
                    me.Category = category;
                    me.Size = size;
                    me.QuarantinedAt = qa;
                    me.FileCount = fc;
                    list.Add(original);
                    // 同时把完整条目塞进缓存字典
                    _cacheEntry(batchDir, me);
                }
            }
            catch { }
            return list;
        }

        private static readonly Dictionary<string, List<ManifestEntry>> _entryCache = new Dictionary<string, List<ManifestEntry>>();

        private static void _cacheEntry(string batchDir, ManifestEntry me)
        {
            List<ManifestEntry> list;
            if (!_entryCache.TryGetValue(batchDir, out list))
            {
                list = new List<ManifestEntry>();
                _entryCache[batchDir] = list;
            }
            list.Add(me);
        }

        private static List<ManifestEntry> ReadManifest(string batchDir)
        {
            _entryCache.Remove(batchDir);
            ReadManifestPaths(batchDir);
            List<ManifestEntry> list;
            if (_entryCache.TryGetValue(batchDir, out list)) return list;
            return new List<ManifestEntry>();
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return "";
        }

        private static long Long(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); }
            catch { return 0; }
        }

        public static List<BatchInfo> ListBatches()
        {
            var list = new List<BatchInfo>();
            string root = Root();
            if (!Directory.Exists(root)) return list;

            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch { return list; }

            for (int i = 0; i < dirs.Length; i++)
            {
                string dir = dirs[i];
                var entries = ReadManifest(dir);
                long realSize = FsUtil.SizeOf(dir);
                if (entries.Count == 0 && realSize == 0)
                {
                    FsUtil.DeletePartial(dir);
                    continue;
                }
                var b = new BatchInfo();
                b.BatchId = Path.GetFileName(dir);
                b.Dir = dir;
                try { b.CreatedAt = Json.ToUnixMs(Directory.GetLastWriteTimeUtc(dir)); }
                catch { b.CreatedAt = 0; }
                b.Count = entries.Count;
                b.Size = realSize;
                b.SizeText = FsUtil.FormatBytes(realSize);
                b.Entries = entries;
                if (entries.Count > 0 && entries[0].QuarantinedAt > 0) b.CreatedAt = entries[0].QuarantinedAt;
                list.Add(b);
            }
            list.Sort(delegate(BatchInfo a, BatchInfo b) { return b.CreatedAt.CompareTo(a.CreatedAt); });
            return list;
        }

        public class RestoreResult
        {
            public int Restored;
            public int Failed;

            public Dictionary<string, object> ToMap()
            {
                var d = new Dictionary<string, object>();
                d["restored"] = Restored;
                d["failed"] = Failed;
                return d;
            }
        }

        public static RestoreResult Restore(string batchId, List<string> originalPaths)
        {
            var result = new RestoreResult();
            string batchDir = Path.Combine(Root(), batchId);
            var entries = ReadManifest(batchDir);
            if (entries.Count == 0) throw new Exception("找不到该批次的还原清单");

            var keep = new List<ManifestEntry>();

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (originalPaths != null && originalPaths.Count > 0 && !originalPaths.Contains(entry.OriginalPath))
                {
                    keep.Add(entry);
                    continue;
                }
                try
                {
                    if (!FsUtil.Exists(entry.StoredPath)) { result.Failed++; continue; }

                    string target = entry.OriginalPath;
                    if (FsUtil.Exists(target))
                    {
                        string ext;
                        try { ext = Path.GetExtension(target); }
                        catch { ext = ""; }
                        string baseName = target.Substring(0, target.Length - ext.Length);
                        target = baseName + "_restored_" + DateTime.Now.ToString("yyyyMMddHHmmss") + ext;
                    }
                    FsUtil.MoveItem(entry.StoredPath, target);
                    result.Restored++;
                }
                catch
                {
                    result.Failed++;
                }
            }

            // 重写清单（只保留没还原的）
            if (keep.Count > 0)
            {
                long total = 0;
                for (int i = 0; i < keep.Count; i++) total += keep[i].Size;
                try { WriteManifest(batchDir, batchId, DateTime.UtcNow, total, keep); }
                catch { }
            }
            else
            {
                try { if (Directory.Exists(batchDir)) Directory.Delete(batchDir, true); }
                catch { }
            }

            return result;
        }

        public class PurgeResult
        {
            public long FreedBytes;
            public string FreedText = "0 B";

            public Dictionary<string, object> ToMap()
            {
                var d = new Dictionary<string, object>();
                d["freedBytes"] = FreedBytes;
                d["freedText"] = FreedText;
                return d;
            }
        }

        public static PurgeResult Purge(string batchId)
        {
            var result = new PurgeResult();
            string batchDir = Path.Combine(Root(), batchId);
            // 只统计真的删掉的部分：删前减去删后，删不掉的不能算进"已释放"
            long before = FsUtil.SizeOf(batchDir);
            FsUtil.DeletePartial(batchDir);
            long after = FsUtil.SizeOf(batchDir);
            result.FreedBytes = before > after ? before - after : 0;
            result.FreedText = FsUtil.FormatBytes(result.FreedBytes);
            return result;
        }

        public static PurgeResult PurgeAll()
        {
            var result = new PurgeResult();
            string root = Root();
            long before = FsUtil.SizeOf(root);
            FsUtil.DeletePartial(root);
            long after = FsUtil.SizeOf(root);
            FsUtil.EnsureDir(root);
            result.FreedBytes = before > after ? before - after : 0;
            result.FreedText = FsUtil.FormatBytes(result.FreedBytes);
            return result;
        }

        public static Dictionary<string, object> Summary()
        {
            var batches = ListBatches();
            long size = 0;
            int count = 0;
            for (int i = 0; i < batches.Count; i++)
            {
                size += batches[i].Size;
                count += batches[i].Count;
            }
            var d = new Dictionary<string, object>();
            d["root"] = Root();
            d["batchCount"] = batches.Count;
            d["count"] = count;
            d["size"] = size;
            d["sizeText"] = FsUtil.FormatBytes(size);
            var arr = new List<object>();
            for (int i = 0; i < batches.Count; i++) arr.Add(batches[i].ToMap());
            d["batches"] = arr;
            return d;
        }

        public class PurgeDirectResult
        {
            public bool Ok;
            public int Deleted;
            public int Failed;
            public List<FailureInfo> Failures = new List<FailureInfo>();
            public List<string> DeletedPaths = new List<string>();
            public List<string> Partial = new List<string>();
            public long FreedBytes;
            public string FreedText = "0 B";

            public Dictionary<string, object> ToMap()
            {
                var d = new Dictionary<string, object>();
                d["ok"] = Ok;
                d["deleted"] = Deleted;
                d["failed"] = Failed;
                var f = new List<object>();
                for (int i = 0; i < Failures.Count; i++) f.Add(Failures[i].ToMap());
                d["failures"] = f;
                d["deletedPaths"] = DeletedPaths;
                d["partial"] = Partial;
                d["freedBytes"] = FreedBytes;
                d["freedText"] = FreedText;
                return d;
            }
        }

        /// <summary>直接永久删除，不进隔离区。界面上必须二次确认</summary>
        public static PurgeDirectResult PurgeDirect(List<ScanItem> items, Action<ItemProgress> onProgress)
        {
            var result = new PurgeDirectResult();
            long freedBytes = 0;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                string target = item.Path;

                if (onProgress != null)
                {
                    var pr = new ItemProgress();
                    pr.Done = i;
                    pr.Total = items.Count;
                    pr.Current = target;
                    pr.Deleted = result.Deleted;
                    pr.FreedBytes = freedBytes;
                    pr.FreedText = FsUtil.FormatBytes(freedBytes);
                    onProgress(pr);
                }

                string guard = Safety.SpecialGuard(item);
                if (guard != null)
                {
                    result.Failed++;
                    result.Failures.Add(new FailureInfo { Name = item.Name, Path = target, Reason = guard });
                    continue;
                }
                if (!Safety.CanTouch(target))
                {
                    result.Failed++;
                    result.Failures.Add(new FailureInfo { Name = item.Name, Path = target, Reason = "这个位置受安全规则保护，不能动" });
                    continue;
                }
                string deny = Safety.DenyReason(target);
                if (deny != null)
                {
                    result.Failed++;
                    result.Failures.Add(new FailureInfo { Name = item.Name, Path = target, Reason = deny });
                    continue;
                }
                if (!FsUtil.Exists(target))
                {
                    result.Failed++;
                    result.Failures.Add(new FailureInfo { Name = item.Name, Path = target, Reason = "文件已经不在了（可能已被删除或移动）" });
                    continue;
                }

                try
                {
                    int skipped = FsUtil.DeletePartial(target);

                    // 关键：以删除后的实际状态为准。删不掉却报成功，用户会以为清空了其实没清
                    if (FsUtil.Exists(target))
                    {
                        result.Failed++;
                        result.Failures.Add(new FailureInfo
                        {
                            Name = item.Name,
                            Path = target,
                            Reason = skipped > 0
                                ? "还有 " + skipped + " 个文件没能删掉，可能正被占用或被安全软件拦着"
                                : "删除没有生效，文件还在，可能正被占用或被安全软件拦着"
                        });
                        continue;
                    }

                    result.Deleted++;
                    freedBytes += item.Size;
                    if (skipped > 0)
                    {
                        result.Partial.Add(target);
                        result.Failures.Add(new FailureInfo
                        {
                            Name = item.Name,
                            Path = target,
                            Reason = "有 " + skipped + " 个文件被占用没能删掉，其余已删除"
                        });
                    }
                    else
                    {
                        result.DeletedPaths.Add(target);
                    }
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Failures.Add(new FailureInfo { Name = item.Name, Path = target, Reason = FsUtil.ErrorText(ex) });
                }
            }

            result.Ok = result.Deleted > 0;
            result.FreedBytes = freedBytes;
            result.FreedText = FsUtil.FormatBytes(freedBytes);

            if (onProgress != null)
            {
                var pr = new ItemProgress();
                pr.Done = items.Count;
                pr.Total = items.Count;
                pr.Deleted = result.Deleted;
                pr.FreedBytes = freedBytes;
                pr.FreedText = result.FreedText;
                onProgress(pr);
            }
            return result;
        }

        /// <summary>清空系统回收站（Windows 专用）</summary>
        public static bool EmptyRecycleBin()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -Command \"Clear-RecycleBin -Force -ErrorAction SilentlyContinue\"";
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.WaitForExit(60000);
                }
                return true;
            }
            catch { return false; }
        }
    }
}