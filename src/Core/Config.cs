using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Sweep.Core
{
    public class AppConfig
    {
        public List<string> CustomScanDirs = new List<string>();
        public List<string> ExcludeDirs = new List<string>();
        public List<string> DisabledRules = new List<string>();
        public int LargeFileMB = 200;
        public bool UseQuarantine = true;
        public bool ConfirmBeforeClean = true;
        /// <summary>隔离区位置，空 = 自动挑一块非系统盘</summary>
        public string QuarantineDir = "";
    }

    /// <summary>用户配置，存在本机，不上传任何地方</summary>
    public static class Config
    {
        public static string Path_
        {
            get
            {
                var p = Platform.Current;
                return System.IO.Path.Combine(p.Dirs.AppData, "AISweep", "config.json");
            }
        }

        public static AppConfig Get()
        {
            var cfg = new AppConfig();
            try
            {
                string file = Path_;
                if (!File.Exists(file)) return cfg;
                string raw = File.ReadAllText(file, Encoding.UTF8);
                if (string.IsNullOrEmpty(raw)) return cfg;
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                var dict = ser.DeserializeObject(raw) as Dictionary<string, object>;
                if (dict == null) return cfg;

                cfg.CustomScanDirs = StrList(dict, "customScanDirs");
                cfg.ExcludeDirs = StrList(dict, "excludeDirs");
                cfg.DisabledRules = StrList(dict, "disabledRules");
                cfg.LargeFileMB = IntVal(dict, "largeFileMB", 200);
                cfg.UseQuarantine = BoolVal(dict, "useQuarantine", true);
                cfg.ConfirmBeforeClean = BoolVal(dict, "confirmBeforeClean", true);
                cfg.QuarantineDir = StrVal(dict, "quarantineDir");
            }
            catch { }
            return cfg;
        }

        private static List<string> StrList(Dictionary<string, object> dict, string key)
        {
            var outList = new List<string>();
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return outList;
            var arr = v as System.Collections.ArrayList;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    string s = arr[i] as string;
                    if (!string.IsNullOrEmpty(s)) outList.Add(s);
                }
                return outList;
            }
            var objs = v as object[];
            if (objs != null)
            {
                for (int i = 0; i < objs.Length; i++)
                {
                    string s = objs[i] as string;
                    if (!string.IsNullOrEmpty(s)) outList.Add(s);
                }
            }
            return outList;
        }

        private static string StrVal(Dictionary<string, object> dict, string key)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return "";
            try { return v.ToString(); }
            catch { return ""; }
        }

        private static int IntVal(Dictionary<string, object> dict, string key, int def)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return def;
            try { return Convert.ToInt32(v); }
            catch { return def; }
        }

        private static bool BoolVal(Dictionary<string, object> dict, string key, bool def)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return def;
            try { return Convert.ToBoolean(v); }
            catch { return def; }
        }

        public static AppConfig Save(Dictionary<string, object> patch)
        {
            var cfg = Get();
            if (patch != null)
            {
                if (patch.ContainsKey("customScanDirs")) cfg.CustomScanDirs = ToStrList(patch["customScanDirs"]);
                if (patch.ContainsKey("excludeDirs")) cfg.ExcludeDirs = ToStrList(patch["excludeDirs"]);
                if (patch.ContainsKey("disabledRules")) cfg.DisabledRules = ToStrList(patch["disabledRules"]);
                if (patch.ContainsKey("largeFileMB")) { try { cfg.LargeFileMB = Convert.ToInt32(patch["largeFileMB"]); } catch { } }
                if (patch.ContainsKey("useQuarantine")) { try { cfg.UseQuarantine = Convert.ToBoolean(patch["useQuarantine"]); } catch { } }
                if (patch.ContainsKey("confirmBeforeClean")) { try { cfg.ConfirmBeforeClean = Convert.ToBoolean(patch["confirmBeforeClean"]); } catch { } }
                if (patch.ContainsKey("quarantineDir")) { object qv; if (patch.TryGetValue("quarantineDir", out qv)) cfg.QuarantineDir = qv == null ? "" : qv.ToString(); }
            }
            Write(cfg);
            return cfg;
        }

        private static List<string> ToStrList(object v)
        {
            var outList = new List<string>();
            if (v == null) return outList;
            var arr = v as System.Collections.ArrayList;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    string s = arr[i] as string;
                    if (!string.IsNullOrEmpty(s)) outList.Add(s);
                }
                return outList;
            }
            var objs = v as object[];
            if (objs != null)
            {
                for (int i = 0; i < objs.Length; i++)
                {
                    string s = objs[i] as string;
                    if (!string.IsNullOrEmpty(s)) outList.Add(s);
                }
            }
            return outList;
        }

        private static void Write(AppConfig cfg)
        {
            try
            {
                string file = Path_;
                FsUtil.EnsureDir(System.IO.Path.GetDirectoryName(file));
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"customScanDirs\": " + JsonStrList(cfg.CustomScanDirs) + ",\n");
                sb.Append("  \"excludeDirs\": " + JsonStrList(cfg.ExcludeDirs) + ",\n");
                sb.Append("  \"disabledRules\": " + JsonStrList(cfg.DisabledRules) + ",\n");
                sb.Append("  \"largeFileMB\": " + cfg.LargeFileMB + ",\n");
                sb.Append("  \"useQuarantine\": " + (cfg.UseQuarantine ? "true" : "false") + ",\n");
                sb.Append("  \"confirmBeforeClean\": " + (cfg.ConfirmBeforeClean ? "true" : "false") + ",\n");
                sb.Append("  \"quarantineDir\": \"" + Json.Escape(cfg.QuarantineDir ?? "") + "\"\n");
                sb.Append("}\n");
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string JsonStrList(List<string> list)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("\"" + Json.Escape(list[i]) + "\"");
            }
            sb.Append("]");
            return sb.ToString();
        }

        public static Dictionary<string, object> ToMap(AppConfig cfg)
        {
            var d = new Dictionary<string, object>();
            d["customScanDirs"] = cfg.CustomScanDirs;
            d["excludeDirs"] = cfg.ExcludeDirs;
            d["disabledRules"] = cfg.DisabledRules;
            d["largeFileMB"] = cfg.LargeFileMB;
            d["useQuarantine"] = cfg.UseQuarantine;
            d["confirmBeforeClean"] = cfg.ConfirmBeforeClean;
            d["quarantineDir"] = cfg.QuarantineDir ?? "";
            d["configPath"] = Path_;
            return d;
        }
    }
}