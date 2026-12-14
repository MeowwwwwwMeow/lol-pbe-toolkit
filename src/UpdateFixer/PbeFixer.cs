using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace PbeFix
{
    // ============================ 入口 ============================
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--check")
            {
                CheckMode.Run(args[1]);
                return;
            }

            bool created;
            using (var mutex = new Mutex(true, "Global\\PbeFixer_SingleInstance_9F3A", out created))
            {
                if (!created)
                {
                    MessageBox.Show("修复器已经在运行了，请先关闭已有窗口。", "PBE 卡更新修复",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) =>
                    MessageBox.Show(e.Exception.Message, "PBE 卡更新修复 · 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    try
                    {
                        Exception ex = e.ExceptionObject as Exception;
                        MessageBox.Show("后台线程出错，程序即将关闭。\n\n" + (ex == null ? "未知异常" : ex.GetType().Name + "：" + ex.Message),
                            "PBE 卡更新修复 · 未处理异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    catch { }
                };
                PbeUi.Scale.Init();
                Application.Run(new MainForm());
            }
        }
    }

    // ============================ 日志 ============================
    enum LogLevel { Info, Ok, Warn, Err, Step }

    class Logger
    {
        readonly object gate = new object();
        public string LogFile { get; private set; }
        public event Action<DateTime, LogLevel, string> OnLog;

        public Logger()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PBEFixer", "logs");
                Directory.CreateDirectory(dir);
                LogFile = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
            }
            catch { LogFile = null; }
        }

        public void Step(string m) { Write(LogLevel.Step, m); }
        public void Info(string m) { Write(LogLevel.Info, m); }
        public void Ok(string m) { Write(LogLevel.Ok, m); }
        public void Warn(string m) { Write(LogLevel.Warn, m); }
        public void Err(string m) { Write(LogLevel.Err, m); }

        void Write(LogLevel lv, string msg)
        {
            DateTime t = DateTime.Now;
            lock (gate)
            {
                try
                {
                    if (!string.IsNullOrEmpty(LogFile))
                        File.AppendAllText(LogFile,
                            string.Format("[{0}] [{1}] {2}\r\n", t.ToString("HH:mm:ss.fff"), lv, msg),
                            Encoding.UTF8);
                }
                catch { }
            }
            var h = OnLog;
            if (h != null) { try { h(t, lv, msg); } catch { } }
        }
    }

    // ============================ 路径探测 ============================
    class Paths
    {
        public string RiotClientExe;
        public string RiotClientDir;
        public string PbeDir;
        public string Product = "league_of_legends";
        public string Patchline = "pbe";
        public string Source = "";
        public readonly List<string> Traces = new List<string>();

        public bool Valid
        {
            get
            {
                return !string.IsNullOrEmpty(RiotClientExe) && File.Exists(RiotClientExe)
                    && !string.IsNullOrEmpty(PbeDir) && Directory.Exists(PbeDir);
            }
        }

        public static Paths Detect(Logger log)
        {
            var p = new Paths();

            if (DetectFromInstallsJson(p, log)) { p.Source = "RiotClientInstalls.json"; return p; }
            if (DetectCommonDrives(p, log)) { p.Source = "常见安装路径"; return p; }
            if (DetectFromRegistry(p, log)) { p.Source = "注册表"; return p; }
            if (DetectByScanning(p, log)) { p.Source = "磁盘扫描"; return p; }
            if (DetectFromRunningProcess(p, log)) { p.Source = "运行中进程"; return p; }

            p.Source = "未找到";
            return p;
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Trim().Replace('/', '\\').TrimEnd('\\');
        }

        static bool DetectFromInstallsJson(Paths p, Logger log)
        {
            string f = @"C:\ProgramData\Riot Games\RiotClientInstalls.json";
            if (!File.Exists(f)) return false;
            try
            {
                string txt = File.ReadAllText(f, Encoding.UTF8);

                Match rc = Regex.Match(txt, "\"rc_default\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                if (rc.Success)
                {
                    string exe = Norm(rc.Groups[1].Value);
                    if (File.Exists(exe)) { p.RiotClientExe = exe; p.RiotClientDir = Path.GetDirectoryName(exe); }
                }

                Match pbe = Regex.Match(txt,
                    "\"([^\"]*(?:PBE|pbe)[^\"]*)\"\\s*:\\s*\"([^\"]*RiotClientServices\\.exe)\"");
                if (pbe.Success)
                {
                    string dir = Norm(pbe.Groups[1].Value);
                    if (Directory.Exists(dir))
                    {
                        p.PbeDir = dir;
                        string exe2 = Norm(pbe.Groups[2].Value);
                        if (string.IsNullOrEmpty(p.RiotClientExe) && File.Exists(exe2))
                        {
                            p.RiotClientExe = exe2;
                            p.RiotClientDir = Path.GetDirectoryName(exe2);
                        }
                        p.Traces.Add("installs: " + dir);
                    }
                }
            }
            catch (Exception ex) { log.Warn("解析 RiotClientInstalls.json 失败: " + ex.Message); }
            return p.Valid;
        }

        static bool DetectCommonDrives(Paths p, Logger log)
        {
            foreach (DriveInfo d in GetFixedDrives())
            {
                string root = d.RootDirectory.FullName;
                string[] exeRel =
                {
                    @"Riot Games\Riot Client\RiotClientServices.exe",
                    @"Program Files\Riot Games\Riot Client\RiotClientServices.exe",
                    @"Program Files (x86)\Riot Games\Riot Client\RiotClientServices.exe"
                };
                foreach (string rel in exeRel)
                {
                    string cand = Path.Combine(root, rel);
                    if (File.Exists(cand))
                    {
                        p.RiotClientExe = cand;
                        p.RiotClientDir = Path.GetDirectoryName(cand);
                        break;
                    }
                }
                if (p.RiotClientExe != null) break;
            }

            foreach (DriveInfo d in GetFixedDrives())
            {
                string root = d.RootDirectory.FullName;
                string[] dirRel = { @"Riot Games\League of Legends (PBE)", @"Riot Games\League of Legends (PBE)\retail" };
                foreach (string rel in dirRel)
                {
                    string cand = Path.Combine(root, rel);
                    if (IsPbeDir(cand))
                    {
                        p.PbeDir = cand;
                        p.Traces.Add("common: " + cand);
                        break;
                    }
                }
                if (p.PbeDir != null) break;
            }
            return p.Valid;
        }

        static IEnumerable<DriveInfo> GetFixedDrives()
        {
            DriveInfo[] all;
            try { all = DriveInfo.GetDrives(); }
            catch { yield break; }
            foreach (DriveInfo d in all)
            {
                bool ok = false;
                try { ok = d.IsReady && d.DriveType == DriveType.Fixed; } catch { }
                if (ok) yield return d;
            }
        }

        static bool IsPbeDir(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                return File.Exists(Path.Combine(dir, "LeagueClient.exe"))
                    || File.Exists(Path.Combine(dir, "LeagueClient", "LeagueClient.exe"))
                    || Directory.Exists(Path.Combine(dir, "Game"));
            }
            catch { return false; }
        }

        // 从「可能是正式服」的线索推出来的目录，必须能证明自己是 PBE 才敢用，
        // 否则会把正式服的 lockfile 当 PBE 的清掉。
        static bool IsPbeDirStrict(string dir)
        {
            if (!IsPbeDir(dir)) return false;
            try
            {
                if (dir.IndexOf("PBE", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                string cfg = Path.Combine(dir, @"Config\LeagueClientSettings.yaml");
                if (File.Exists(cfg) && File.ReadAllText(cfg).IndexOf("pbe", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            catch { }
            return false;
        }

        static bool DetectFromRegistry(Paths p, Logger log)
        {
            try
            {
                // 这两个键名本身就落到 PBE，命中即采用
                string[] pbeKeys =
                {
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Riot Games, Inc.\League of Legends (PBE)",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Riot Games, Inc.\League of Legends (PBE)"
                };
                foreach (string k in pbeKeys)
                {
                    object v = Microsoft.Win32.Registry.GetValue(k, "InstallLocation", null);
                    if (v is string)
                    {
                        string dir = Norm((string)v);
                        if (IsPbeDir(dir)) { p.PbeDir = dir; p.Traces.Add("reg: " + k); }
                    }
                }
                // 正式服的键只能当兜底线索，必须再确认目录是 PBE 才用
                string[] liveKeys =
                {
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Riot Games, Inc.\League of Legends",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Riot Games, Inc.\League of Legends"
                };
                if (string.IsNullOrEmpty(p.PbeDir))
                {
                    foreach (string k in liveKeys)
                    {
                        object v = Microsoft.Win32.Registry.GetValue(k, "InstallLocation", null);
                        if (v is string)
                        {
                            string dir = Norm((string)v);
                            if (IsPbeDirStrict(dir)) { p.PbeDir = dir; p.Traces.Add("reg(live,已确认): " + k); }
                            else p.Traces.Add("reg(live,非 PBE 已跳过): " + k);
                        }
                    }
                }
            }
            catch (Exception ex) { log.Warn("读取注册表失败: " + ex.Message); }
            if (p.Valid) return true;
            if (!string.IsNullOrEmpty(p.PbeDir)) return false;
            return false;
        }

        static bool DetectByScanning(Paths p, Logger log)
        {
            foreach (DriveInfo d in GetFixedDrives())
            {
                string[] roots;
                try { roots = Directory.GetDirectories(d.RootDirectory.FullName); }
                catch { continue; }
                foreach (string sub in roots)
                {
                    string name = Path.GetFileName(sub);
                    if (!name.Equals("Riot Games", StringComparison.OrdinalIgnoreCase)) continue;

                    if (string.IsNullOrEmpty(p.RiotClientExe))
                    {
                        string exe = Path.Combine(sub, "Riot Client", "RiotClientServices.exe");
                        if (File.Exists(exe)) { p.RiotClientExe = exe; p.RiotClientDir = Path.GetDirectoryName(exe); }
                    }
                    if (string.IsNullOrEmpty(p.PbeDir))
                    {
                        string pbe = Path.Combine(sub, "League of Legends (PBE)");
                        if (IsPbeDir(pbe)) { p.PbeDir = pbe; p.Traces.Add("scan: " + pbe); }
                    }
                    if (p.Valid) return true;
                }
            }
            return p.Valid;
        }

        static bool DetectFromRunningProcess(Paths p, Logger log)
        {
            try
            {
                foreach (Process pr in Process.GetProcesses())
                {
                    try
                    {
                        string path = pr.MainModule != null ? pr.MainModule.FileName : null;
                        if (string.IsNullOrEmpty(path)) continue;
                        if (path.EndsWith("RiotClientServices.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            p.RiotClientExe = path;
                            p.RiotClientDir = Path.GetDirectoryName(path);
                        }
                        if (path.IndexOf("League of Legends (PBE)", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string dir = Path.GetDirectoryName(path);
                            while (!string.IsNullOrEmpty(dir) && !IsPbeDir(dir))
                            {
                                DirectoryInfo up = Directory.GetParent(dir);
                                if (up == null) break;
                                dir = up.FullName;
                            }
                            if (IsPbeDir(dir)) p.PbeDir = dir;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex) { log.Warn("进程探测失败: " + ex.Message); }
            return p.Valid;
        }

        public void SetRiotClientExe(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return;
            RiotClientExe = exe;
            RiotClientDir = Path.GetDirectoryName(exe);
        }
    }

    // ============================ 进程工具 ============================
    class ProcItem
    {
        public string Name;
        public int Pid;
        public string FilePath;
        public string Status = "运行中";
    }

    static class ProcessTools
    {
        public static readonly string[] Targets =
        {
            "RiotClientServices",
            "RiotClientCrashHandler",
            "RiotClientElectron",
            "Riot Client",
            "RiotClientFoundation",
            "LeagueClient",
            "LeagueClientUx",
            "LeagueClientUxRender",
            "League of Legends"
        };

        public static List<ProcItem> Snapshot()
        {
            var list = new List<ProcItem>();
            foreach (string n in Targets)
            {
                Process[] arr;
                try { arr = Process.GetProcessesByName(n); }
                catch { continue; }
                foreach (Process p in arr)
                {
                    var it = new ProcItem { Name = p.ProcessName, Pid = p.Id };
                    try { it.FilePath = p.MainModule != null ? p.MainModule.FileName : ""; }
                    catch { it.FilePath = "（受保护）"; }
                    list.Add(it);
                    try { p.Dispose(); } catch { }
                }
            }
            list.Sort((a, b) =>
            {
                int ra = Rank(a.Name), rb = Rank(b.Name);
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        static int Rank(string name)
        {
            if (name.Equals("RiotClientServices", StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.Equals("LeagueClient", StringComparison.OrdinalIgnoreCase)) return 1;
            if (name.Equals("LeagueClientUx", StringComparison.OrdinalIgnoreCase)) return 2;
            if (name.Equals("League of Legends", StringComparison.OrdinalIgnoreCase)) return 3;
            if (name.Equals("LeagueClientUxRender", StringComparison.OrdinalIgnoreCase)) return 4;
            if (name.Equals("RiotClientFoundation", StringComparison.OrdinalIgnoreCase)) return 5;
            if (name.Equals("RiotClientCrashHandler", StringComparison.OrdinalIgnoreCase)) return 8;
            if (name.Equals("Riot Client", StringComparison.OrdinalIgnoreCase)) return 9;
            return 6;
        }

        /// <summary>关掉全部目标进程并返回处置记录。必须确保进程完全退出，否则 lockfile 句柄不会释放。</summary>
        public static List<string> KillAll(Logger log, Action<string> progress)
        {
            var report = new List<string>();

            for (int round = 1; round <= 3; round++)
            {
                List<ProcItem> alive = Snapshot();
                if (alive.Count == 0)
                {
                    if (round > 1) report.Add("第 " + round + " 轮：已无残留进程");
                    break;
                }

                log.Info(string.Format("第 {0} 轮：发现 {1} 个目标进程", round, alive.Count));

                // 第一轮先礼貌关闭
                if (round == 1)
                {
                    foreach (ProcItem it in alive)
                    {
                        try
                        {
                            Process p = Process.GetProcessById(it.Pid);
                            bool sent = p.CloseMainWindow();
                            report.Add(string.Format("关闭窗口 {0}({1}) -> {2}", it.Name, it.Pid, sent ? "已发送" : "无窗口"));
                            p.Dispose();
                        }
                        catch (Exception ex) { report.Add(string.Format("关闭窗口 {0}({1}) 失败: {2}", it.Name, it.Pid, ex.Message)); }
                    }
                    Thread.Sleep(2500);
                }

                // 强制结束残留
                foreach (ProcItem it in alive)
                {
                    try
                    {
                        Process p = Process.GetProcessById(it.Pid);
                        if (!p.HasExited)
                        {
                            p.Kill();
                            p.WaitForExit(4000);
                            report.Add(string.Format("强制结束 {0}({1})", it.Name, it.Pid));
                            log.Warn(string.Format("强制结束 {0} (PID {1})", it.Name, it.Pid));
                        }
                        p.Dispose();
                    }
                    catch (ArgumentException) { }
                    catch (Exception ex)
                    {
                        report.Add(string.Format("结束 {0}({1}) 失败: {2}", it.Name, it.Pid, ex.Message));
                        log.Err(string.Format("结束 {0} (PID {1}) 失败: {2}", it.Name, it.Pid, ex.Message));
                    }
                }
                Thread.Sleep(1200);
            }

            List<ProcItem> left = Snapshot();
            if (left.Count == 0) log.Ok("所有客户端进程已清空");
            else
            {
                log.Err("仍有 " + left.Count + " 个进程未退出：" +
                        string.Join(", ", left.Select(x => x.Name + "(" + x.Pid + ")").ToArray()));
                report.Add("残留: " + string.Join(", ", left.Select(x => x.Name + "(" + x.Pid + ")").ToArray()));
            }
            return report;
        }
    }

    // ============================ 锁文件清理 ============================
    static class LockTools
    {
        public static List<string> CandidateLockFiles(Paths p)
        {
            var list = new List<string>();
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            list.Add(Path.Combine(la, @"Riot Games\Riot Client\Config\lockfile"));
            list.Add(Path.Combine(la, @"Riot Games\Riot Client\Config\lockfile_"));
            list.Add(Path.Combine(la, @"Riot Games\Riot Client\Config\lockfile.bak"));

            if (!string.IsNullOrEmpty(p.PbeDir))
            {
                list.Add(Path.Combine(p.PbeDir, "lockfile"));
                list.Add(Path.Combine(p.PbeDir, @"LeagueClient\lockfile"));
            }
            return list;
        }

        public static string BackupDir
        {
            get
            {
                string d = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PBEFixer", "backup");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        /// <summary>删除锁文件，删除前先备份。返回处理条数。</summary>
        public static int Clean(Paths p, Logger log, List<string> report)
        {
            int done = 0;
            foreach (string f in CandidateLockFiles(p))
            {
                if (!File.Exists(f)) continue;

                long size = 0;
                try { size = new FileInfo(f).Length; } catch { }

                // 备份
                try
                {
                    string bak = Path.Combine(BackupDir, "lockfile_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak");
                    File.Copy(f, bak, true);
                    log.Info("已备份锁文件 -> " + bak);
                }
                catch (Exception ex) { log.Warn("备份锁文件失败（不影响删除）: " + ex.Message); }

                bool deleted = false;
                for (int attempt = 1; attempt <= 6 && !deleted; attempt++)
                {
                    try
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                        File.Delete(f);
                        deleted = true;
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 6)
                        {
                            log.Err("删除锁文件失败: " + f + " -> " + ex.Message);
                            report.Add("删除失败: " + f);
                        }
                        else Thread.Sleep(400);
                    }
                }

                if (deleted)
                {
                    done++;
                    log.Ok(string.Format("已清除锁文件 {0}（{1} 字节）", f, size));
                    report.Add("已清除: " + f);
                }
            }
            if (done == 0)
            {
                log.Info("没有需要清除的锁文件（或本来就不存在）");
                report.Add("无锁文件需要清除");
            }
            return done;
        }

        /// <summary>解析 lockfile 得到 LCU 端口与令牌。</summary>
        public static bool TryReadLcu(Paths p, out int port, out string token)
        {
            port = 0; token = null;
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string f = Path.Combine(la, @"Riot Games\Riot Client\Config\lockfile");
            if (!File.Exists(f)) return false;
            try
            {
                string txt;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                    txt = sr.ReadToEnd();
                string[] parts = txt.Split(':');
                if (parts.Length >= 5)
                {
                    int pt;
                    if (int.TryParse(parts[2], out pt))
                    {
                        port = pt;
                        token = parts[3];
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    // ============================ 修复引擎 ============================
    class FixOptions
    {
        public bool DeepNetworkFix;     // netsh winsock reset + flushdns（默认关闭）
        public bool CleanCrashDumps;    // 清理崩溃残留
        public bool LaunchAfterFix = true;
    }

    class FixResult
    {
        public bool Success;
        public string Message;
        public List<string> Steps = new List<string>();
        public TimeSpan Elapsed;
    }

    class FixEngine
    {
        readonly Logger log;
        readonly FixOptions opt;
        public Paths Paths;

        public event Action<int, string> Progress;

        public FixEngine(Logger logger, FixOptions options)
        {
            log = logger;
            opt = options;
        }

        void Report(int pct, string text)
        {
            var h = Progress;
            if (h != null) { try { h(pct, text); } catch { } }
        }

        public FixResult Run()
        {
            var sw = Stopwatch.StartNew();
            var res = new FixResult();

            try
            {
                // ---------- 1. 探测路径 ----------
                Report(4, "正在定位 Riot Client 与 PBE…");
                log.Step("===== 第 1 步：定位安装路径 =====");
                if (this.Paths == null) this.Paths = Paths.Detect(log);

                if (Paths == null || string.IsNullOrEmpty(Paths.RiotClientExe) || !File.Exists(Paths.RiotClientExe))
                {
                    res.Success = false;
                    res.Message = "找不到 RiotClientServices.exe，请手动指定。";
                    log.Err(res.Message);
                    return res;
                }
                log.Ok("Riot Client: " + Paths.RiotClientExe + "（来源：" + Paths.Source + "）");

                if (string.IsNullOrEmpty(Paths.PbeDir) || !Directory.Exists(Paths.PbeDir))
                {
                    res.Success = false;
                    res.Message = "找不到 PBE 游戏目录，请手动指定。";
                    log.Err(res.Message);
                    return res;
                }
                log.Ok("PBE 目录: " + Paths.PbeDir);

                // ---------- 2. 记录修复前状态 ----------
                Report(12, "正在记录修复前状态…");
                log.Step("===== 第 2 步：记录当前状态 =====");
                List<ProcItem> before = ProcessTools.Snapshot();
                log.Info("修复前进程数: " + before.Count);
                foreach (ProcItem it in before) log.Info("  " + it.Name + " PID=" + it.Pid);
                if (before.Count > 1)
                    log.Warn("检测到 " + before.Count + " 个客户端进程并存 —— 多实例会互相争抢 lockfile，必须先全部结束");
                res.Steps.Add("修复前进程: " + before.Count);

                string lk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Riot Games\Riot Client\Config\lockfile");
                if (File.Exists(lk))
                {
                    DateTime mt = File.GetLastWriteTime(lk);
                    log.Info("lockfile 存在，最后写入 " + mt.ToString("HH:mm:ss"));
                }

                // ---------- 3. 结束全部实例 ----------
                Report(22, "正在结束所有客户端进程…");
                log.Step("===== 第 3 步：清空客户端进程（含旧实例） =====");
                List<string> killReport = ProcessTools.KillAll(log, s => log.Info(s));
                res.Steps.AddRange(killReport);

                // 复检
                List<ProcItem> mid = ProcessTools.Snapshot();
                if (mid.Count > 0)
                    log.Warn("进程清理后仍残留 " + mid.Count + " 个，继续尝试清除锁文件");

                // ---------- 4. 清理锁文件 ----------
                Report(38, "正在清理锁文件…");
                log.Step("===== 第 4 步：清理 lockfile =====");
                var lockReport = new List<string>();
                int removed = LockTools.Clean(Paths, log, lockReport);
                res.Steps.AddRange(lockReport);

                // ---------- 5. 可选：崩溃残留 ----------
                if (opt.CleanCrashDumps)
                {
                    Report(46, "正在清理崩溃残留…");
                    log.Step("===== 第 5 步：清理崩溃残留 =====");
                    CleanCrashDumps();
                }

                // ---------- 6. 可选：网络栈 ----------
                if (opt.DeepNetworkFix)
                {
                    Report(52, "正在重置网络栈…");
                    log.Step("===== 网络深度修复（winsock / DNS） =====");
                    RunHidden("netsh", "winsock reset");
                    RunHidden("ipconfig", "/flushdns");
                    log.Ok("winsock 与 DNS 缓存已重置（需重启系统才完全生效）");
                }

                // ---------- 7. 启动客户端 ----------
                if (!opt.LaunchAfterFix)
                {
                    res.Success = true;
                    res.Message = "已清理完成（未启动客户端）。";
                    Report(100, "完成");
                    return res;
                }

                Report(58, "正在启动 Riot Client…");
                log.Step("===== 第 6 步：启动客户端 =====");
                DateTime launchAt = DateTime.Now;
                string args = string.Format("--launch-product={0} --launch-patchline={1}",
                    Paths.Product, Paths.Patchline);
                log.Info("命令: \"" + Paths.RiotClientExe + "\" " + args);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = Paths.RiotClientExe,
                    Arguments = args,
                    WorkingDirectory = Paths.RiotClientDir,
                    UseShellExecute = false
                };

                Process child = null;
                try
                {
                    child = Process.Start(psi);
                    log.Ok("已启动 RiotClientServices (PID " + (child != null ? child.Id.ToString() : "?") + ")");
                }
                catch (Exception ex)
                {
                    res.Success = false;
                    res.Message = "启动客户端失败: " + ex.Message;
                    log.Err(res.Message);
                    return res;
                }

                // ---------- 8. 等待真正就绪 ----------
                Report(65, "等待客户端初始化…");
                log.Step("===== 第 7 步：等待客户端就绪 =====");

                bool ready = false;
                DateTime deadline = DateTime.Now.AddSeconds(180);
                int lastPct = 65;

                while (DateTime.Now < deadline)
                {
                    Thread.Sleep(2000);

                    bool lockFresh = false;
                    try
                    {
                        if (File.Exists(lk))
                        {
                            DateTime mt = File.GetLastWriteTime(lk);
                            lockFresh = mt >= launchAt.AddSeconds(-2);
                        }
                    }
                    catch { }

                    bool uxAlive = Process.GetProcessesByName("LeagueClientUx").Length > 0
                                || Process.GetProcessesByName("LeagueClient").Length > 0;

                    if (lockFresh && uxAlive)
                    {
                        ready = true;
                        break;
                    }

                    int elapsed = (int)(DateTime.Now - launchAt).TotalSeconds;
                    int pct = 65 + Math.Min(25, elapsed / 6);
                    if (pct > lastPct)
                    {
                        lastPct = pct;
                        Report(pct, "等待客户端初始化… " + elapsed + "s");
                    }
                }

                // ---------- 9. 结果核验 ----------
                Report(94, "正在核验结果…");
                log.Step("===== 第 8 步：核验结果 =====");

                List<ProcItem> after = ProcessTools.Snapshot();
                log.Info("修复后进程:");
                foreach (ProcItem it in after) log.Info("  " + it.Name + " PID=" + it.Pid);

                int port; string token;
                bool lcu = LockTools.TryReadLcu(Paths, out port, out token);
                if (lcu) log.Ok("LCU 端口: " + port);

                int serviceCount = after.Count(x => x.Name.Equals("RiotClientServices", StringComparison.OrdinalIgnoreCase));
                if (serviceCount <= 1) log.Ok("RiotClientServices 实例数: " + serviceCount + "（正常）");
                else log.Err("仍有 " + serviceCount + " 个 RiotClientServices 并存");

                res.Elapsed = sw.Elapsed;
                Report(100, "完成");

                if (ready && serviceCount <= 1)
                {
                    res.Success = true;
                    res.Message = string.Format("修复完成，客户端已就绪（{0:F1} 秒）。", sw.Elapsed.TotalSeconds);
                    log.Ok(res.Message);
                }
                else if (ready)
                {
                    res.Success = true;
                    res.Message = string.Format("客户端已就绪，但仍有多个服务实例（{0} 个），建议重启电脑。", serviceCount);
                    log.Warn(res.Message);
                }
                else
                {
                    res.Success = false;
                    res.Message = "客户端在 180 秒内未完成初始化。请查看日志，或手动启动一次 Riot Client。";
                    log.Err(res.Message);
                }
                return res;
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Message = "修复过程中出错: " + ex.Message;
                log.Err(res.Message);
                log.Err(ex.ToString());
                return res;
            }
        }

        void CleanCrashDumps()
        {
            try
            {
                string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] roots =
                {
                    Path.Combine(la, @"Riot Games\League of Legends PBE"),
                    Path.Combine(la, @"Riot Games\League of Legends")
                };
                int n = 0;
                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (string crash in Directory.GetDirectories(root, "Crashes", SearchOption.AllDirectories))
                    {
                        foreach (string d in Directory.GetDirectories(crash))
                        {
                            try
                            {
                                if ((DateTime.Now - Directory.GetLastWriteTime(d)).TotalDays < 0.02) continue;
                                Directory.Delete(d, true);
                                n++;
                            }
                            catch { }
                        }
                    }
                }
                log.Ok("已清理 " + n + " 个崩溃残留目录");
            }
            catch (Exception ex) { log.Warn("清理崩溃残留失败: " + ex.Message); }
        }

        void RunHidden(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(15000);
                    log.Info(exe + " " + args + " -> " + p.ExitCode);
                    if (!string.IsNullOrWhiteSpace(o)) log.Info(o.Trim());
                }
            }
            catch (Exception ex) { log.Warn(exe + " 执行失败: " + ex.Message); }
        }
    }

    // ============================ --check 模式 ============================
    static class CheckMode
    {
        public static void Run(string outFile)
        {
            var sb = new StringBuilder();
            try
            {
                var log = new Logger();
                var p = Paths.Detect(log);

                sb.AppendLine("ROOT=" + AppDomain.CurrentDomain.BaseDirectory);
                sb.AppendLine("IS_ADMIN=" + IsAdmin());
                sb.AppendLine("SOURCE=" + p.Source);
                sb.AppendLine("RIOT_CLIENT=" + p.RiotClientExe);
                sb.AppendLine("RIOT_CLIENT_EXISTS=" + (!string.IsNullOrEmpty(p.RiotClientExe) && File.Exists(p.RiotClientExe)));
                sb.AppendLine("PBE_DIR=" + p.PbeDir);
                sb.AppendLine("PBE_EXISTS=" + (!string.IsNullOrEmpty(p.PbeDir) && Directory.Exists(p.PbeDir)));
                sb.AppendLine("VALID=" + p.Valid);
                foreach (string t in p.Traces) sb.AppendLine("TRACE=" + t);

                sb.AppendLine("--- 进程 ---");
                foreach (ProcItem it in ProcessTools.Snapshot())
                    sb.AppendLine("PROC=" + it.Name + "|" + it.Pid);

                sb.AppendLine("--- 锁文件 ---");
                foreach (string f in LockTools.CandidateLockFiles(p))
                    sb.AppendLine("LOCK=" + f + "|" + File.Exists(f));

                int port; string token;
                sb.AppendLine("LCU=" + LockTools.TryReadLcu(p, out port, out token) + "|" + port);

                sb.AppendLine("LOG=" + log.LogFile);
            }
            catch (Exception ex)
            {
                sb.AppendLine("ERROR=" + ex.Message);
            }
            try { File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8); }
            catch { }
        }

        static bool IsAdmin()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var pr = new System.Security.Principal.WindowsPrincipal(id);
                return pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    // ============================ 自绘卡片 ============================
    // 自绘进度条：系统 ProgressBar 在深色界面上会露出一条白底
    class MiniBar : Control
    {
        int _value;
        int _max = 100;

        public int Value
        {
            get { return _value; }
            set { _value = value < 0 ? 0 : (value > _max ? _max : value); Invalidate(); }
        }

        public int Maximum
        {
            get { return _max; }
            set { _max = value <= 0 ? 1 : value; Invalidate(); }
        }

        public MiniBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(0x0B, 0x0D, 0x12)))
                g.FillRectangle(b, r);

            int w = (int)((double)(Width - 2) * _value / _max);
            if (w > 0)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x3B, 0x82, 0xF6)))
                    g.FillRectangle(b, 1, 1, w, Height - 2);
            }

            using (Pen p = new Pen(Color.FromArgb(0x2A, 0x33, 0x40)))
                g.DrawRectangle(p, r);
        }
    }

    // 日志窗口
    // 深色复选框，和语言页的开关同一套外观
    class DarkChk : CheckBox
    {
        public DarkChk()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = false;
            Width = 420;
            Height = 24;
            Font = new Font("Microsoft YaHei UI", 9f);
            ForeColor = Color.FromArgb(0x8B, 0x8B, 0x9C);
            BackColor = Color.FromArgb(0x16, 0x1B, 0x23);
            Cursor = Cursors.Hand;
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

        static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r, int radius)
        {
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int s = 16, y = (Height - s) / 2;
            Rectangle box = new Rectangle(0, y, s, s);
            if (Checked)
            {
                using (System.Drawing.Drawing2D.GraphicsPath p = Round(box, 4))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x3B, 0x82, 0xF6))) g.FillPath(b, p);
            }
            else
            {
                using (System.Drawing.Drawing2D.GraphicsPath p = Round(box, 4))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(0x1E, 0x25, 0x31))) g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.FromArgb(0x2A, 0x33, 0x40), 1f)) g.DrawPath(pen, p);
                }
            }
            if (Checked)
            {
                using (Pen pn = new Pen(Color.White, 2f))
                    g.DrawLines(pn, new Point[] { new Point(4, y + 8), new Point(7, y + 11), new Point(12, y + 5) });
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(s + 8, 0, Width - s - 8, Height), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
    class FixLogHost : Form
    {
        public readonly RichTextBox Log;

        public FixLogHost(string title)
        {
            Text = title;
            ClientSize = new Size(640, 400);
            // 日志窗是独立顶层窗口，跟着系统 DPI 一起缩放
            Load += (s, e) => PbeUi.Scale.Apply(this, 640, 400);
            BackColor = Color.FromArgb(0x0E, 0x11, 0x16);
            ForeColor = Color.FromArgb(0xE8, 0xEA, 0xF0);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            Padding = new Padding(10);

            Log = new RichTextBox();
            Log.Dock = DockStyle.Fill;
            Log.BackColor = Color.FromArgb(0x0B, 0x0D, 0x12);
            Log.ForeColor = Color.FromArgb(0xB6, 0xC2, 0xD4);
            Log.BorderStyle = BorderStyle.None;
            Log.ReadOnly = true;
            Log.Font = new Font("Consolas", 9F);
            Log.DetectUrls = false;
            Log.ScrollBars = RichTextBoxScrollBars.Vertical;
            Controls.Add(Log);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            // 日志窗口只隐藏不销毁：内容在内存里，再打开还在
            if (e.CloseReason != CloseReason.ApplicationExitCall && e.CloseReason != CloseReason.WindowsShutDown)
            {
                e.Cancel = true;
                Hide();
            }
        }
    }

    // 深色下拉菜单配色
    class FixMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Color.FromArgb(0x3B, 0x82, 0xF6); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(0x3B, 0x82, 0xF6); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(0x3B, 0x82, 0xF6); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(0x3B, 0x82, 0xF6); } }
        public override Color MenuBorder { get { return Color.FromArgb(0x2A, 0x33, 0x40); } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(0x1D, 0x24, 0x2E); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(0x1D, 0x24, 0x2E); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(0x1D, 0x24, 0x2E); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(0x1D, 0x24, 0x2E); } }
        public override Color SeparatorDark { get { return Color.FromArgb(0x2A, 0x33, 0x40); } }
        public override Color SeparatorLight { get { return Color.FromArgb(0x2A, 0x33, 0x40); } }
    }
    // 圆角按钮（半径 7），和语言切换页的自绘按钮保持一致
    class RoundBtn : Control
    {
        public bool Primary = false;
        public Color Surface = Color.FromArgb(0x0E, 0x11, 0x16);
        bool hover = false, down = false;

        public RoundBtn()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            BackColor = Surface;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        // 文字放不下就自动降半号，保证按钮上不会出现半截字
        Font FitFont()
        {
            Font f = Font;
            int avail = Width - 14;
            if (avail <= 10) return f;
            if (TextRenderer.MeasureText(Text, f).Width <= avail) return f;
            float sz = f.Size;
            while (sz > 6.5f)
            {
                sz -= 0.5f;
                Font t = new Font(f.FontFamily, sz, f.Style);
                if (TextRenderer.MeasureText(Text, t).Width <= avail) return t;
                t.Dispose();
            }
            return f;
        }

        protected override void OnPaint(PaintEventArgs e)        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg, fg, bd;
            if (Primary)
            {
                bg = down ? Color.FromArgb(0x2C, 0x66, 0xC9) : (hover ? Color.FromArgb(0x55, 0x94, 0xF8) : Color.FromArgb(0x3B, 0x82, 0xF6));
                fg = Color.White;
                bd = bg;
            }
            else
            {
                bg = hover ? Color.FromArgb(0x24, 0x2C, 0x38) : Color.FromArgb(0x1A, 0x20, 0x29);
                fg = Color.FromArgb(0xE8, 0xEA, 0xF0);
                bd = hover ? Color.FromArgb(0x3A, 0x44, 0x55) : Color.FromArgb(0x2A, 0x33, 0x40);
            }
            int d = 14;
            using (System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, path);
                using (Pen pen = new Pen(bd)) g.DrawPath(pen, path);
            }
            Font f2 = FitFont();
            TextRenderer.DrawText(g, Text, f2, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (!object.ReferenceEquals(f2, Font)) f2.Dispose();
        }
    }
    class CardPanel : Panel
    {
        public Color BorderColor = Color.FromArgb(0x2A, 0x33, 0x40);
        public Color FillColor = Color.FromArgb(0x16, 0x1B, 0x23);
        public int Radius = 10;

        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = RoundRect(r, Radius))
            {
                using (var b = new SolidBrush(FillColor)) e.Graphics.FillPath(b, path);
                using (var pen = new Pen(BorderColor, 1f)) e.Graphics.DrawPath(pen, path);
            }
            base.OnPaint(e);
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // ============================ 主窗体 ============================
    class MainForm : Form
    {
        // 配色
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_BORDER = Color.FromArgb(0x2A, 0x33, 0x40);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);
        static readonly Color C_ACCENT = Color.FromArgb(0x3B, 0x82, 0xF6);
        static readonly Color C_OK = Color.FromArgb(61, 214, 140);
        static readonly Color C_WARN = Color.FromArgb(245, 166, 35);
        static readonly Color C_ERR = Color.FromArgb(240, 91, 91);

        Logger log;
        Paths paths;
        FixEngine engine;
        bool running;

        Label lblStatus;
        Label lblRiot;
        Label lblPbe;
        Label lblSource;
        ListView lvProcs;
        Label lblEmpty;
        RichTextBox rtbLog;
        MiniBar pgb;
        RoundBtn btnScan, btnFix, btnBrowse, btnLog;
        Form advHost;
        FixLogHost fixLog;
        Panel content;
        RoundBtn advBtn;
        bool embedded;
        CheckBox chkDeep, chkCrash, chkLaunch;

        public MainForm()
        {
            log = new Logger();
            log.OnLog += AppendLog;

            InitializeUi();
            StartPosition = FormStartPosition.CenterScreen;

            ThreadPool.QueueUserWorkItem(_ => DoScan());
        }

        // ---------------- UI ----------------
        void InitializeUi()
        {
            Text = "PBE 卡更新修复";
            ClientSize = new Size(900, 288);
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            // 标题
            // 标题由外壳统一提供（单页模式，不再单独画 logo 与副标题）

            // 状态徽标
            lblStatus = new Label
            {
                Text = "准备中",
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                ForeColor = C_SUB,
                Location = new Point(572, 134),
                Size = new Size(340, 26),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(lblStatus);

            // 路径卡片
            var cardPath = new CardPanel { Location = new Point(24, 0), Size = new Size(340, 120) };
            Controls.Add(cardPath);

            cardPath.Controls.Add(MakeField("Riot Client", 14, 8));
            lblRiot = MakeValue("检测中…", 14, 26, 312);
            cardPath.Controls.Add(lblRiot);

            cardPath.Controls.Add(MakeField("PBE 游戏目录", 14, 52));
            lblPbe = MakeValue("检测中…", 14, 70, 312);
            cardPath.Controls.Add(lblPbe);

            lblSource = new Label
            {
                Text = "",
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Location = new Point(14, 94),
                Size = new Size(312, 16),
                TextAlign = ContentAlignment.MiddleLeft
            };
            cardPath.Controls.Add(lblSource);

            // 进程卡片
            var cardProc = new CardPanel { Location = new Point(376, 0), Size = new Size(500, 120) };
            Controls.Add(cardProc);

            var lblProcCap = MakeCaption("当前客户端进程", 14, 8);
            cardProc.Controls.Add(lblProcCap);

            lvProcs = new ListView
            {
                Location = new Point(14, 50),
                Size = new Size(472, 62),
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                Scrollable = false,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(0x0B, 0x0D, 0x12),
                ForeColor = C_TEXT,
                Font = new Font("Consolas", 9F),
                // 系统自带的表头在暗色界面里会把「列宽以外的空白」画成一条白块，
                // 缩放后更明显，所以表头自己画，ListView 只要数据区
                HeaderStyle = ColumnHeaderStyle.None
            };
            lvProcs.Columns.Add("进程", 150);
            lvProcs.Columns.Add("PID", 56);
            // 列宽合计必须正好等于控件宽度，否则右侧会多出一条空白
            lvProcs.Columns.Add("路径", 266);
            lvProcs.OwnerDraw = true;
            lvProcs.DrawColumnHeader += LvDrawHeader;
            lvProcs.DrawItem += (s, e) => { };
            lvProcs.DrawSubItem += LvDrawSubItem;
            cardProc.Controls.Add(lvProcs);

            var procHead = new Panel();
            procHead.Bounds = new Rectangle(14, 30, 472, 20);
            procHead.BackColor = lvProcs.BackColor;
            procHead.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C_BORDER))
                    e.Graphics.DrawLine(pen, 0, procHead.Height - 1, procHead.Width, procHead.Height - 1);
            };
            cardProc.Controls.Add(procHead);
            string[] heads = { "进程", "PID", "路径" };
            int[] hx = { 2, 152, 208 };
            int[] hw = { 148, 54, 262 };
            for (int i = 0; i < heads.Length; i++)
            {
                Label h = new Label();
                h.Text = heads[i];
                h.AutoSize = false;
                h.TextAlign = ContentAlignment.MiddleLeft;
                h.Bounds = new Rectangle(hx[i], 1, hw[i], 17);
                h.BackColor = lvProcs.BackColor;
                h.ForeColor = C_SUB;
                h.Font = new Font("Consolas", 8.5F);
                procHead.Controls.Add(h);
            }

            lblEmpty = new Label();
            lblEmpty.Text = "当前没有 Riot Client / PBE 相关进程在运行";
            lblEmpty.ForeColor = C_SUB;
            lblEmpty.Font = new Font("Microsoft YaHei UI", 9F);
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.BackColor = lvProcs.BackColor;
            lblEmpty.Bounds = new Rectangle(lvProcs.Left, lvProcs.Top + 20, lvProcs.Width, lvProcs.Height - 20);
            lblEmpty.Visible = false;
            cardProc.Controls.Add(lblEmpty);

            // 按钮区
            btnScan = MakeButton("检测路径与进程", 24, 128, 140, false);
            btnScan.Click += (s, e) => ThreadPool.QueueUserWorkItem(_ => DoScan());

            btnFix = MakeButton("一键修复更新卡死", 172, 128, 168, true);
            btnFix.Click += (s, e) => StartFix();

            btnBrowse = MakeButton("手动指定路径", 348, 128, 112, false);
            btnBrowse.Click += (s, e) => BrowsePath();

            btnLog = MakeButton("查看日志", 468, 128, 92, false);
            btnLog.Click += (s, e) => OpenLogFolder();

            Controls.Add(btnScan); Controls.Add(btnFix);
            Controls.Add(btnBrowse); Controls.Add(btnLog);

            // 少用的选项收进「高级」菜单，主界面只留常用操作
            BuildAdvanced();

            BuildContentHost();

            // 进度
            pgb = new MiniBar
            {
                Location = new Point(24, 170),
                Size = new Size(852, 6),
                Value = 0
            };
            Controls.Add(pgb);

            // 日志改为独立小窗，从「高级」菜单打开，主界面不再常驻日志区
            fixLog = new FixLogHost("运行日志 · PBE 卡更新修复");
            rtbLog = fixLog.Log;

            AppendLog(DateTime.Now, LogLevel.Info, "就绪。主界面点「一键修复更新卡死」开始。日志目录: " + (log.LogFile ?? "不可用"));

            // 独立运行时自己负责 DPI/小屏缩放；被外壳嵌入时由外壳统一缩放
            Load += (s, e) => { if (!embedded) PbeUi.Scale.Apply(this, 900, 260); };
        }

        void BuildContentHost()
        {
            content = new Panel();
            content.Bounds = new Rectangle(0, 68, 900, 192);
            content.BackColor = C_BG;
            Controls.Add(content);

            var moves = new System.Collections.Generic.List<Control>();
            foreach (Control c in Controls) if (c != content && c != advBtn) moves.Add(c);
            foreach (var c in moves) { Controls.Remove(c); content.Controls.Add(c); }
            SetEmbedded(false);
        }

        public void SetEmbedded(bool emb)
        {
            embedded = emb;
            if (advBtn != null) advBtn.Visible = !emb;
            if (content == null) return;
            content.Top = emb ? 0 : 68;
            ClientSize = new Size(900, emb ? 192 : 260);
        }

        public void OpenAdv()
        {
            try { advHost.Show(); advHost.BringToFront(); } catch (ObjectDisposedException) { }
        }

        public void OpenLog()
        {
#if FIXER
            EnsureLog();
            fixLog.Show();
            fixLog.BringToFront();
#else
            PbeToolkit.LogHub.ShowHost();
#endif
        }
        // 少用的修复选项 + 日志入口，都收进「高级」菜单
        void BuildAdvanced()
        {
            advHost = new Form();
            advHost.Text = "高级设置 · 卡更新修复";
            advHost.ClientSize = new Size(420, 190);
            advHost.Load += (s, e) => PbeUi.Scale.Apply(advHost, 420, 190);
            advHost.BackColor = C_BG;
            advHost.ForeColor = C_TEXT;
            advHost.Font = new Font("Microsoft YaHei UI", 9F);
            advHost.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            advHost.MaximizeBox = false;
            advHost.MinimizeBox = false;
            advHost.ShowInTaskbar = false;
            advHost.StartPosition = FormStartPosition.CenterScreen;
            advHost.FormClosing += (s, e) =>
            {
                if (e.CloseReason != CloseReason.ApplicationExitCall && e.CloseReason != CloseReason.WindowsShutDown) { e.Cancel = true; ((Form)s).Hide(); }
            };


            chkLaunch = MakeCheck("修复完成后自动启动客户端", 18, 42, true);
            advHost.Controls.Add(chkLaunch);

            chkCrash = MakeCheck("清理崩溃残留文件", 18, 72, false);
            advHost.Controls.Add(chkCrash);

            chkDeep = MakeCheck("深度重置网络栈（较慢）", 18, 102, false);
            advHost.Controls.Add(chkDeep);

            advBtn = new RoundBtn();
            advBtn.Text = "高级 ▾";
            advBtn.Bounds = new Rectangle(770, 24, 106, 30);
            advBtn.Surface = C_BG;
            advBtn.Font = new Font("Microsoft YaHei UI", 9F);
            advBtn.Click += (s, e) => ShowAdvMenu(advBtn);
            Controls.Add(advBtn);
            advBtn.BringToFront();
        }

        void ShowAdvMenu(Control anchor)
        {
            Color hi = Color.FromArgb(0x1D, 0x24, 0x2E);
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new ToolStripProfessionalRenderer(new FixMenuColors());
            m.BackColor = hi;
            m.ForeColor = C_TEXT;
            m.ShowImageMargin = false;
            m.Font = new Font("Microsoft YaHei UI", 9F);

            ToolStripMenuItem a = new ToolStripMenuItem("高级设置");
            a.ForeColor = C_TEXT; a.BackColor = hi;
            a.Click += (s, e) =>
            {
                try { advHost.Show(); advHost.BringToFront(); } catch (ObjectDisposedException) { }
            };
            m.Items.Add(a);

            ToolStripMenuItem b = new ToolStripMenuItem("运行日志");
            b.ForeColor = C_TEXT; b.BackColor = hi;
            b.Click += (s, e) => OpenLog();
            m.Items.Add(b);

            m.Show(anchor, new Point(0, anchor.Height + 2));
        }
        // 深色表头 / 行绘制
        void LvDrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Color.FromArgb(0x1D, 0x24, 0x2E)))
                e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(C_BORDER))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            var f = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, f, r,
                Color.FromArgb(0x8B, 0x8B, 0x9C),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            f.Dispose();
        }

        void LvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            Color bg = (e.ItemIndex % 2 == 0) ? Color.FromArgb(0x0B, 0x0D, 0x12) : Color.FromArgb(0x1D, 0x24, 0x2E);
            bool selected = e.Item.Selected;
            if (selected) bg = Color.FromArgb(40, 62, 96);

            using (var b = new SolidBrush(bg))
                e.Graphics.FillRectangle(b, e.Bounds);

            var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lvProcs.Font, r, e.Item.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left
                | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
            }
            catch { }
        }

        // 卡片标题：与另两页同一套（10pt 加粗、主文字色）
        Label MakeCaption(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                ForeColor = C_TEXT,
                Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
                Location = new Point(x, y),
                AutoSize = true
            };
        }

        // 字段名：小号灰色，和标题拉开层级
        Label MakeField(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Location = new Point(x, y),
                AutoSize = true
            };
        }

        Label MakeValue(string text, int x, int y, int w)
        {
            return new Label
            {
                Text = text,
                ForeColor = C_TEXT,
                Font = new Font("Consolas", 9F),
                Location = new Point(x, y),
                Size = new Size(w, 20),
                AutoEllipsis = true
            };
        }

        // 圆角按钮：与语言切换页同一套（半径 7、hover 变色、主按钮蓝底白字）
        RoundBtn MakeButton(string text, int x, int y, int w, bool primary)
        {
            RoundBtn b = new RoundBtn();
            b.Text = text;
            b.Bounds = new Rectangle(x, y, w, 32);
            b.Primary = primary;
            b.Surface = C_BG;
            return b;
        }
        CheckBox MakeCheck(string text, int x, int y, bool chk)
        {
            return new DarkChk { Text = text, Location = new Point(x, y), Checked = chk };
        }

        // 把三个开关交给统一的高级设置窗（合并版只有一个入口）
        public int MountAdvanced(Control host)
        {
            // 高级窗口被真正关闭时会连带 Dispose 这三个开关，再打开高级设置必须能重建，
            // 否则会抛「无法访问已释放的对象。对象名: DarkCheck」。
            if (chkLaunch == null || chkLaunch.IsDisposed) chkLaunch = MakeCheck("修复完成后自动启动客户端", 0, 0, true);
            if (chkCrash == null || chkCrash.IsDisposed) chkCrash = MakeCheck("清理崩溃残留文件", 0, 0, false);
            if (chkDeep == null || chkDeep.IsDisposed) chkDeep = MakeCheck("深度重置网络栈（较慢）", 0, 0, false);

            Control[] arr = new Control[] { chkLaunch, chkCrash, chkDeep };
            int n = 0;
            foreach (Control c in arr)
            {
                if (c == null) continue;
                host.Controls.Add(c);
                c.Location = new Point(18, 40 + n * 28);
                c.Width = 420;
                c.Height = 24;
                c.BackColor = Color.FromArgb(0x16, 0x1B, 0x23);
                n++;
            }
            return 40 + n * 28;
        }

        // 外壳关窗时想知道是不是正在修复
        public bool IsRunning { get { return running; } }

        // ---------------- 日志 ----------------
        void AppendLog(DateTime t, LogLevel lv, string msg)
        {
#if !FIXER
            string tag0 = "·";
            Color c0 = Color.FromArgb(0xB6, 0xC2, 0xD4);
            switch (lv)
            {
                case LogLevel.Ok: c0 = C_OK; tag0 = "√"; break;
                case LogLevel.Warn: c0 = C_WARN; tag0 = "!"; break;
                case LogLevel.Err: c0 = C_ERR; tag0 = "×"; break;
                case LogLevel.Step: c0 = C_ACCENT; tag0 = ">"; break;
            }
            PbeToolkit.LogHub.Write("修复", tag0 + " " + msg, c0);
            return;
#endif
            EnsureLog();
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<DateTime, LogLevel, string>(AppendLog), t, lv, msg); } catch { }
                return;
            }

            Color c = Color.FromArgb(0xB6, 0xC2, 0xD4);
            string tag = "·";
            switch (lv)
            {
                case LogLevel.Ok: c = C_OK; tag = "√"; break;
                case LogLevel.Warn: c = C_WARN; tag = "!"; break;
                case LogLevel.Err: c = C_ERR; tag = "×"; break;
                case LogLevel.Step: c = C_ACCENT; tag = ">"; break;
                default: c = Color.FromArgb(0xB6, 0xC2, 0xD4); tag = "·"; break;
            }

            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionLength = 0;
            rtbLog.SelectionColor = Color.FromArgb(0x6B, 0x72, 0x80);
            rtbLog.AppendText(t.ToString("HH:mm:ss") + " ");
            rtbLog.SelectionColor = c;
            rtbLog.AppendText(tag + " " + msg + "\r\n");
            rtbLog.SelectionColor = rtbLog.ForeColor;
            rtbLog.ScrollToCaret();
            // 每 8 条存一次快照：逐条序列化整个富文本时，修复过程上百条日志会明显拖慢
            if (++sinceSave >= 8)
            {
                sinceSave = 0;
                try { logRtf = rtbLog.Rtf; } catch { }
            }
        }

        string logRtf;
        int sinceSave;

        void EnsureLog()
        {
            if (fixLog != null && !fixLog.IsDisposed && rtbLog != null && !rtbLog.IsDisposed) return;
            fixLog = new FixLogHost("运行日志 · PBE 卡更新修复");
            rtbLog = fixLog.Log;
            if (!string.IsNullOrEmpty(logRtf))
            {
                try { rtbLog.Rtf = logRtf; } catch { }
            }
        }

        // ---------------- 检测 ----------------
        void DoScan()
        {
            SetStatus("正在检测…", C_SUB);
            SetBusy(true);

            Paths p = null;
            try { p = Paths.Detect(log); }
            catch (Exception ex) { log.Err("检测失败: " + ex.Message); }

            List<ProcItem> procs;
            try { procs = ProcessTools.Snapshot(); }
            catch { procs = new List<ProcItem>(); }

            if (InvokeRequired)
            {
                try { Invoke(new Action<Paths, List<ProcItem>>(ApplyScan), p, procs); } catch { }
            }
            else ApplyScan(p, procs);
        }

        void ApplyScan(Paths p, List<ProcItem> procs)
        {
            paths = p;

            if (paths != null && !string.IsNullOrEmpty(paths.RiotClientExe))
            {
                lblRiot.Text = paths.RiotClientExe;
                lblRiot.ForeColor = C_TEXT;
            }
            else
            {
                lblRiot.Text = "未找到 —— 请点“指定路径…”";
                lblRiot.ForeColor = C_ERR;
            }

            if (paths != null && !string.IsNullOrEmpty(paths.PbeDir))
            {
                lblPbe.Text = paths.PbeDir;
                lblPbe.ForeColor = C_TEXT;
            }
            else
            {
                lblPbe.Text = "未找到";
                lblPbe.ForeColor = C_ERR;
            }

            lblSource.Text = paths != null ? "来源：" + paths.Source : "";

            lvProcs.BeginUpdate();
            lvProcs.Items.Clear();
            foreach (ProcItem it in procs)
            {
                var lvi = new ListViewItem(it.Name);
                lvi.SubItems.Add(it.Pid.ToString());
                lvi.SubItems.Add(it.FilePath ?? "");
                if (it.Name.IndexOf("RiotClientServices", StringComparison.OrdinalIgnoreCase) >= 0)
                    lvi.ForeColor = C_WARN;
                lvProcs.Items.Add(lvi);
            }
            lvProcs.EndUpdate();

            if (procs.Count == 0)
            {
                lblEmpty.BringToFront();
                lblEmpty.Visible = true;
                SetStatus("客户端未运行", C_SUB);
            }
            else
            {
                lblEmpty.Visible = false;
                if (paths != null && paths.Valid)
                {
                    int svc = procs.Count(x => x.Name.Equals("RiotClientServices", StringComparison.OrdinalIgnoreCase));
                    if (svc > 1) SetStatus("检测到 " + svc + " 个实例并存", C_ERR);
                    else SetStatus("运行中 " + procs.Count + " 个进程", C_OK);
                }
                else SetStatus("运行中 " + procs.Count + " 个进程", C_WARN);
            }

            SetBusy(false);
        }

        // ---------------- 修复 ----------------
        void StartFix()
        {
            if (running) return;
            if (paths == null || !paths.Valid)
            {
                MessageBox.Show("还没定位到 Riot Client 或 PBE 目录。\n请点“指定路径…”选择 RiotClientServices.exe。",
                    "需要先定位路径", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var opt = new FixOptions
            {
                DeepNetworkFix = chkDeep.Checked,
                CleanCrashDumps = chkCrash.Checked,
                LaunchAfterFix = chkLaunch.Checked
            };

            running = true;
            SetBusy(true);
            pgb.Value = 0;
            SetStatus("修复中…", C_ACCENT);
            log.Step("================ 开始修复 ================");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                FixResult r = null;
                try
                {
                    engine = new FixEngine(log, opt);
                    engine.Paths = paths;
                    engine.Progress += (pct, text) =>
                    {
                        if (IsDisposed) return;
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (pct >= 0 && pct <= 100) pgb.Value = pct;
                                SetStatus(text, C_ACCENT);
                            }));
                        }
                        catch { }
                    };
                    r = engine.Run();
                }
                catch (Exception ex)
                {
                    log.Err("未捕获异常: " + ex);
                    r = new FixResult { Success = false, Message = "异常: " + ex.Message };
                }

                if (IsDisposed) return;
                try { BeginInvoke(new Action<FixResult>(FinishFix), r); } catch { }
            });
        }

        void FinishFix(FixResult r)
        {
            running = false;
            SetBusy(false);
            pgb.Value = r != null && r.Success ? 100 : pgb.Value;

            if (r != null && r.Success)
                SetStatus("修复完成", C_OK);
            else
                SetStatus("修复未完成", C_ERR);

            log.Step("================ 修复结束 ================");

            ThreadPool.QueueUserWorkItem(_ => DoScan());

            if (r != null)
            {
                MessageBox.Show(r.Message, r.Success ? "完成" : "未完成",
                    MessageBoxButtons.OK, r.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
        }

        // ---------------- 杂项 ----------------
        void BrowsePath()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 RiotClientServices.exe";
                dlg.Filter = "RiotClientServices.exe|RiotClientServices.exe|可执行文件|*.exe";
                if (!string.IsNullOrEmpty(paths != null ? paths.RiotClientDir : null))
                    dlg.InitialDirectory = paths.RiotClientDir;

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (paths == null) paths = new Paths();
                    paths.SetRiotClientExe(dlg.FileName);
                    paths.Source = "手动指定";

                    if (string.IsNullOrEmpty(paths.PbeDir) || !Directory.Exists(paths.PbeDir))
                    {
                        using (var fbd = new FolderBrowserDialog())
                        {
                            fbd.Description = "再选择 PBE 游戏目录（含 LeagueClient.exe 的那一层）";
                            if (fbd.ShowDialog(this) == DialogResult.OK)
                                paths.PbeDir = fbd.SelectedPath;
                        }
                    }
                    ApplyScan(paths, ProcessTools.Snapshot());
                    log.Info("已手动指定 Riot Client: " + paths.RiotClientExe);
                }
            }
        }

        void OpenLogFolder()
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PBEFixer", "logs");
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { log.Err("打开日志目录失败: " + ex.Message); }
        }

        void SetStatus(string text, Color color)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action(() => SetStatus(text, color))); } catch { } return; }
            lblStatus.Text = text;
            lblStatus.ForeColor = color;
        }

        void SetBusy(bool busy)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action<bool>(SetBusy), busy); } catch { } return; }
            btnFix.Enabled = !busy;
            btnScan.Enabled = !busy;
            btnBrowse.Enabled = !busy;
            btnFix.Text = busy ? "处理中…" : "一键修复更新卡死";
        }
    }
}