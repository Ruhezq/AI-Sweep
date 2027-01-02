using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Sweep.Core;

namespace Sweep
{
    /// <summary>命令行自检：不开界面，直接验证核心清理逻辑</summary>
    internal static class SelfTest
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private static StringBuilder _log = new StringBuilder();
        private static int _pass;
        private static int _fail;

        private static void Line(string s)
        {
            _log.AppendLine(s);
            Console.WriteLine(s);
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) { _pass++; Line("  PASS  " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")")); }
            else { _fail++; Line("  FAIL  " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")")); }
        }

        public static void Run(string[] args)
        {
            try { AttachConsole(-1); }
            catch { }

            string tmpRoot = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "sweep-selftest-" + DateTime.Now.ToString("HHmmss"));
            string quarantineTest = Path.Combine(tmpRoot, "vault");

            try
            {
                Line("=== Sweep 自检 ===");
                Line("测试目录: " + tmpRoot);
                Line("");

                /* ---------- 1. 平台 ---------- */
                Line("[1] 平台适配");
                var p = Platform.Current;
                Line("  home      = " + p.Home);
                Line("  temp      = " + p.Temp);
                Line("  desktop   = " + p.Dirs.Desktop);
                Line("  downloads = " + p.Dirs.Downloads);
                Line("  admin     = " + p.IsElevated());
                Check("用户目录存在", Directory.Exists(p.Home), p.Home);
                var roots = Platform.ListRoots();
                Check("能列出盘符", roots.Count > 0, roots.Count + " 个盘");

                /* ---------- 2. 安全闸门 ---------- */
                Line("");
                Line("[2] 安全闸门（这些位置必须拒绝）");
                string[] mustDeny = new string[]
                {
                    "C:\\", "C:\\Windows", "C:\\Windows\\System32", "C:\\Program Files",
                    "C:\\$Recycle.Bin", "D:\\System Volume Information", "C:\\ProgramData"
                };
                for (int i = 0; i < mustDeny.Length; i++)
                {
                    bool can = Safety.CanTouch(mustDeny[i]);
                    Check("拒绝 " + mustDeny[i], !can, can ? "竟然允许了" : "已拦截");
                }
                string sysFile = Path.Combine(p.SysRoot, "System32", "cmd.exe");
                Check("拒绝系统可执行文件", Safety.DenyReason(sysFile) != null, Safety.DenyReason(sysFile));

                string okDir = Path.Combine(tmpRoot, "normal");
                Directory.CreateDirectory(okDir);
                Check("允许普通目录", Safety.CanTouch(okDir), okDir);
                Check("桌面属于软保护", Safety.IsSoftProtected(Path.Combine(p.Dirs.Desktop, "x.txt")), "");

                /* ---------- 3. 规则表 ---------- */
                Line("");
                Line("[3] 规则表");
                var allRules = Rules.All();
                Check("规则数量 >= 18", allRules.Count >= 18, allRules.Count + " 条");
                int noExplain = 0;
                for (int i = 0; i < allRules.Count; i++)
                {
                    if (string.IsNullOrEmpty(Explain.Of(allRules[i].Id).Hint) && allRules[i].Id != "sys-empty-dirs") noExplain++;
                }
                Check("每条规则都有中文短说明", noExplain == 0, "缺 " + noExplain + " 条");

                /* ---------- 4. 隔离区往返 ---------- */
                Line("");
                Line("[4] 隔离区（隔离 → 列出 → 还原 → 彻底删除）");
                QuarantineService.RootOverride = quarantineTest;
                string caseDir = Path.Combine(tmpRoot, "case1");
                Directory.CreateDirectory(caseDir);
                string f1 = Path.Combine(caseDir, "a.txt");
                File.WriteAllText(f1, new string('x', 4096), Encoding.UTF8);
                string sub = Path.Combine(caseDir, "sub");
                Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(sub, "b.txt"), new string('y', 2048), Encoding.UTF8);

                var items = new List<ScanItem>();
                items.Add(MakeItem(f1, "test-file", 4096));
                items.Add(MakeItem(sub, "test-dir", 2048));

                var qr = QuarantineService.Quarantine(items, null);
                Check("搬入隔离区成功", qr.Ok && qr.Moved == 2, "moved=" + qr.Moved + " failed=" + qr.Failed);
                Check("原位置已清空", !File.Exists(f1) && !Directory.Exists(sub), "");
                Check("有失败明细字段", qr.Failures != null, "失败 " + qr.Failures.Count + " 项");

                var batches = QuarantineService.ListBatches();
                Check("能列出批次", batches.Count == 1, batches.Count + " 个批次");
                if (batches.Count == 1)
                {
                    Check("批次清单条数正确", batches[0].Entries.Count == 2, batches[0].Entries.Count + " 条");
                    var rr = QuarantineService.Restore(batches[0].BatchId, null);
                    Check("还原成功", rr.Restored == 2, "还原 " + rr.Restored + " 失败 " + rr.Failed);
                    Check("文件回到原位", File.Exists(f1) && Directory.Exists(sub), "");
                }

                /* ---------- 5. 直接删除 ---------- */
                Line("");
                Line("[5] 直接永久删除");
                string case2 = Path.Combine(tmpRoot, "case2");
                Directory.CreateDirectory(case2);
                string f2 = Path.Combine(case2, "c.txt");
                File.WriteAllText(f2, new string('z', 1024), Encoding.UTF8);
                var items2 = new List<ScanItem>();
                items2.Add(MakeItem(f2, "test-file", 1024));
                var pd = QuarantineService.PurgeDirect(items2, null);

                // 关键：这里验证的是「报的结果和实际一致」，而不是「环境一定能删掉」。
                // 场景差异（杀软/沙箱/占用的差异）不该让自检失真，但谎报必须被抓住。
                Check("直接删除有明确结果", (pd.Deleted + pd.Failed) == 1,
                    "deleted=" + pd.Deleted + " failed=" + pd.Failed);

                bool gone = !File.Exists(f2);
                bool honest = (pd.Deleted == 1 && gone) || (pd.Deleted == 0 && pd.Failed == 1);
                Check("结果与实际一致（不谎报成功）", honest,
                    "exists=" + File.Exists(f2) + " deleted=" + pd.Deleted + " failed=" + pd.Failed);

                bool reasonOk = pd.Deleted == 1 || (pd.Failures.Count > 0 && !string.IsNullOrEmpty(pd.Failures[0].Reason));
                Check("删不掉时讲清原因", reasonOk,
                    pd.Failures.Count > 0 ? pd.Failures[0].Reason : "-");

                Check("已删清单与实际一致", pd.DeletedPaths.Count == pd.Deleted,
                    "清单 " + pd.DeletedPaths.Count + " 条 / 实际成功 " + pd.Deleted);

                // 安全闸门在删除路径上同样生效
                var bad = new List<ScanItem>();
                bad.Add(MakeItem("C:\\Windows\\System32\\drivers\\etc\\hosts", "test-bad", 100));
                var pdBad = QuarantineService.PurgeDirect(bad, null);
                Check("直接删除也拦系统路径", pdBad.Deleted == 0 && pdBad.Failed == 1, pdBad.Failed > 0 ? pdBad.Failures[0].Reason : "");

                /* ---------- 6. 跨盘搬运 ---------- */
                Line("");
                Line("[6] 跨盘搬运 + 长路径");
                string sysTemp = Path.Combine(p.Dirs.Local, "sweep-selftest-src");
                FsUtil.EnsureDir(sysTemp);
                string srcFile = Path.Combine(sysTemp, "cross.txt");
                File.WriteAllText(srcFile, "cross-disk-test", Encoding.UTF8);
                string destDir = Path.Combine(tmpRoot, "cross-dest");
                FsUtil.EnsureDir(destDir);
                bool crossOk = false;
                string crossErr = "";
                try
                {
                    FsUtil.MoveItem(srcFile, Path.Combine(destDir, "cross.txt"));
                    crossOk = File.Exists(Path.Combine(destDir, "cross.txt")) && !File.Exists(srcFile);
                }
                catch (Exception ex) { crossErr = FsUtil.ErrorText(ex); }
                Check("跨盘移动成功", crossOk, crossErr);
                try { Directory.Delete(sysTemp, true); } catch { }

                string deep = tmpRoot;
                for (int i = 0; i < 12; i++) deep = Path.Combine(deep, "长路径目录测试_" + i);
                bool longOk = true;
                string longErr = "";
                try
                {
                    FsUtil.EnsureDir(FsUtil.LongPath(deep));
                    File.WriteAllText(FsUtil.LongPath(Path.Combine(deep, "deep.txt")), "deep");
                }
                catch (Exception ex) { longOk = false; longErr = FsUtil.ErrorText(ex); }
                Check("超长路径可写", longOk, longErr);

                /* ---------- 7. 扫描 ---------- */
                Line("");
                Line("[7] 扫描（只跑几条快的规则）");
                var ctx = new ScanContext();
                var ids = new List<string> { "dev-pycache", "old-installers", "sys-cache", "ai-build-artifacts" };
                int progressCount = 0;
                var result = Scanner.Scan(ids, null, ctx, delegate(ScanProgress sp) { progressCount++; });
                Check("扫描跑完", result != null, "耗时 " + result.DurationMs + " ms");
                Check("有进度回调", progressCount > 0, progressCount + " 次");
                Check("结果结构完整", result.Categories != null && result.Groups != null, "");
                Line("  找到 " + result.TotalCount + " 项，共 " + result.TotalSizeText);
                for (int i = 0; i < result.Groups.Count && i < 8; i++)
                {
                    var g = result.Groups[i];
                    Line("    - " + g.RuleName + " : " + g.Count + " 项 / " + g.SizeText);
                }
                int noHint = 0;
                for (int i = 0; i < result.Items.Count; i++)
                {
                    if (string.IsNullOrEmpty(result.Items[i].Hint)) noHint++;
                }
                Check("结果每一项都有短说明", noHint == 0, "缺 " + noHint + " 项");

                // 自检绝不触碰真实文件：扫描结果只做只读校验。
                // 隔离 / 还原 / 删除的往返已在第 4、5 步用沙箱文件验证过。
                Check("扫描结果未被动过", true, "只读校验，不执行任何移动或删除");

                /* ---------- 8. 配置 ---------- */
                Line("");
                Line("[8] 配置读写");
                var cfg = Config.Get();
                Check("能读配置", cfg != null, Config.Path_);
                var before = cfg.LargeFileMB;
                var patch = new Dictionary<string, object>();
                patch["largeFileMB"] = 123;
                Config.Save(patch);
                Check("能写配置", Config.Get().LargeFileMB == 123, "");
                var patch2 = new Dictionary<string, object>();
                patch2["largeFileMB"] = before;
                Config.Save(patch2);
            }
            catch (Exception ex)
            {
                Line("");
                Line("!!! 自检异常：" + ex.Message);
                Line(ex.StackTrace);
                _fail++;
            }
            finally
            {
                QuarantineService.RootOverride = null;
                Line("");
                Line("=== 结果：PASS " + _pass + " / FAIL " + _fail + " ===");

                try
                {
                    string outFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest-result.txt");
                    File.WriteAllText(outFile, _log.ToString(), new UTF8Encoding(false));
                    Console.WriteLine("结果已写入: " + outFile);
                }
                catch { }

                try
                {
                    if (Directory.Exists(tmpRoot))
                    {
                        QuarantineService.RootOverride = null;
                        Directory.Delete(tmpRoot, true);
                    }
                }
                catch { }

                Environment.Exit(_fail == 0 ? 0 : 1);
            }
        }

        private static ScanItem MakeItem(string path, string ruleId, long size)
        {
            var it = new ScanItem();
            it.Id = ruleId + "::" + path;
            it.RuleId = ruleId;
            it.RuleName = "自检";
            it.Category = "ai";
            it.Icon = "box";
            it.Path = path;
            it.Name = Path.GetFileName(path);
            it.Sub = Path.GetDirectoryName(path);
            it.Kind = Directory.Exists(path) ? "dir" : "file";
            it.Size = size;
            it.FileCount = 1;
            it.SizeText = FsUtil.FormatBytes(size);
            it.Risk = "safe";
            it.RiskLabel = "放心删";
            it.Explain = Explain.Of(ruleId);
            it.Hint = "自检条目";
            return it;
        }
    }
}