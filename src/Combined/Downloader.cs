// PBE 工具箱 —— 下载 / 更新面板（单页布局的第三行）
// 只从 Riot 官方域名取安装器；装完的增量补丁交给官方客户端自己拉。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace PbeToolkit
{
    // 圆角输入框：外框自绘，内嵌无边框 TextBox
    class RoundBox : Control
    {
        public TextBox Box;

        public RoundBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(0x0E, 0x11, 0x16);
            Box = new TextBox();
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Color.FromArgb(0x14, 0x1A, 0x22);
            Box.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xF0);
            Box.Font = new Font("Microsoft YaHei UI", 9f);
            Controls.Add(Box);
            Resize += (s, e) => LayoutBox();
            LayoutBox();
        }

        void LayoutBox()
        {
            int h = Box.PreferredHeight;
            Box.SetBounds(10, Math.Max(0, (Height - h) / 2), Math.Max(10, Width - 20), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Round(r, 7))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x14, 0x1A, 0x22))) g.FillPath(b, path);
                using (Pen pen = new Pen(Color.FromArgb(0x2A, 0x33, 0x40))) g.DrawPath(pen, path);
            }
        }

        internal static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 细进度条
    class MiniBar : Control
    {
        public int Maximum = 100;
        int value;

        public int Value
        {
            get { return value; }
            set { this.value = value < 0 ? 0 : (value > Maximum ? Maximum : value); Invalidate(); }
        }

        public MiniBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(0x16, 0x1B, 0x23);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath slot = RoundBox.Round(r, 4))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x14, 0x1A, 0x22))) g.FillPath(b, slot);
                if (value > 0)
                {
                    int w = Math.Max(6, (int)((Width - 1) * (double)value / Math.Max(1, Maximum)));
                    Region old = g.Clip;
                    g.SetClip(slot, CombineMode.Intersect);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(0x3B, 0x82, 0xF6)))
                        g.FillRectangle(b, new Rectangle(0, 0, w, Height - 1));
                    g.Clip = old;
                }
            }
        }
    }

    class DownloaderPanel : UserControl
    {
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_LINE = Color.FromArgb(0x2A, 0x33, 0x40);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);
        static readonly Color C_OK = Color.FromArgb(0x3D, 0xD6, 0x8C);
        static readonly Color C_WARN = Color.FromArgb(0xF5, 0xA6, 0x23);
        static readonly Color C_ERR = Color.FromArgb(0xF0, 0x5B, 0x5B);

        // 直链取自官网下载页（pbe-download / download）当前公布的地址，
        // 路径里的 current 由 Riot 自己维护，指向当前发布版。
        // 万一 Riot 改了地址，Probe 还会回头去官网页面重新解析一次。
        static readonly string[] Urls = new string[]
        {
            "https://lol.secure.dyn.riotcdn.net/channels/public/x/installer/current/pbe.pbe.exe",
            "https://lol.secure.dyn.riotcdn.net/channels/public/x/installer/current/live.na.exe"
        };

        const string PagePbe = "https://www.leagueoflegends.com/en-us/pbe-download/";
        const string PageLive = "https://www.leagueoflegends.com/en-us/download/";

        TextBox txtDir, txtArgs;
        PbeLocaleTool.RoundButton btnBrowse, btnOpen, btnProbe, btnDownload, btnCancel, btnInstall, btnCheck, btnUpdate;
        MiniBar pgb;
        Label lblSource, lblProgress, lblArgs, lblVersion;
        PbeLocaleTool.LogHost logHost;
        RichTextBox rtbLog;
        Form advHost;
        RoundBox advBox;
        string logRtf;

        WebClient client;
        string installerPath;
        bool busy;
        string bestPbe;    // 检测通过的 PBE 官方源；为空表示还没检测/不可用
        int sinceSave;     // 日志 RTF 快照节流计数

        public DownloaderPanel()
        {
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9f);
            DoubleBuffered = true;
            Size = new Size(900, 190);
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
            catch { }
            BuildUi();
            Append("下载器已就绪。只访问 Riot 官方域名，不镜像、不改包。", C_OK);
        }

        // ------------------------------------------------------------- UI
        void BuildUi()
        {
            Panel c1 = Card(24, 0, 560, 190);
            Cap(c1, "安装目录与官方源", "不要是盘符根目录");

            RoundBox box = new RoundBox();
            box.Bounds = new Rectangle(18, 40, 300, 30);
            txtDir = box.Box;
            txtDir.Text = DefaultDir();
            txtDir.TextChanged += (s, e) => UpdateArgs();
            c1.Controls.Add(box);

            btnBrowse = Btn("浏览…", 326, 40, 78, 30, false);
            btnBrowse.Click += (s, e) => PickDir();
            c1.Controls.Add(btnBrowse);

            btnOpen = Btn("打开目录", 412, 40, 112, 30, false);
            btnOpen.Click += (s, e) => OpenDir(txtDir.Text);
            c1.Controls.Add(btnOpen);

            lblSource = new Label();
            lblSource.Text = "源：" + Host(Urls[0]);
            lblSource.ForeColor = C_SUB;
            lblSource.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblSource.AutoSize = false;
            lblSource.Bounds = new Rectangle(18, 78, 520, 16);
            c1.Controls.Add(lblSource);

            btnProbe = Btn("检测下载源", 18, 100, 104, 32, false);
            btnProbe.Click += (s, e) => Probe();
            c1.Controls.Add(btnProbe);

            btnDownload = Btn("下载安装器", 130, 100, 114, 32, true);
            btnDownload.Click += (s, e) => StartDownload();
            c1.Controls.Add(btnDownload);

            btnCancel = Btn("取消下载", 252, 100, 62, 32, false);
            btnCancel.Enabled = false;
            btnCancel.Click += (s, e) => CancelDownload();
            c1.Controls.Add(btnCancel);

            btnInstall = Btn("开始安装", 322, 100, 200, 32, true);
            btnInstall.Click += (s, e) => StartInstall();
            c1.Controls.Add(btnInstall);

            pgb = new MiniBar();
            pgb.Bounds = new Rectangle(18, 140, 300, 10);
            pgb.Maximum = 100;
            c1.Controls.Add(pgb);

            lblProgress = new Label();
            lblProgress.Text = "未开始";
            lblProgress.ForeColor = C_SUB;
            lblProgress.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblProgress.AutoSize = true;
            lblProgress.Location = new Point(330, 134);
            c1.Controls.Add(lblProgress);

            lblArgs = new Label();
            lblArgs.Text = "安装参数在「高级设置」里，已按上面的目录自动拼好";
            lblArgs.ForeColor = C_SUB;
            lblArgs.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblArgs.AutoSize = false;
            lblArgs.Bounds = new Rectangle(18, 160, 520, 16);
            c1.Controls.Add(lblArgs);

            Panel c2 = Card(596, 0, 280, 190);
            Cap(c2, "本地状态与更新", null);

            lblVersion = new Label();
            lblVersion.Text = "尚未检测";
            lblVersion.ForeColor = C_SUB;
            lblVersion.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblVersion.AutoSize = false;
            lblVersion.Bounds = new Rectangle(18, 40, 244, 42);
            c2.Controls.Add(lblVersion);

            btnCheck = Btn("检测本地安装", 18, 88, 130, 32, false);
            btnCheck.Click += (s, e) => CheckLocal();
            c2.Controls.Add(btnCheck);

            btnUpdate = Btn("启动并更新到最新", 18, 128, 200, 32, false);
            btnUpdate.Click += (s, e) => LaunchUpdate();
            c2.Controls.Add(btnUpdate);

            Label note = new Label();
            note.Text = "更新由官方客户端完成";
            note.ForeColor = C_SUB;
            note.Font = new Font("Microsoft YaHei UI", 8.5f);
            note.AutoSize = false;
            note.Bounds = new Rectangle(18, 166, 244, 16);
            c2.Controls.Add(note);

            logHost = new PbeLocaleTool.LogHost("运行日志 · PBE 下载更新");
            rtbLog = logHost.Log;

            BuildAdvanced();
            UpdateArgs();
        }

        Panel Card(int x, int y, int w, int h)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            p.BackColor = Color.Transparent;
            p.Paint += (s, e) =>
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                using (GraphicsPath path = RoundBox.Round(r, 10))
                {
                    using (SolidBrush b = new SolidBrush(C_CARD)) g.FillPath(b, path);
                    using (Pen pen = new Pen(C_LINE)) g.DrawPath(pen, path);
                }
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
            l.BackColor = C_CARD;
            l.Location = new Point(18, 12);
            card.Controls.Add(l);

            if (hint != null)
            {
                Label h = new Label();
                h.Text = hint;
                h.Font = new Font("Microsoft YaHei UI", 8.5f);
                h.ForeColor = C_SUB;
                h.AutoSize = true;
                h.BackColor = C_CARD;
                h.Location = new Point(178, 14);
                card.Controls.Add(h);
            }
        }

        PbeLocaleTool.RoundButton Btn(string text, int x, int y, int w, int h, bool primary)
        {
            PbeLocaleTool.RoundButton b = new PbeLocaleTool.RoundButton();
            b.Text = text;
            b.Bounds = new Rectangle(x, y, w, h);
            b.Surface = C_CARD;
            b.Primary = primary;
            b.Font = new Font("Microsoft YaHei UI", 9f);
            return b;
        }

        void BuildAdvanced()
        {
            advHost = new Form();
            advHost.Text = "高级设置 · 下载更新";
            advHost.ClientSize = new Size(620, 130);
            advHost.Load += (s, e) => PbeUi.Scale.Apply(advHost, 620, 130);
            advHost.BackColor = C_BG;
            advHost.ForeColor = C_TEXT;
            advHost.Font = new Font("Microsoft YaHei UI", 9f);
            advHost.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            advHost.MaximizeBox = false;
            advHost.MinimizeBox = false;
            advHost.ShowInTaskbar = false;
            advHost.StartPosition = FormStartPosition.CenterScreen;
            advHost.FormClosing += (s, e) =>
            {
                if (e.CloseReason != CloseReason.ApplicationExitCall && e.CloseReason != CloseReason.WindowsShutDown) { e.Cancel = true; advHost.Hide(); }
            };

            Label tip = new Label();
            tip.Text = "安装参数按上面的安装目录自动拼好，一般不用改。";
            tip.ForeColor = C_SUB;
            tip.Font = new Font("Microsoft YaHei UI", 8.5f);
            tip.AutoSize = true;
            tip.Location = new Point(18, 12);
            advHost.Controls.Add(tip);

            advBox = new RoundBox();
            advBox.Bounds = new Rectangle(18, 42, 580, 32);
            txtArgs = advBox.Box;
            advHost.Controls.Add(advBox);

            Label tip2 = new Label();
            tip2.Text = "对应 Riot 官方安装器的命令行，--installdir 指向上面的目录";
            tip2.ForeColor = C_SUB;
            tip2.Font = new Font("Microsoft YaHei UI", 8.5f);
            tip2.AutoSize = true;
            tip2.Location = new Point(18, 86);
            advHost.Controls.Add(tip2);
        }

        public int MountAdvanced(Control host)
        {
            if (advBox == null) return 100;
            host.Controls.Add(advBox);
            advBox.Location = new Point(18, 62);
            advBox.Size = new Size(532, 32);
            return 108;
        }

        public void OpenAdv()
        {
            UpdateArgs();
            try { advHost.Show(); advHost.BringToFront(); }
            catch (ObjectDisposedException) { }
        }

        public void OpenLog()
        {
            PbeToolkit.LogHub.ShowHost();
        }

        void OpenLocalLog()
        {
            if (logHost == null || logHost.IsDisposed)
            {
                logHost = new PbeLocaleTool.LogHost("运行日志 · PBE 下载更新");
                rtbLog = logHost.Log;
                try { if (!string.IsNullOrEmpty(logRtf)) rtbLog.Rtf = logRtf; }
                catch { }
            }
            logHost.Show();
            logHost.BringToFront();
        }

        // --------------------------------------------------------- 行为
        static string Host(string url)
        {
            try { return new Uri(url).Host; }
            catch { return url; }
        }

        // 目录默认取前两页检测到的安装根目录（语言页/修复页用的是同一套探测）
        string DefaultDir()
        {
            try
            {
                PbeLocaleTool.PathDetector pd = new PbeLocaleTool.PathDetector();
                pd.Detect();
                if (!string.IsNullOrEmpty(pd.PbeRoot))
                {
                    DirectoryInfo up = Directory.GetParent(pd.PbeRoot);
                    if (up != null) return up.FullName;
                }
                if (!string.IsNullOrEmpty(pd.RiotClientRoot))
                {
                    DirectoryInfo up = Directory.GetParent(pd.RiotClientRoot);
                    if (up != null) return up.FullName;
                }
            }
            catch { }
            return @"C:\Riot Games";
        }

        void PickDir()
        {
            FolderBrowserDialog dlg = new FolderBrowserDialog();
            dlg.Description = "选择 Riot 安装根目录（例如 E:\\Riot Games）";
            try { if (Directory.Exists(txtDir.Text)) dlg.SelectedPath = txtDir.Text; }
            catch { }
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                txtDir.Text = dlg.SelectedPath;
                UpdateArgs();
            }
        }

        void OpenDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
                else Append("目录不存在：" + dir, C_WARN);
            }
            catch (Exception ex) { Append("打开目录失败：" + ex.Message, C_ERR); }
        }

        void UpdateArgs()
        {
            if (txtArgs == null || txtDir == null) return;
            txtArgs.Text = "--installdir=\"" + txtDir.Text.Trim() + "\"";
        }

        void Probe()
        {
            if (busy) return;
            busy = true;
            btnProbe.Enabled = false;
            Append("正在检测官方源：PBE 安装器 + 正式服安装器…", C_SUB);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string pick = null;
                string detail = "";
                for (int i = 0; i < Urls.Length; i++)
                {
                    string why = ProbeUrl(Urls[i]);
                    string label = i == 0 ? "PBE 源" : "正式服源";
                    if (why == null)
                    {
                        detail += label + " 可用；";
                        if (i == 0) pick = Urls[i];
                    }
                    else detail += label + " 不可用（" + why + "）；";
                }

                // 直链失效时，回头去官网下载页现解析一次：Riot 换 CDN 或改路径时不用等新版程序
                if (pick == null)
                {
                    string found = ResolveFromPage(PagePbe, "pbe");
                    if (found != null)
                    {
                        string why2 = ProbeUrl(found);
                        if (why2 == null) { pick = found; detail += "已从官网页面重新解析到 PBE 直链；"; }
                        else detail += "官网页面解析到的地址不可用（" + why2 + "）；";
                    }
                    else detail += "官网页面里没解析到 PBE 安装器；";
                }
                UI(() =>
                {
                    busy = false;
                    btnProbe.Enabled = true;
                    bestPbe = pick;
                    if (bestPbe != null)
                    {
                        lblSource.Text = "源：" + Host(bestPbe) + "（PBE）";
                        Append("PBE 官方源可用。" + detail, C_OK);
                    }
                    else
                    {
                        lblSource.Text = "源：PBE 源不可用";
                        Append("PBE 官方源不可用，现在不能下载。" + detail +
                            "正式服安装器不能用来装 PBE（会装成正式服）。换网络或开代理后再检测一次。", C_ERR);
                    }
                });
            });
        }

        // 可用返回 null，不可用返回原因。HEAD 被 CDN 拒（405/403/400）时再用 1 字节 GET 复核，
        // 并把真实 HTTP 码带出来 —— 不然用户只看到「不可用」，没法判断是自己网络还是地址失效。
        static string ProbeUrl(string u)
        {
            string headReason = null;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                req.Method = "HEAD";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    if (res.StatusCode == HttpStatusCode.OK) return null;
            }
            catch (WebException we)
            {
                headReason = Describe(we);
            }
            catch (Exception ex) { headReason = ex.Message; }

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                req.Method = "GET";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.AddRange(0, 0);
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                    if (res.StatusCode == HttpStatusCode.OK || res.StatusCode == HttpStatusCode.PartialContent) return null;
            }
            catch (WebException we)
            {
                string getReason = Describe(we);
                return getReason == headReason ? getReason : headReason + " / " + getReason;
            }
            catch (Exception ex)
            {
                return headReason + " / " + ex.Message;
            }
            return headReason ?? "状态码异常";
        }

        // 从官网下载页现抓安装器直链。页面是静态的，链接直接写在 HTML 里，
        // 只认 .exe 且路径里带关键字的那个，避免把 zip 或别的产品链接捡进来。
        static string ResolveFromPage(string page, string keyword)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(page);
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
                string html;
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                using (System.IO.StreamReader sr = new System.IO.StreamReader(res.GetResponseStream(), System.Text.Encoding.UTF8))
                    html = sr.ReadToEnd();

                System.Text.RegularExpressions.MatchCollection ms =
                    System.Text.RegularExpressions.Regex.Matches(html, @"https?://[^""'\s<>]+\.exe[^""'\s<>]*");
                foreach (System.Text.RegularExpressions.Match m in ms)
                {
                    string u = m.Value;
                    if (u.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) return u;
                }
            }
            catch { }
            return null;
        }

        static string Describe(WebException we)
        {
            try
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null) return "HTTP " + (int)r.StatusCode;
                if (we.Status == WebExceptionStatus.Timeout) return "超时";
                if (we.Status == WebExceptionStatus.NameResolutionFailure) return "域名解析失败";
                if (we.Status == WebExceptionStatus.ConnectFailure) return "连接失败";
                return we.Status.ToString();
            }
            catch { return we.Message; }
        }

        void StartDownload()
        {
            if (busy) return;
            string src = bestPbe;   // 只用真正确认过的 PBE 源；正式服包装不出 PBE
            if (src == null)
            {
                Append("还没确认可用的 PBE 源。先点「检测下载源」，确认 PBE 源可用再下载 —— 拿正式服安装器硬装会装成正式服。", C_WARN);
                return;
            }

            busy = true;
            btnDownload.Enabled = false;
            btnCancel.Enabled = true;
            pgb.Value = 0;
            lblProgress.Text = "连接中…";
            string target = Path.Combine(Path.GetTempPath(), "LoL_PBE_Installer.exe");
            installerPath = null;
            Append("开始下载 PBE 安装器（" + Host(src) + "）→ " + target, C_SUB);

            try
            {
                if (File.Exists(target)) { try { File.Delete(target); } catch { } }
                if (client != null) { try { client.Dispose(); } catch { } }

                client = new WebClient();
                client.Headers[HttpRequestHeader.UserAgent] = "PBE-Toolkit";
                client.DownloadProgressChanged += (s, e) =>
                {
                    pgb.Value = e.ProgressPercentage;
                    lblProgress.Text = e.ProgressPercentage + "%  " + (e.BytesReceived / 1024 / 1024) + "MB / " + (e.TotalBytesToReceive / 1024 / 1024) + "MB";
                };
                client.DownloadFileCompleted += (s, e) =>
                {
                    try { ((WebClient)s).Dispose(); } catch { }
                    if (client == s) client = null;

                    busy = false;
                    btnDownload.Enabled = true;
                    btnCancel.Enabled = false;
                    if (e.Cancelled)
                    {
                        pgb.Value = 0;
                        lblProgress.Text = "已取消";
                        Append("下载已取消。", C_WARN);
                        return;
                    }
                    if (e.Error != null)
                    {
                        lblProgress.Text = "下载失败";
                        Append("下载失败：" + e.Error.Message, C_ERR);
                        return;
                    }
                    // 有些网络环境会把 302/错误页存成几百字节的 HTML，这里按 PE 头拦一道
                    long len = 0;
                    string head = "";
                    try
                    {
                        var fi = new FileInfo(target);
                        len = fi.Length;
                        using (var fs = fi.OpenRead()) { for (int i = 0; i < 2 && fs.Position < fs.Length; i++) head += (char)fs.ReadByte(); }
                    }
                    catch { }
                    if (len < 1024 * 256 || head != "MZ")
                    {
                        try { File.Delete(target); } catch { }
                        installerPath = null;
                        lblProgress.Text = "下载内容不是安装器";
                        Append("下载到的不是安装器（" + len + " 字节，不是 MZ 可执行文件），已删除。多半是网络被劫持或代理返回了错误页，换网络重试。", C_ERR);
                        return;
                    }
                    pgb.Value = 100;
                    lblProgress.Text = "已下载，可开始安装";
                    installerPath = target;
                    Append("安装器已就绪：" + target + "（" + (len / 1024 / 1024) + " MB）", C_OK);
                };
                client.DownloadFileAsync(new Uri(src), target);
            }
            catch (Exception ex)
            {
                busy = false;
                btnDownload.Enabled = true;
                btnCancel.Enabled = false;
                lblProgress.Text = "下载失败";
                Append("启动下载失败：" + ex.Message, C_ERR);
            }
        }

        void CancelDownload()
        {
            try { if (client != null) client.CancelAsync(); }
            catch { }
        }

        void StartInstall()
        {
            string dir = txtDir.Text.Trim();
            if (string.IsNullOrEmpty(dir))
            {
                Append("请先选择安装目录。", C_WARN);
                return;
            }
            if (!Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch (Exception ex) { Append("创建目录失败：" + ex.Message, C_ERR); return; }
            }
            if (installerPath == null || !File.Exists(installerPath))
            {
                Append("还没有安装器，请先点「下载安装器」。", C_WARN);
                return;
            }
            try
            {
                Append("启动安装器，按提示完成即可，之后由官方客户端拉补丁。", C_SUB);
                Process.Start(installerPath, "--installdir=\"" + dir + "\"");
            }
            catch (Exception ex) { Append("启动安装器失败：" + ex.Message, C_ERR); }
        }

        void CheckLocal()
        {
            if (busy) return;
            busy = true;
            btnCheck.Enabled = false;
            string dir = txtDir.Text.Trim();
            Append("正在检测本地安装…", C_SUB);

            // 探测要枚举各盘目录，放后台跑；以前在 UI 线程直接扫，点一下界面就僵住
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string rc = Path.Combine(dir, "Riot Client", "RiotClientServices.exe");
                string pbeRoot = Path.Combine(dir, "League of Legends (PBE)");
                try
                {
                    PbeLocaleTool.PathDetector pd = new PbeLocaleTool.PathDetector();
                    pd.Detect();
                    if (!string.IsNullOrEmpty(pd.PbeRoot) && Directory.Exists(pd.PbeRoot)) pbeRoot = pd.PbeRoot;
                }
                catch { }

                bool hasRc = false, hasPbe = false;
                string ver = "";
                try { hasRc = File.Exists(rc); } catch { }
                string exe = Path.Combine(pbeRoot, "LeagueClient.exe");
                try { hasPbe = File.Exists(exe); } catch { }
                if (hasPbe)
                {
                    try { ver = FileVersionInfo.GetVersionInfo(exe).FileVersion; }
                    catch { }
                }

                StringBuilder sb = new StringBuilder();
                sb.Append("Riot Client：" + (hasRc ? "已安装" : "未找到"));
                sb.Append("\nPBE：" + (hasPbe ? "已安装" + (string.IsNullOrEmpty(ver) ? "，版本未解析" : "，客户端 " + ver) : "目录未找到"));

                UI(() =>
                {
                    busy = false;
                    btnCheck.Enabled = true;
                    lblVersion.Text = sb.ToString();
                    lblVersion.ForeColor = hasPbe ? C_OK : C_WARN;
                    Append(lblVersion.Text.Replace("\n", "  |  "), lblVersion.ForeColor);
                });
            });
        }

        void LaunchUpdate()
        {
            string dir = txtDir.Text.Trim();
            string rc = Path.Combine(dir, "Riot Client", "RiotClientServices.exe");
            if (!File.Exists(rc))
            {
                Append("未找到 RiotClientServices.exe：" + rc, C_ERR);
                return;
            }
            try
            {
                Process.Start(rc, "--launch-product=league_of_legends --launch-patchline=pbe");
                Append("已拉起官方客户端，它会把 PBE 更新到最新。", C_OK);
            }
            catch (Exception ex) { Append("启动失败：" + ex.Message, C_ERR); }
        }

        // 外壳关窗时先掐掉下载，别让 WebClient 的回调打到已销毁的控件上
        public void Shutdown()
        {
            try { if (client != null) client.CancelAsync(); } catch { }
        }

        void EnsureLog()
        {
            if (logHost != null && !logHost.IsDisposed && rtbLog != null && !rtbLog.IsDisposed) return;
            logHost = new PbeLocaleTool.LogHost("运行日志 · PBE 下载更新");
            rtbLog = logHost.Log;
            try { if (!string.IsNullOrEmpty(logRtf)) rtbLog.Rtf = logRtf; }
            catch { }
        }

        void Append(string text, Color c)
        {
            PbeToolkit.LogHub.Write("下载", text, c);
        }

        void AppendLocal(string text, Color c)
        {
            try
            {
                EnsureLog();
                rtbLog.SelectionStart = rtbLog.TextLength;
                rtbLog.SelectionLength = 0;
                rtbLog.SelectionColor = c;
                rtbLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text + Environment.NewLine);
                rtbLog.SelectionColor = rtbLog.ForeColor;
                rtbLog.ScrollToCaret();
                // 每 8 条存一次快照，逐条序列化整个富文本会越写越慢
                if (++sinceSave >= 8)
                {
                    sinceSave = 0;
                    try { logRtf = rtbLog.Rtf; }
                    catch { }
                }
            }
            catch { }
        }

        void UI(MethodInvoker act)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(act);
                else act();
            }
            catch { }
        }
    }
}