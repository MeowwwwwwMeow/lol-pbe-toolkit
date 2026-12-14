// PBE 下载器面板（仅 v3 编译）
// 现实说明：Riot 已不再单独发布 "PBE 独立安装包"，官方做法是装 Riot Client，
// 再用 --launch-patchline=pbe 让它拉取并持续更新 PBE 通道。
// 所以这里的"下载器"= 取官方安装器 -> 装到用户指定目录 -> 由官方客户端拉取/增量更新，
// 全程只走 Riot 官方域名，不镜像、不改包、不做第三方解包。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace PbeToolkit
{
    class DownloaderPanel : UserControl
    {
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_BORDER = Color.FromArgb(0x2A, 0x33, 0x40);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);
        static readonly Color C_ACCENT = Color.FromArgb(0x3B, 0x82, 0xF6);
        static readonly Color C_OK = Color.FromArgb(0x3D, 0xD6, 0x8C);
        static readonly Color C_WARN = Color.FromArgb(0xF5, 0xA6, 0x23);
        static readonly Color C_ERR = Color.FromArgb(0xF0, 0x5B, 0x5B);

        // 官方安装器候选地址。Riot 的 deploy 目录始终指向当前发布版，天然"保持最新"。
        static readonly string[] InstallerUrls = new string[]
        {
            "https://riotgamespatcher-a.akamaihd.net/releases/pbe/installer/deploy/League%20of%20Legends%20installer%20PBE.exe",
            "https://riotgamespatcher-a.akamaihd.net/releases/live/installer/deploy/League%20of%20Legends%20installer%20NA.exe",
            "https://lol.secure.dyn.riotcdn.net/channels/public/rccontent/league_of_legends.pbe/installer/League%20of%20Legends%20installer%20PBE.exe"
        };

        TextBox txtDir;
        TextBox txtArgs;
        Button btnBrowse, btnOpen, btnProbe, btnDownload, btnInstall, btnCheck, btnUpdate, btnCancel;
        ProgressBar pgb;
        Label lblProgress, lblVersion, lblSource;
        RichTextBox rtbLog;

        WebClient client;
        string resolvedUrl;
        bool downloading;

        public DownloaderPanel()
        {
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9f);
            DoubleBuffered = true;
            ClientSize = new Size(940, 730);

            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } // Tls12
            catch { }

            BuildUi();
            Append("下载器已就绪。全程只访问 Riot 官方域名，不镜像、不改包。", C_OK);
        }

        // ---------------------------------------------------------------- UI
        void BuildUi()
        {
            Label title = new Label();
            title.Text = "PBE 客户端下载 / 更新";
            title.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
            title.ForeColor = C_TEXT;
            title.AutoSize = true;
            title.Location = new Point(22, 18);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "选定目录 · 取官方安装器 · 由官方客户端拉取并增量更新";
            sub.ForeColor = C_SUB;
            sub.AutoSize = true;
            sub.Location = new Point(24, 54);
            Controls.Add(sub);

            // 1. 安装目录
            Panel c1 = Card(18, 84, 904, 104);
            Cap(c1, "安装目录", "Riot 限制：不能是盘符根目录，路径中不要带中文");
            txtDir = new TextBox();
            txtDir.Location = new Point(18, 58);
            txtDir.Size = new Size(600, 28);
            txtDir.ForeColor = C_TEXT;
            txtDir.BackColor = Color.FromArgb(0x0B, 0x0D, 0x12);
            txtDir.BorderStyle = BorderStyle.FixedSingle;
            txtDir.Text = DefaultDir();
            c1.Controls.Add(txtDir);

            btnBrowse = Btn("浏览…", 632, 56, 110, 30);
            btnBrowse.Click += (s, e) => PickDir();
            c1.Controls.Add(btnBrowse);

            btnOpen = Btn("打开目录", 752, 56, 132, 30);
            btnOpen.Click += (s, e) => OpenDir(txtDir.Text);
            c1.Controls.Add(btnOpen);

            // 2. 下载源
            Panel c2 = Card(18, 196, 904, 164);
            Cap(c2, "官方源与安装器", "deploy 目录始终指向当前发布版，所以每次下载都是最新的");

            lblSource = new Label();
            lblSource.Text = "源：" + HostOf(InstallerUrls[0]);
            lblSource.ForeColor = C_SUB;
            lblSource.AutoSize = true;
            lblSource.Location = new Point(18, 58);
            c2.Controls.Add(lblSource);

            btnProbe = Btn("检测源", 18, 86, 110, 30);
            btnProbe.Click += (s, e) => ProbeAsync();
            c2.Controls.Add(btnProbe);

            btnDownload = Btn("下载安装器", 138, 86, 132, 30);
            btnDownload.Click += (s, e) => StartDownload();
            c2.Controls.Add(btnDownload);

            btnCancel = Btn("取消", 280, 86, 88, 30);
            btnCancel.Enabled = false;
            btnCancel.Click += (s, e) => CancelDownload();
            c2.Controls.Add(btnCancel);

            pgb = new ProgressBar();
            pgb.Location = new Point(380, 90);
            pgb.Size = new Size(320, 22);
            pgb.Minimum = 0;
            pgb.Maximum = 100;
            c2.Controls.Add(pgb);

            lblProgress = new Label();
            lblProgress.Text = "未开始";
            lblProgress.ForeColor = C_SUB;
            lblProgress.AutoSize = true;
            lblProgress.Location = new Point(712, 92);
            c2.Controls.Add(lblProgress);

            Label lblArgs = new Label();
            lblArgs.Text = "安装参数";
            lblArgs.ForeColor = C_SUB;
            lblArgs.AutoSize = true;
            lblArgs.Location = new Point(18, 124);
            c2.Controls.Add(lblArgs);

            txtArgs = new TextBox();
            txtArgs.Location = new Point(86, 121);
            txtArgs.Size = new Size(500, 28);
            txtArgs.ForeColor = C_TEXT;
            txtArgs.BackColor = Color.FromArgb(0x0B, 0x0D, 0x12);
            txtArgs.BorderStyle = BorderStyle.FixedSingle;
            c2.Controls.Add(txtArgs);

            btnInstall = Btn("开始安装", 596, 119, 120, 30);
            btnInstall.Click += (s, e) => StartInstall();
            c2.Controls.Add(btnInstall);

            // 3. 已安装 / 更新
            Panel c3 = Card(18, 368, 904, 124);
            Cap(c3, "本地状态与更新", "官方客户端自己会增量更新，这里只负责把它拉起来");

            lblVersion = new Label();
            lblVersion.Text = "尚未检测";
            lblVersion.ForeColor = C_SUB;
            lblVersion.AutoSize = true;
            lblVersion.Location = new Point(18, 58);
            c3.Controls.Add(lblVersion);

            btnCheck = Btn("检测本地", 18, 86, 120, 30);
            btnCheck.Click += (s, e) => CheckLocal();
            c3.Controls.Add(btnCheck);

            btnUpdate = Btn("启动并更新到最新", 148, 86, 168, 30);
            btnUpdate.Click += (s, e) => LaunchUpdate();
            c3.Controls.Add(btnUpdate);

            // 4. 日志
            Panel c4 = Card(18, 500, 904, 216);
            Cap(c4, "日志", null);

            rtbLog = new RichTextBox();
            rtbLog.Location = new Point(14, 42);
            rtbLog.Size = new Size(874, 162);
            rtbLog.BackColor = Color.FromArgb(0x0B, 0x0D, 0x12);
            rtbLog.ForeColor = C_TEXT;
            rtbLog.BorderStyle = BorderStyle.None;
            rtbLog.ReadOnly = true;
            rtbLog.Font = new Font("Consolas", 9f);
            rtbLog.DetectUrls = false;
            c4.Controls.Add(rtbLog);

            UpdateArgs();
        }

        Panel Card(int x, int y, int w, int h)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            p.BackColor = C_CARD;
            p.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C_BORDER))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            Controls.Add(p);
            return p;
        }

        void Cap(Panel card, string title, string hint)
        {
            Label l = new Label();
            l.Text = title;
            l.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            l.ForeColor = C_TEXT;
            l.AutoSize = true;
            l.Location = new Point(18, 14);
            card.Controls.Add(l);

            if (hint != null)
            {
                Label h = new Label();
                h.Text = hint;
                h.ForeColor = C_SUB;
                h.Font = new Font("Microsoft YaHei UI", 8.5f);
                h.AutoSize = true;
                h.Location = new Point(20, 38);
                card.Controls.Add(h);
            }
        }

        Button Btn(string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = C_BORDER;
            b.BackColor = C_ACCENT;
            b.ForeColor = Color.White;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        static string HostOf(string url)
        {
            try { return new Uri(url).Host; }
            catch { return url; }
        }

        static string DefaultDir()
        {
            string[] roots = new string[] { "D:\\", "E:\\", "C:\\" };
            foreach (string r in roots)
            {
                try
                {
                    if (Directory.Exists(r) && new DriveInfo(r).IsReady)
                        return Path.Combine(r, "Riot Games");
                }
                catch { }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Riot Games");
        }

        // ---------------------------------------------------------------- 目录
        void PickDir()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 Riot 客户端的安装父目录（例如 D:\\Riot Games）";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(txtDir.Text)) dlg.SelectedPath = txtDir.Text;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string dir = dlg.SelectedPath;
                string why = ValidateDir(dir);
                if (why != null)
                {
                    MessageBox.Show(this, why, "目录不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                txtDir.Text = dir;
                UpdateArgs();
                Append("安装目录：" + dir, C_OK);
            }
        }

        static string ValidateDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "目录不能为空。";
            if (Regex.IsMatch(dir, "[\\u4e00-\\u9fa5]")) return "路径含中文。Riot 的安装器不接受非 ASCII 路径。";
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (Regex.IsMatch(full, "^[A-Za-z]:$")) return "不能直接装在盘符根目录，请新建一个子目录（例如 D:\\Riot Games）。";
            }
            catch { return "路径格式不合法。"; }
            return null;
        }

        void UpdateArgs()
        {
            txtArgs.Text = "--installdir=\"" + txtDir.Text.TrimEnd('\\') + "\" --skip-to-install --disable-auto-launch";
        }

        void OpenDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) { Append("目录不存在。", C_WARN); return; }
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        // ---------------------------------------------------------------- 探测
        void ProbeAsync()
        {
            Append("开始探测官方源（" + InstallerUrls.Length + " 个候选）…", C_SUB);
            BackgroundWorker w = new BackgroundWorker();
            w.DoWork += (s, e) =>
            {
                List<string> ok = new List<string>();
                foreach (string u in InstallerUrls)
                {
                    string cand = u;
                    bool alive = Probe(cand);
                    if (alive) ok.Add(cand);
                    if (alive) BeginInvoke((Action)(() => Append("可用：" + HostOf(cand), C_OK)));
                    else BeginInvoke((Action)(() => Append("不可用：" + HostOf(cand), C_WARN)));
                }
                e.Result = ok;
            };
            w.RunWorkerCompleted += (s, e) =>
            {
                List<string> ok = e.Result as List<string>;
                if (ok != null && ok.Count > 0)
                {
                    resolvedUrl = ok[0];
                    lblSource.Text = "源：" + HostOf(resolvedUrl) + "（已确认可用）";
                    lblSource.ForeColor = C_OK;
                    Append("将使用：" + resolvedUrl, C_OK);
                }
                else
                {
                    resolvedUrl = null;
                    lblSource.Text = "源：全部候选不可达";
                    lblSource.ForeColor = C_ERR;
                    Append("所有候选都不可达。可能是网络、防火墙或代理拦了 Riot 的 CDN，先关掉代理再试。", C_ERR);
                }
            };
            w.RunWorkerAsync();
        }

        static bool Probe(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "Mozilla/5.0";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.AddRange(0, 1023);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    return code == 200 || code == 206;
                }
            }
            catch
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- 下载
        void StartDownload()
        {
            if (downloading) return;
            string dir = txtDir.Text.Trim();
            string why = ValidateDir(dir);
            if (why != null) { MessageBox.Show(this, why, "目录不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            string target = Path.Combine(dir, "_installer", "pbe-installer.exe");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
            }
            catch (Exception ex)
            {
                Append("无法创建目录：" + ex.Message, C_ERR);
                return;
            }

            string url = resolvedUrl != null ? resolvedUrl : InstallerUrls[0];
            Append("下载：" + url, C_SUB);
            Append("保存到：" + target, C_SUB);

            downloading = true;
            btnDownload.Enabled = false;
            btnCancel.Enabled = true;
            pgb.Value = 0;
            lblProgress.Text = "连接中…";

            client = new WebClient();
            client.Headers.Add("User-Agent", "Mozilla/5.0");
            client.DownloadProgressChanged += (s, e) =>
            {
                pgb.Value = Math.Min(100, e.ProgressPercentage);
                lblProgress.Text = string.Format("{0:0.0} / {1:0.0} MB", e.BytesReceived / 1048576.0, e.TotalBytesToReceive / 1048576.0);
            };
            client.DownloadFileCompleted += (s, e) =>
            {
                downloading = false;
                btnDownload.Enabled = true;
                btnCancel.Enabled = false;

                if (e.Cancelled)
                {
                    Append("下载已取消。", C_WARN);
                    lblProgress.Text = "已取消";
                    return;
                }
                if (e.Error != null)
                {
                    Append("下载失败：" + e.Error.Message, C_ERR);
                    lblProgress.Text = "失败";
                    return;
                }

                pgb.Value = 100;
                lblProgress.Text = "完成";
                Append("安装器已就绪：" + target, C_OK);
                Append("点「开始安装」把客户端装进上面那个目录。", C_SUB);
            };
            client.DownloadFileAsync(new Uri(url), target);
        }

        void CancelDownload()
        {
            if (client != null && downloading)
            {
                try { client.CancelAsync(); }
                catch { }
            }
        }

        // ---------------------------------------------------------------- 安装
        void StartInstall()
        {
            string dir = txtDir.Text.Trim();
            string why = ValidateDir(dir);
            if (why != null) { MessageBox.Show(this, why, "目录不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            string installer = Path.Combine(dir, "_installer", "pbe-installer.exe");
            if (!File.Exists(installer))
            {
                MessageBox.Show(this, "还没下载安装器。先点「下载安装器」。", "缺少文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Append("启动安装器：" + installer, C_SUB);
            Append("参数：" + txtArgs.Text, C_SUB);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(installer, txtArgs.Text);
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(installer);
                Process.Start(psi);
                Append("安装器已启动。装完后回来点「检测本地」。", C_OK);
            }
            catch (Exception ex)
            {
                Append("启动失败：" + ex.Message, C_ERR);
            }
        }

        // ---------------------------------------------------------------- 本地状态
        string RiotRoot()
        {
            return txtDir.Text.Trim();
        }

        void CheckLocal()
        {
            string root = RiotRoot();
            string services = Path.Combine(root, "Riot Client", "RiotClientServices.exe");
            string pbeMeta = Path.Combine(root, "League of Legends (PBE)", "PBE", "Metadata");

            if (!File.Exists(services))
            {
                lblVersion.Text = "未检测到 Riot Client（" + services + "）";
                lblVersion.ForeColor = C_WARN;
                Append("没找到 RiotClientServices.exe，看起来还没装。", C_WARN);
                return;
            }

            string version = ReadPbeVersion(Path.Combine(root, "League of Legends (PBE)"));
            string text = "Riot Client：已安装";
            if (version != null) text += "　|　PBE 版本：" + version;
            else if (Directory.Exists(Path.Combine(root, "League of Legends (PBE)"))) text += "　|　PBE 目录存在，版本未解析";
            else text += "　|　PBE 尚未下载（首次启动客户端后会拉取）";

            lblVersion.Text = text;
            lblVersion.ForeColor = C_OK;
            Append(text, C_OK);
            if (Directory.Exists(pbeMeta)) Append("PBE 元数据目录：" + pbeMeta, C_SUB);
        }

        static string ReadPbeVersion(string pbeRoot)
        {
            try
            {
                if (!Directory.Exists(pbeRoot)) return null;

                // Riot 把版本写在 product_settings.yaml 里，形如 version: 15.1.512.1234
                string[] files = Directory.GetFiles(pbeRoot, "*.product_settings.yaml", SearchOption.AllDirectories);
                foreach (string f in files)
                {
                    string txt = File.ReadAllText(f);
                    Match m = Regex.Match(txt, @"version:\s*([0-9][0-9A-Za-z\.\-]+)");
                    if (m.Success) return m.Groups[1].Value;
                }

                // 退一步：解析 Riot Client 的安装记录
                string installs = Path.Combine(pbeRoot, "..", "Riot Client", "RiotClientInstalls.json");
                if (File.Exists(installs))
                {
                    string txt = File.ReadAllText(installs);
                    Match m = Regex.Match(txt, "\"([0-9]+\\.[0-9]+\\.[0-9]+\\.[0-9]+)\"");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return null;
        }

        void LaunchUpdate()
        {
            string root = RiotRoot();
            string services = Path.Combine(root, "Riot Client", "RiotClientServices.exe");
            if (!File.Exists(services))
            {
                MessageBox.Show(this, "这个目录里没有 RiotClientServices.exe。先装好，或者把目录改成 Riot Client 的安装目录。",
                    "未安装", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(services,
                    "--launch-product=league_of_legends --launch-patchline=pbe");
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(services);
                Process.Start(psi);
                Append("已拉起官方客户端（patchline=pbe），它会自行拉取并增量更新到最新。", C_OK);
            }
            catch (Exception ex)
            {
                Append("启动失败：" + ex.Message, C_ERR);
            }
        }

        // ---------------------------------------------------------------- 日志
        void Append(string text, Color color)
        {
            if (rtbLog.InvokeRequired)
            {
                rtbLog.BeginInvoke((Action)(() => Append(text, color)));
                return;
            }
            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionColor = Color.FromArgb(0x6B, 0x72, 0x80);
            rtbLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  ");
            rtbLog.SelectionColor = color;
            rtbLog.AppendText(text + Environment.NewLine);
            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.ScrollToCaret();
        }
    }
}
