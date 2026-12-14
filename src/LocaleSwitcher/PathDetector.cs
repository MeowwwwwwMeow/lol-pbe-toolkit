// PBE / Riot Client 安装位置自动探测
// 安装位置不固定（可能在任何盘、任何目录），按可靠性从高到低级联探测：
//   1. 用户手动指定的记录（LocalAppData 下的小 ini）
//   2. ProgramData\Riot Games\Metadata 里的 product_install_full_path
//   3. 注册表（Riot Client 安装项 / 卸载项 DisplayIcon）
//   4. 正在运行的 LeagueClientUx / LeagueClient / Riot Client 进程路径
//   5. 各固定磁盘的常见安装目录枚举
// 全部失败时由界面提供手动选择。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PbeLocaleTool
{
    class PathDetector
    {
        public string PbeRoot { get; private set; }
        public string RiotClientRoot { get; private set; }
        public string PbeProductFile { get; private set; }
        public string LiveProductFile { get; private set; }
        public string RcConfig { get; private set; }
        public string PbeSource { get; private set; }
        public string RcSource { get; private set; }
        public List<string> Trace { get; private set; }

        public string LcuFile
        {
            get { return PbeRoot == null ? null : Path.Combine(PbeRoot, @"Config\LeagueClientSettings.yaml"); }
        }

        public static string MetaDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    @"Riot Games\Metadata");
            }
        }

        public static string OverrideFile
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Riot Games\PBE语言切换器\path.ini");
            }
        }

        public PathDetector()
        {
            Trace = new List<string>();
            PbeSource = "未检测";
            RcSource = "未检测";
            PbeProductFile = Path.Combine(MetaDir, @"league_of_legends.pbe\league_of_legends.pbe.product_settings.yaml");
            LiveProductFile = Path.Combine(MetaDir, @"league_of_legends.live\league_of_legends.live.product_settings.yaml");
            RcConfig = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Riot Games\Riot Client\Config\RiotClientSettings.yaml");
        }

        // ---------- 主流程 ----------
        public void Detect()
        {
            Trace.Clear();
            PbeRoot = null;
            RiotClientRoot = null;
            PbeSource = "未检测";
            RcSource = "未检测";

            ScanMetadata();

            // 1. 手动指定优先
            string ov = LoadOverride();
            if (!string.IsNullOrEmpty(ov))
            {
                Trace.Add("手动指定记录：" + ov + (Directory.Exists(ov) ? "" : "（目录已不存在）"));
                if (IsPbeDir(ov)) { PbeRoot = ov; PbeSource = "手动指定"; }
            }

            // 2. 元数据
            if (PbeRoot == null && File.Exists(PbeProductFile))
            {
                string p = ReadInstallPath(PbeProductFile);
                Trace.Add("元数据 " + Path.GetFileName(PbeProductFile) + " → " + (p ?? "无 product_install_full_path"));
                if (IsPbeDir(p)) { PbeRoot = p; PbeSource = "元数据"; }
            }

            // 3. 注册表
            if (PbeRoot == null)
            {
                string rc = FromRegistry();
                if (rc != null)
                {
                    RiotClientRoot = rc;
                    RcSource = "注册表";
                    Trace.Add("注册表 → Riot Client: " + rc);
                }
                string sib = FindPbeBeside(rc);
                if (sib != null) { PbeRoot = sib; PbeSource = "注册表"; }
            }

            // 4. 运行中进程
            if (PbeRoot == null)
            {
                string fromProc = FromProcesses();
                if (fromProc != null) { PbeRoot = fromProc; PbeSource = "运行中进程"; Trace.Add("进程路径 → " + fromProc); }
                else Trace.Add("进程探测：未命中");
            }

            // 5. 常见目录枚举
            if (PbeRoot == null)
            {
                string c = FromCommonDirs();
                if (c != null) { PbeRoot = c; PbeSource = "常见目录扫描"; Trace.Add("常见目录 → " + c); }
                else Trace.Add("常见目录扫描：未命中");
            }

            // 补齐 Riot Client 目录
            if (RiotClientRoot == null && PbeRoot != null)
            {
                var par = Directory.GetParent(PbeRoot);
                if (par != null)
                {
                    string rc = Path.Combine(par.FullName, "Riot Client");
                    if (Directory.Exists(rc)) { RiotClientRoot = rc; RcSource = "PBE 同级目录"; }
                }
            }

            Trace.Add("PBE 目录：" + (PbeRoot ?? "未找到") + "  来源：" + PbeSource);
            Trace.Add("Riot Client 目录：" + (RiotClientRoot ?? "未找到") + "  来源：" + RcSource);
        }

        // ---------- 元数据目录扫描 ----------
        void ScanMetadata()
        {
            if (!Directory.Exists(MetaDir)) { Trace.Add("元数据目录不存在：" + MetaDir); return; }
            try
            {
                foreach (var dir in Directory.GetDirectories(MetaDir))
                {
                    string[] ymls;
                    try { ymls = Directory.GetFiles(dir, "*.product_settings.yaml"); }
                    catch { continue; }
                    foreach (var y in ymls)
                    {
                        string name = Path.GetFileName(y).ToLowerInvariant();
                        if (name.Contains("league_of_legends"))
                        {
                            if (name.Contains(".pbe.")) PbeProductFile = y;
                            else if (name.Contains(".live.")) LiveProductFile = y;
                        }
                    }
                }
            }
            catch (Exception ex) { Trace.Add("扫描元数据失败：" + ex.Message); }
        }

        static string ReadInstallPath(string yaml)
        {
            try
            {
                string s = File.ReadAllText(yaml);
                var m = Regex.Match(s, @"product_install_full_path\s*:\s*""?([^""\r\n]+)""?");
                if (m.Success) return m.Groups[1].Value.Trim().Trim('"').Replace('/', '\\');
            }
            catch { }
            return null;
        }

        // ---------- 判定 ----------
        public static bool IsPbeDir(string d)
        {
            if (string.IsNullOrEmpty(d)) return false;
            try
            {
                if (!Directory.Exists(d)) return false;
                return File.Exists(Path.Combine(d, "LeagueClient.exe"))
                    || File.Exists(Path.Combine(d, "LeagueClientUx.exe"))
                    || File.Exists(Path.Combine(d, @"Config\LeagueClientSettings.yaml"));
            }
            catch { return false; }
        }

        // 自动扫描时必须能证明这是 PBE：目录名带 PBE，或配置里写着 pbe。
        // 只看 LeagueClient.exe 存在会把正式服目录当成 PBE，进而把正式服的语言改掉。
        public static bool IsPbeDirStrict(string d)
        {
            if (!IsPbeDir(d)) return false;
            try
            {
                string name = Path.GetFileName(d.TrimEnd('\\', '/'));
                if (!string.IsNullOrEmpty(name) && name.IndexOf("PBE", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            catch { }
            try
            {
                string cfg = Path.Combine(d, @"Config\LeagueClientSettings.yaml");
                if (File.Exists(cfg) && File.ReadAllText(cfg).IndexOf("pbe", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            catch { }
            return false;
        }

        static string FindPbeBeside(string riotClientDir)
        {
            if (string.IsNullOrEmpty(riotClientDir)) return null;
            try
            {
                string parent = Directory.GetParent(riotClientDir) != null
                    ? Directory.GetParent(riotClientDir).FullName
                    : riotClientDir;
                // 同级目录里找名字带 PBE 的
                foreach (var d in Directory.GetDirectories(parent))
                {
                    if (Path.GetFileName(d).IndexOf("PBE", StringComparison.OrdinalIgnoreCase) >= 0 && IsPbeDirStrict(d))
                        return d;
                }
                // 再往上找一层
                var up = Directory.GetParent(parent);
                if (up != null)
                {
                    foreach (var d in Directory.GetDirectories(up.FullName))
                    {
                        if (Path.GetFileName(d).IndexOf("PBE", StringComparison.OrdinalIgnoreCase) >= 0 && IsPbeDirStrict(d))
                            return d;
                        foreach (var dd in Directory.GetDirectories(d))
                            if (Path.GetFileName(dd).IndexOf("PBE", StringComparison.OrdinalIgnoreCase) >= 0 && IsPbeDirStrict(dd))
                                return dd;
                    }
                }
            }
            catch { }
            return null;
        }

        // ---------- 注册表 ----------
        static bool IsRiotClientDir(string d)
        {
            if (string.IsNullOrEmpty(d)) return false;
            try
            {
                if (!Directory.Exists(d)) return false;
                return File.Exists(Path.Combine(d, "Riot Client.exe"))
                    || File.Exists(Path.Combine(d, "RiotClientServices.exe"));
            }
            catch { return false; }
        }

        static string FromRegistry()
        {
            string[] keys = {
                @"HKEY_CURRENT_USER\Software\Riot Games\Riot Client",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Riot Games\Riot Client",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Riot Games\Riot Client",
                @"HKEY_CURRENT_USER\Software\Riot Games\Riot Client\Install",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Riot Games\Riot Client\Install"
            };
            string[] vals = { "InstallLocation", "InstallLocationDefault", "InstallDir", "InstallPath", "Path" };
            foreach (var k in keys)
            {
                foreach (var v in vals)
                {
                    try
                    {
                        object o = Registry.GetValue(k, v, null);
                        string s = o as string;
                        if (!string.IsNullOrEmpty(s))
                        {
                            s = s.Trim().Trim('"').Replace('/', '\\');
                            if (IsRiotClientDir(s)) return s;
                        }
                    }
                    catch { }
                }
            }

            // 卸载项：DisplayIcon 通常是 "...\Riot Client\Riot Client.exe"
            string[] uninstallRoots = {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (var rootPath in uninstallRoots)
            {
                try
                {
                    using (var root = Registry.LocalMachine.OpenSubKey(rootPath))
                    {
                        if (root == null) continue;
                        foreach (var sub in root.GetSubKeyNames())
                        {
                            using (var sk = root.OpenSubKey(sub))
                            {
                                if (sk == null) continue;
                                string dn = sk.GetValue("DisplayName") as string;
                                if (string.IsNullOrEmpty(dn)) continue;
                                if (dn.IndexOf("Riot", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                // Riot Vanguard 是反作弊组件，不是游戏客户端，必须排除
                                if (dn.IndexOf("Vanguard", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                                string loc = sk.GetValue("InstallLocation") as string;
                                if (!string.IsNullOrEmpty(loc))
                                {
                                    loc = loc.Trim().Trim('"').Replace('/', '\\');
                                    if (IsRiotClientDir(loc)) return loc;
                                }
                                string icon = sk.GetValue("DisplayIcon") as string;
                                if (!string.IsNullOrEmpty(icon))
                                {
                                    icon = icon.Trim().Trim('"').Replace('/', '\\');
                                    int comma = icon.LastIndexOf(',');
                                    if (comma > 0) icon = icon.Substring(0, comma);
                                    string dir = null;
                                    try { dir = Path.GetDirectoryName(icon); } catch { }
                                    if (IsRiotClientDir(dir)) return dir;
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        // ---------- 运行中进程 ----------
        static string FromProcesses()
        {
            foreach (var name in new[] { "LeagueClientUx", "LeagueClient" })
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        try
                        {
                            string exe = p.MainModule.FileName;
                            string d = Path.GetDirectoryName(exe);
                            if (IsPbeDirStrict(d)) { p.Dispose(); return d; }
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }

            try
            {
                foreach (var p in Process.GetProcessesByName("Riot Client"))
                {
                    try
                    {
                        string exe = p.MainModule.FileName;
                        string d = Path.GetDirectoryName(exe);
                        string s = FindPbeBeside(d);
                        if (s != null) { p.Dispose(); return s; }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return null;
        }

        // ---------- 常见目录 ----------
        static string FromCommonDirs()
        {
            var roots = new List<string>();
            try
            {
                foreach (var dr in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (dr.DriveType != DriveType.Fixed || !dr.IsReady) continue;
                        string r = dr.RootDirectory.FullName;
                        roots.Add(Path.Combine(r, "Riot Games"));
                        roots.Add(Path.Combine(r, "Games"));
                        roots.Add(Path.Combine(r, "Game"));
                        roots.Add(Path.Combine(r, "Program Files", "Riot Games"));
                        roots.Add(Path.Combine(r, "Program Files (x86)", "Riot Games"));
                        roots.Add(Path.Combine(r, "Program Files", "League of Legends"));
                        roots.Add(Path.Combine(r, "Program Files (x86)", "League of Legends"));
                    }
                    catch { }
                }
            }
            catch { }

            // 自动扫描有预算：目录极多（整盘塞满游戏）时不至于把界面卡住
            int budget = 700;
            foreach (var rt in roots)
            {
                try { if (!Directory.Exists(rt)) continue; } catch { continue; }
                try
                {
                    foreach (var d in Directory.GetDirectories(rt))
                    {
                        if (--budget < 0) return null;
                        if (IsPbeDirStrict(d)) return d;
                    }
                }
                catch { }
                try
                {
                    foreach (var d in Directory.GetDirectories(rt))
                    {
                        string[] subs;
                        try { subs = Directory.GetDirectories(d); } catch { continue; }
                        foreach (var dd in subs)
                        {
                            if (--budget < 0) return null;
                            if (IsPbeDirStrict(dd)) return dd;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        // ---------- 手动指定持久化 ----------
        public static void SaveOverride(string dir)
        {
            try
            {
                string f = OverrideFile;
                string d = Path.GetDirectoryName(f);
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                File.WriteAllText(f, "pbe=" + dir, new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        public static void ClearOverride()
        {
            try { if (File.Exists(OverrideFile)) File.Delete(OverrideFile); } catch { }
        }

        public static string LoadOverride()
        {
            try
            {
                string f = OverrideFile;
                if (!File.Exists(f)) return null;
                string s = File.ReadAllText(f);
                var m = Regex.Match(s, @"pbe\s*=\s*(.+)");
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            catch { }
            return null;
        }
    }
}