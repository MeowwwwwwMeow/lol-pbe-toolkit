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

        static bool DetectFromRegistry(Paths p, Logger log)
        {
            try
            {
                string[] keys =
                {
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Riot Games, Inc.\League of Legends (PBE)",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Riot Games, Inc.\League of Legends (PBE)",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Riot Games, Inc.\League of Legends"
                };
                foreach (string k in keys)
                {
                    object v = Microsoft.Win32.Registry.GetValue(k, "InstallLocation", null);
                    if (v is string)
                    {
                        string dir = Norm((string)v);
                        if (IsPbeDir(dir)) { p.PbeDir = dir; p.Traces.Add("reg: " + k); }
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
    class CardPanel : Panel
    {
        public Color BorderColor = Color.FromArgb(46, 46, 58);
        public Color FillColor = Color.FromArgb(31, 31, 40);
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
        static readonly Color C_BG = Color.FromArgb(22, 22, 28);
        static readonly Color C_CARD = Color.FromArgb(31, 31, 40);
        static readonly Color C_BORDER = Color.FromArgb(46, 46, 58);
        static readonly Color C_TEXT = Color.FromArgb(232, 232, 240);
        static readonly Color C_SUB = Color.FromArgb(139, 139, 156);
        static readonly Color C_ACCENT = Color.FromArgb(76, 141, 255);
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
        RichTextBox rtbLog;
        ProgressBar pgb;
        Button btnScan, btnFix, btnBrowse, btnLog;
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
            ClientSize = new Size(940, 730);
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            // 标题
            var lblTitle = new Label
            {
                Text = "PBE 卡更新修复",
                Font = new Font("Microsoft YaHei UI", 19F, FontStyle.Bold),
                ForeColor = C_TEXT,
                Location = new Point(28, 20),
                AutoSize = true
            };
            Controls.Add(lblTitle);

            var lblSub = new Label
            {
                Text = "独立单文件版 · 强制清空旧实例 · 清理 lockfile · 等待客户端真正就绪",
                Font = new Font("Microsoft YaHei UI", 9F),
                ForeColor = C_SUB,
                Location = new Point(30, 58),
                AutoSize = true
            };
            Controls.Add(lblSub);

            // 状态徽标
            lblStatus = new Label
            {
                Text = "准备中",
                Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
                ForeColor = C_SUB,
                Location = new Point(742, 28),
                Size = new Size(170, 24),
                TextAlign = ContentAlignment.MiddleRight
            };
            Controls.Add(lblStatus);

            // 路径卡片
            var cardPath = new CardPanel { Location = new Point(28, 92), Size = new Size(884, 96) };
            Controls.Add(cardPath);

            cardPath.Controls.Add(MakeCaption("Riot Client", 18, 14));
            lblRiot = MakeValue("检测中…", 18, 34, 700);
            cardPath.Controls.Add(lblRiot);

            cardPath.Controls.Add(MakeCaption("PBE 游戏目录", 18, 58));
            lblPbe = MakeValue("检测中…", 18, 76, 700);
            cardPath.Controls.Add(lblPbe);

            lblSource = new Label
            {
                Text = "",
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 8F),
                Location = new Point(736, 14),
                Size = new Size(130, 20),
                TextAlign = ContentAlignment.MiddleRight
            };
            cardPath.Controls.Add(lblSource);

            // 进程卡片
            var cardProc = new CardPanel { Location = new Point(28, 200), Size = new Size(884, 168) };
            Controls.Add(cardProc);

            var lblProcCap = MakeCaption("当前客户端进程", 18, 12);
            cardProc.Controls.Add(lblProcCap);

            lvProcs = new ListView
            {
                Location = new Point(18, 38),
                Size = new Size(848, 116),
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(24, 24, 31),
                ForeColor = C_TEXT,
                Font = new Font("Consolas", 9F),
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            lvProcs.Columns.Add("进程", 210);
            lvProcs.Columns.Add("PID", 80);
            lvProcs.Columns.Add("路径", 550);
            lvProcs.OwnerDraw = true;
            lvProcs.DrawColumnHeader += LvDrawHeader;
            lvProcs.DrawItem += (s, e) => { };
            lvProcs.DrawSubItem += LvDrawSubItem;
            cardProc.Controls.Add(lvProcs);

            // 按钮区
            btnScan = MakeButton("重新检测", 28, 384, 116, false);
            btnScan.Click += (s, e) => ThreadPool.QueueUserWorkItem(_ => DoScan());

            btnFix = MakeButton("一键修复", 156, 384, 148, true);
            btnFix.Click += (s, e) => StartFix();

            btnBrowse = MakeButton("指定路径…", 316, 384, 116, false);
            btnBrowse.Click += (s, e) => BrowsePath();

            btnLog = MakeButton("打开日志", 444, 384, 108, false);
            btnLog.Click += (s, e) => OpenLogFolder();

            Controls.Add(btnScan); Controls.Add(btnFix);
            Controls.Add(btnBrowse); Controls.Add(btnLog);

            // 选项
            chkLaunch = MakeCheck("修复后自动启动客户端", 588, 386, true);
            chkCrash = MakeCheck("清理崩溃残留", 588, 408, false);
            chkDeep = MakeCheck("深度重置网络栈", 748, 408, false);
            Controls.Add(chkLaunch); Controls.Add(chkCrash); Controls.Add(chkDeep);

            // 进度
            pgb = new ProgressBar
            {
                Location = new Point(28, 448),
                Size = new Size(884, 6),
                Style = ProgressBarStyle.Continuous,
                Value = 0
            };
            Controls.Add(pgb);

            // 日志卡片
            var cardLog = new CardPanel { Location = new Point(28, 468), Size = new Size(884, 238) };
            Controls.Add(cardLog);

            cardLog.Controls.Add(MakeCaption("执行日志", 18, 10));

            rtbLog = new RichTextBox
            {
                Location = new Point(16, 34),
                Size = new Size(852, 192),
                BackColor = Color.FromArgb(18, 18, 24),
                ForeColor = Color.FromArgb(200, 200, 214),
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F),
                ReadOnly = true,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false
            };
            cardLog.Controls.Add(rtbLog);

            AppendLog(DateTime.Now, LogLevel.Info, "就绪。点击“一键修复”开始。日志目录: " + (log.LogFile ?? "不可用"));
        }

        // 深色表头 / 行绘制
        void LvDrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Color.FromArgb(38, 38, 48)))
                e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(C_BORDER))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            var f = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, f, r,
                Color.FromArgb(168, 168, 184),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            f.Dispose();
        }

        void LvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            Color bg = (e.ItemIndex % 2 == 0) ? Color.FromArgb(24, 24, 31) : Color.FromArgb(28, 28, 36);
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

        Label MakeCaption(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 8F),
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
                Font = new Font("Consolas", 9.5F),
                Location = new Point(x, y),
                Size = new Size(w, 20),
                AutoEllipsis = true
            };
        }

        Button MakeButton(string text, int x, int y, int w, bool primary)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9.5F, primary ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = primary ? Color.White : C_TEXT,
                BackColor = primary ? C_ACCENT : Color.FromArgb(38, 38, 48),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = C_BORDER;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(94, 155, 255) : Color.FromArgb(48, 48, 60);
            return b;
        }

        CheckBox MakeCheck(string text, int x, int y, bool chk)
        {
            return new CheckBox
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Checked = chk
            };
        }

        // ---------------- 日志 ----------------
        void AppendLog(DateTime t, LogLevel lv, string msg)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<DateTime, LogLevel, string>(AppendLog), t, lv, msg); } catch { }
                return;
            }

            Color c = Color.FromArgb(200, 200, 214);
            string tag = "·";
            switch (lv)
            {
                case LogLevel.Ok: c = C_OK; tag = "√"; break;
                case LogLevel.Warn: c = C_WARN; tag = "!"; break;
                case LogLevel.Err: c = C_ERR; tag = "×"; break;
                case LogLevel.Step: c = C_ACCENT; tag = ">"; break;
                default: c = Color.FromArgb(190, 190, 205); tag = "·"; break;
            }

            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionLength = 0;
            rtbLog.SelectionColor = Color.FromArgb(110, 110, 126);
            rtbLog.AppendText(t.ToString("HH:mm:ss") + " ");
            rtbLog.SelectionColor = c;
            rtbLog.AppendText(tag + " " + msg + "\r\n");
            rtbLog.SelectionColor = rtbLog.ForeColor;
            rtbLog.ScrollToCaret();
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

            lblSource.Text = paths != null ? paths.Source : "";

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
                SetStatus("客户端未运行", C_SUB);
            else if (paths != null && paths.Valid)
            {
                int svc = procs.Count(x => x.Name.Equals("RiotClientServices", StringComparison.OrdinalIgnoreCase));
                if (svc > 1) SetStatus("检测到 " + svc + " 个实例并存", C_ERR);
                else SetStatus("运行中 " + procs.Count + " 个进程", C_OK);
            }
            else SetStatus("运行中 " + procs.Count + " 个进程", C_WARN);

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
            btnFix.Text = busy ? "处理中…" : "一键修复";
        }
    }
}
