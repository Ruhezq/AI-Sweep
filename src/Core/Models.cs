using System;
using System.Collections.Generic;

namespace Sweep.Core
{
    /// <summary>扫描结果里的一条候选项</summary>
    public class ScanItem
    {
        public string Id;
        public string RuleId;
        public string RuleName;
        public string Category;
        public string Icon;
        public string Path;
        public string Name;
        public string Sub;
        public string Kind;
        public long Size;
        public int FileCount;
        public string SizeText;
        public long Mtime;
        public string Risk;
        public string RiskLabel;
        public ExplainInfo Explain;
        public string Hint;
        public List<string> Tags = new List<string>();
        public string Special;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["id"] = Id;
            d["ruleId"] = RuleId;
            d["ruleName"] = RuleName;
            d["category"] = Category;
            d["icon"] = Icon;
            d["path"] = Path;
            d["name"] = Name;
            d["sub"] = Sub;
            d["kind"] = Kind;
            d["size"] = Size;
            d["fileCount"] = FileCount;
            d["sizeText"] = SizeText;
            d["mtime"] = Mtime;
            d["risk"] = Risk;
            d["riskLabel"] = RiskLabel;
            d["hint"] = Hint;
            d["tags"] = Tags;
            d["special"] = Special;

            var ex = new Dictionary<string, object>();
            if (Explain != null)
            {
                ex["hint"] = Explain.Hint;
                ex["what"] = Explain.What;
                ex["effect"] = Explain.Effect;
                ex["keep"] = Explain.Keep;
            }
            d["explain"] = ex;
            return d;
        }
    }

    /// <summary>按规则聚合的分组</summary>
    public class ScanGroup
    {
        public string RuleId;
        public string RuleName;
        public string Category;
        public string Icon;
        public string Risk;
        public string RiskLabel;
        public string RiskHint;
        public ExplainInfo Explain;
        public long Size;
        public int Count;
        public string SizeText;
        public List<ScanItem> Items = new List<ScanItem>();

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["ruleId"] = RuleId;
            d["ruleName"] = RuleName;
            d["category"] = Category;
            d["icon"] = Icon;
            d["risk"] = Risk;
            d["riskLabel"] = RiskLabel;
            d["riskHint"] = RiskHint;
            d["size"] = Size;
            d["count"] = Count;
            d["sizeText"] = SizeText;

            var ex = new Dictionary<string, object>();
            if (Explain != null)
            {
                ex["hint"] = Explain.Hint;
                ex["what"] = Explain.What;
                ex["effect"] = Explain.Effect;
                ex["keep"] = Explain.Keep;
            }
            d["explain"] = ex;

            var arr = new List<object>();
            for (int i = 0; i < Items.Count; i++) arr.Add(Items[i].ToMap());
            d["items"] = arr;
            return d;
        }
    }

    public class CategoryInfo
    {
        public string Key;
        public string Name;
        public string Icon;
        public int Order;
        public string Color;
        public string Desc;
        public long Size;
        public int Count;
        public string SizeText;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["key"] = Key;
            d["name"] = Name;
            d["icon"] = Icon;
            d["order"] = Order;
            d["color"] = Color;
            d["desc"] = Desc;
            d["size"] = Size;
            d["count"] = Count;
            d["sizeText"] = SizeText;
            return d;
        }
    }

    public class ScanResult
    {
        public long StartedAt;
        public long DurationMs;
        public bool Aborted;
        public string PlatformName = "win32";
        public List<CategoryInfo> Categories = new List<CategoryInfo>();
        public List<ScanGroup> Groups = new List<ScanGroup>();
        public List<ScanItem> Items = new List<ScanItem>();
        public long TotalSize;
        public string TotalSizeText = "0 B";
        public int TotalCount;

        public Dictionary<string, object> ToMap()
        {
            var d = new Dictionary<string, object>();
            d["startedAt"] = StartedAt;
            d["durationMs"] = DurationMs;
            d["aborted"] = Aborted;
            d["platform"] = PlatformName;

            var cats = new List<object>();
            for (int i = 0; i < Categories.Count; i++) cats.Add(Categories[i].ToMap());
            d["categories"] = cats;

            var groups = new List<object>();
            for (int i = 0; i < Groups.Count; i++) groups.Add(Groups[i].ToMap());
            d["groups"] = groups;

            var items = new List<object>();
            for (int i = 0; i < Items.Count; i++) items.Add(Items[i].ToMap());
            d["items"] = items;

            d["totalSize"] = TotalSize;
            d["totalSizeText"] = TotalSizeText;
            d["totalCount"] = TotalCount;
            return d;
        }
    }
}