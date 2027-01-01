using System;
using System.Collections.Generic;

namespace Sweep.Core
{
    public class ExplainInfo
    {
        public string Hint = "";
        public string What = "";
        public string Effect = "";
        public string Keep = "";
    }

    public class RiskInfo
    {
        public string Label;
        public string Hint;
    }

    /// <summary>每条规则配一套「人话」说明，界面直接用</summary>
    public static class Explain
    {
        public static readonly Dictionary<string, ExplainInfo> Map = new Dictionary<string, ExplainInfo>
        {
            // ---------------- AI 相关 ----------------
            { "ai-session-temp", new ExplainInfo {
                Hint = "AI 干活的临时草稿",
                What = "AI 助手干活时临时写出来的草稿、脚本、中间数据，活干完就没用了。",
                Effect = "删掉完全没影响。聊天记录、生成的结果文件都不在这里。",
                Keep = "除非你正在让 AI 处理一个还没结束的长任务。" } },

            { "ai-session-output", new ExplainInfo {
                Hint = "AI 给你的成品文件",
                What = "AI 助手给你做好的成品文件，比如写的报告、做的表格、生成的图。",
                Effect = "这类文件会先进隔离区，误删可以在「隔离区」里还原。",
                Keep = "这是你自己的成果文件，删之前一定先看一眼文件名。" } },

            { "ai-model-cache", new ExplainInfo {
                Hint = "本地大模型缓存",
                What = "本地 AI 模型和它的缓存文件，比如 HuggingFace 下载的模型、Ollama 的模型。",
                Effect = "删掉后下次用要重新下载，模型动辄几个 GB，很费时间。",
                Keep = "如果你还在用本地大模型跑东西，别删。" } },

            { "ai-image-output", new ExplainInfo {
                Hint = "AI 生成的图片",
                What = "AI 画图工具（ComfyUI、Stable Diffusion）生成的图片。",
                Effect = "这些通常是你自己画着玩的，也可能有你想要的作品。",
                Keep = "建议自己翻一遍，留几张喜欢的再删。" } },

            { "ai-coding-traces", new ExplainInfo {
                Hint = "AI 编程助手记录",
                What = "AI 编程助手（Cursor、Copilot、Aider 等）留下的历史记录和索引缓存。",
                Effect = "删掉后 AI 编辑器会重新建索引，你的代码一行都不会少。",
                Keep = "如果你在用这些编辑器，删完第一次打开会稍微慢一点。" } },

            { "ai-files-by-name", new ExplainInfo {
                Hint = "名字看着像 AI 生成",
                What = "文件名看着像 AI 生成的，比如带 untitled、未命名、ai_generated 这类。",
                Effect = "这只是按名字猜的，不一定是垃圾。删之前请自己看一眼内容。",
                Keep = "这是你自己的文件，只是名字可疑，默认没有帮你勾选。" } },

            { "ai-files-by-content", new ExplainInfo {
                Hint = "内容里有 AI 标记",
                What = "文件内容里带着 AI 生成标记的，比如文档里写着「由 AI 生成」。",
                Effect = "同样是猜的，只是把握比看文件名高一点。",
                Keep = "这是你自己的文件，默认没有帮你勾选，看过再决定。" } },

            { "ai-build-artifacts", new ExplainInfo {
                Hint = "构建出来的安装包",
                What = "AI 帮你做的项目每次构建都会生成安装包（apk / exe / zip 等），堆在 build、dist、release 或者「我的APK」这类目录里，越攒越多。",
                Effect = "删掉不影响源代码，下次重新构建就能再生成一个。同一个目录里只留最新的 1 个，其余旧的才算垃圾。",
                Keep = "如果你正要把某个安装包发给别人或者装机测试，先确认一下文件名和日期。" } },

            // ---------------- 系统垃圾 ----------------
            { "sys-temp", new ExplainInfo {
                Hint = "软件运行临时文件",
                What = "软件运行时产生的临时文件，堆在系统临时目录里。",
                Effect = "删掉毫无影响，下次用到会自己重建。这是最安全的一类。",
                Keep = "正在运行的程序如果占用了某个临时文件，那个文件会自动跳过。" } },

            { "sys-crash", new ExplainInfo {
                Hint = "程序崩溃报告",
                What = "程序崩溃时自动存下来的错误报告，单个可能有几个 GB。",
                Effect = "删掉不影响任何软件运行，只是以后没法拿它分析崩溃原因。",
                Keep = "除非你正在找人排查蓝屏、崩溃问题。" } },

            { "sys-cache", new ExplainInfo {
                Hint = "缩略图和网页缓存",
                What = "系统给图片视频生成的小缩略图，还有一些网页缓存。",
                Effect = "删掉后第一次打开文件夹可能慢一点，缩略图会自己重新生成。",
                Keep = "没有任何理由保留。" } },

            { "sys-logs", new ExplainInfo {
                Hint = "软件运行日志",
                What = "各种软件写的运行日志，超过 30 天没动过的。",
                Effect = "删掉不影响使用。只有排查软件出问题时才需要看日志。",
                Keep = "如果你最近在查某个软件为什么报错，先留着。" } },

            { "sys-recycle", new ExplainInfo {
                Hint = "回收站里的东西",
                What = "回收站里的东西，也就是你之前删掉的文件的暂存处。",
                Effect = "清空后无法恢复。这是本工具里唯一不能还原的一项。",
                Keep = "清空前一定确认里面没有你还想要的东西。" } },

            { "sys-empty-dirs", new ExplainInfo {
                Hint = "空文件夹，0 字节",
                What = "里面什么都没有的空文件夹，一般是软件卸载后剩下的空壳。",
                Effect = "删掉不影响任何东西，因为它们本来就不占空间（0 字节）。",
                Keep = "有些软件要靠固定名字的空文件夹才能正常启动，不确定就别勾。" } },

            // ---------------- 开发残留 ----------------
            { "dev-pycache", new ExplainInfo {
                Hint = "Python 代码缓存",
                What = "Python 跑代码时自动生成的缓存文件夹，名字叫 __pycache__ 这种。",
                Effect = "删掉完全无害，下次运行代码会自动重新生成。",
                Keep = "没有任何理由保留，除非你想省下这点重新编译的时间。" } },

            { "dev-build-output", new ExplainInfo {
                Hint = "项目编译产物",
                What = "项目编译打包出来的产物文件夹，build、dist、out 这种。",
                Effect = "删掉不会动你的源代码，但下次要重新编译才能用。",
                Keep = "如果你正在部署或者马上要交付，先别删。" } },

            // ---------------- 其他大件 ----------------
            { "big-files", new ExplainInfo {
                Hint = "大文件，不是垃圾",
                What = "单个超过 200 MB 的大文件，工具只负责列出来给你看。",
                Effect = "这些不是垃圾，是你的文件。删不删完全由你决定。",
                Keep = "默认没有勾选。看到不认识的，先点右边的文件夹按钮去看看。" } },

            { "old-installers", new ExplainInfo {
                Hint = "下载过的安装包",
                What = "下载文件夹里躺了 30 天以上的安装包、压缩包。",
                Effect = "软件已经装好了的话，这些安装包就没用了。",
                Keep = "如果这个安装包你还打算装到别的电脑上，留着。" } }
        };

        public static readonly ExplainInfo Fallback = new ExplainInfo
        {
            Hint = "",
            What = "这个项目由某条规则匹配到，属于可以清理的内容。",
            Effect = "建议先看清路径和文件名再决定。",
            Keep = ""
        };

        public static ExplainInfo Of(string ruleId)
        {
            ExplainInfo e;
            if (ruleId != null && Map.TryGetValue(ruleId, out e)) return e;
            return Fallback;
        }

        public static string HintOf(string ruleId, string sizeText)
        {
            ExplainInfo e = Of(ruleId);
            string baseHint = e.Hint ?? "";
            if (ruleId == "big-files" && !string.IsNullOrEmpty(sizeText))
                return "大文件 " + sizeText + "，不是垃圾";
            if (ruleId == "old-installers" && !string.IsNullOrEmpty(sizeText))
                return "安装包 " + sizeText + "，装完就没用了";
            return baseHint;
        }

        private static readonly Dictionary<string, RiskInfo> RiskMap = new Dictionary<string, RiskInfo>
        {
            { "safe", new RiskInfo { Label = "放心删", Hint = "删了不会有任何影响" } },
            { "review", new RiskInfo { Label = "看一眼再删", Hint = "可能是你的文件，确认下再动手" } },
            { "careful", new RiskInfo { Label = "别乱删", Hint = "删了可能找不回来或有副作用" } }
        };

        public static RiskInfo RiskTextOf(string risk)
        {
            RiskInfo r;
            if (risk != null && RiskMap.TryGetValue(risk, out r)) return r;
            return RiskMap["review"];
        }
    }
}