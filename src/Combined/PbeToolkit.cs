// PBE 工具箱 —— 单页外壳
// 三块功能（语言切换 / 卡更新修复 / 下载更新）纵向排在同一页：顶部一条标题栏，
// 下面依次是语言带、修复带、下载带；少用的开关集中进「高级设置」一页，日志合成一个窗口。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PbeToolkit
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(e.Exception.Message, "PBE 工具箱 · 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            // 工作线程里没人接的异常不该让程序直接消失：至少给一条能看懂的信息
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    Exception ex = e.ExceptionObject as Exception;
                    string msg = ex == null ? "未知异常" : ex.GetType().Name + "：" + ex.Message;
                    MessageBox.Show("后台线程出错，程序即将关闭。\n\n" + msg +
                        "\n\n如果是修复/下载过程中出现的，请把「运行日志」里的内容一并保留。",
                        "PBE 工具箱 · 未处理异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };

            // 最高权限由内嵌 manifest 的 requireAdministrator 保证，双击即弹 UAC 提权。
            PbeUi.Scale.Init();   // 先算缩放系数：100% 时恒为 1，后面所有缩放调用都是空操作
            Application.Run(new ShellForm());
        }
    }

    class ShellForm : Form
    {
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_CARD_HI = Color.FromArgb(0x1D, 0x24, 0x2E);
        static readonly Color C_LINE = Color.FromArgb(0x2A, 0x33, 0x40);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);

        const int BarH = 52;
        const int RowLangH = 240;
        const int RowFixH = 192;
        const int RowDownH = 190;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        PbeLocaleTool.MainForm locale;
        PbeFix.MainForm fixer;
#if WITH_DOWNLOADER
        DownloaderPanel downloader;
#endif
        AdvWindow adv;
        bool shuttingDown;

        public ShellForm()
        {
            Text = "PBE 工具箱";
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(900, BarH + RowLangH + RowFixH + RowDownH);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Panel bar = new Panel();
            bar.Bounds = new Rectangle(0, 0, 900, BarH);
            bar.BackColor = C_CARD;
            bar.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C_LINE))
                    e.Graphics.DrawLine(pen, 0, BarH - 1, bar.Width, BarH - 1);
            };
            Controls.Add(bar);

            Label title = new Label();
            title.Text = "PBE 工具箱";
            title.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            title.ForeColor = C_TEXT;
            title.AutoSize = true;
            title.BackColor = C_CARD;
            title.Location = new Point(20, 14);
            bar.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "语言切换 · 卡更新修复 · 下载更新";
            sub.Font = new Font("Microsoft YaHei UI", 8.5f);
            sub.ForeColor = C_SUB;
            sub.AutoSize = true;
            sub.BackColor = C_CARD;
            sub.Location = new Point(122, 18);
            bar.Controls.Add(sub);

            PbeLocaleTool.RoundButton advBtn = new PbeLocaleTool.RoundButton();
            advBtn.Text = "高级设置";
            advBtn.Bounds = new Rectangle(782, 11, 94, 30);
            advBtn.Surface = C_CARD;
            advBtn.Font = new Font("Microsoft YaHei UI", 9f);
            advBtn.Click += (s, e) => ShowAdv();
            bar.Controls.Add(advBtn);

            PbeLocaleTool.RoundButton logBtn = new PbeLocaleTool.RoundButton();
            logBtn.Text = "日志";
            logBtn.Bounds = new Rectangle(704, 11, 70, 30);
            logBtn.Surface = C_CARD;
            logBtn.Font = new Font("Microsoft YaHei UI", 9f);
            logBtn.Click += (s, e) => LogHub.ShowHost();
            bar.Controls.Add(logBtn);

            locale = new PbeLocaleTool.MainForm();
            locale.SetEmbedded(true);
            Attach(locale, 0, BarH, RowLangH);

            fixer = new PbeFix.MainForm();
            fixer.SetEmbedded(true);
            Attach(fixer, 0, BarH + RowLangH, RowFixH);

#if WITH_DOWNLOADER
            downloader = new DownloaderPanel();
            downloader.Location = new Point(0, BarH + RowLangH + RowFixH);
            downloader.Size = new Size(900, RowDownH);
            Controls.Add(downloader);
#endif

            LogHub.Init();
            // 把主窗口交给日志总线：后台线程写日志时统一切回这个窗口线程，
            // 避免在没显示过日志窗口时把 RichTextBox 的句柄建到工作线程上。
            LogHub.Attach(this);

            // 布局全部挂好之后再整体缩放：高 DPI 放大、小屏按可用高度压下来，100% 时不动
            Load += (s, e) => PbeUi.Scale.Apply(this, 900, BarH + RowLangH + RowFixH + RowDownH);
            FormClosing += (s, e) =>
            {
                if (shuttingDown) return;
                // 修复还在跑时被关掉，后台线程会继续动文件却没人看日志，先问一句
                if (fixer != null && fixer.IsRunning)
                {
                    DialogResult r = MessageBox.Show(
                        "修复正在进行中，现在退出会中断修复（可能只清了一半）。\n\n确定要退出吗？",
                        "修复进行中", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) { e.Cancel = true; return; }
                }
                shuttingDown = true;
#if WITH_DOWNLOADER
                if (downloader != null) downloader.Shutdown();
#endif
            };
        }

        void Attach(Form f, int x, int y, int h)
        {
            f.TopLevel = false;
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.Manual;
            f.MinimumSize = Size.Empty;
            f.MaximumSize = Size.Empty;
            f.Location = new Point(x, y);
            f.ClientSize = new Size(900, h);
            Controls.Add(f);
            f.Show();
            // 子窗体的关闭行为由外壳接管，别让 Esc 或误点把它销毁
            f.FormClosing += (s, e) => { if (!shuttingDown) e.Cancel = true; };
        }

        void ShowAdv()
        {
            if (adv == null || adv.IsDisposed)
                adv = new AdvWindow(locale, fixer
#if WITH_DOWNLOADER
                    , downloader
#endif
                    );
            adv.Show();
            adv.BringToFront();
        }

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
    }

    // 高级设置：三块功能的开关集中一页，按功能分组
    class AdvWindow : Form
    {
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_LINE = Color.FromArgb(0x2A, 0x33, 0x40);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);

        public AdvWindow(PbeLocaleTool.MainForm loc, PbeFix.MainForm fix
#if WITH_DOWNLOADER
            , DownloaderPanel dl
#endif
            )
        {
            Text = "高级设置 · PBE 工具箱";
            BackColor = C_BG;
            ForeColor = C_TEXT;
            Font = new Font("Microsoft YaHei UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            ClientSize = new Size(600, 330);
#if WITH_DOWNLOADER
            ClientSize = new Size(600, 452);
#endif

            FormClosing += (s, e) =>
            {
                // 只有真正退出程序才让子窗口消失；Alt+F4、Esc 之类的关闭一律转成隐藏，
                // 否则里面的开关控件会被 Dispose，下次打开高级设置就会报「无法访问已释放的对象」。
                if (e.CloseReason == CloseReason.ApplicationExitCall || e.CloseReason == CloseReason.WindowsShutDown) return;
                e.Cancel = true;
                Hide();
            };

            Panel c1 = Card(16, 12, 568, 162);
            Cap(c1, "语言切换", "应用语言时一并处理的项");
            if (loc != null) loc.MountAdvanced(c1);

            Panel c2 = Card(16, 184, 568, 134);
            Cap(c2, "卡更新修复", "修复卡在更新时的附加动作");
            if (fix != null) fix.MountAdvanced(c2);

#if WITH_DOWNLOADER
            Panel c3 = Card(16, 328, 568, 112);
            Cap(c3, "下载更新", null);
            Label tip = new Label();
            tip.Text = "安装参数里的 --installdir 会自动跟随主界面选的安装目录，一般不用改。";
            tip.ForeColor = C_SUB;
            tip.Font = new Font("Microsoft YaHei UI", 8.5f);
            tip.AutoSize = false;
            tip.BackColor = C_CARD;
            tip.Bounds = new Rectangle(18, 36, 532, 18);
            c3.Controls.Add(tip);
            if (dl != null) dl.MountAdvanced(c3);
#endif

            // 高级窗是独立顶层窗口，不会跟着外壳一起缩放，这里自己来一次
            int advH = 330;
#if WITH_DOWNLOADER
            advH = 452;
#endif
            Load += (s, e) => PbeUi.Scale.Apply(this, 600, advH);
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
                using (GraphicsPath path = Round(r, 10))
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
            l.Location = new Point(18, 10);
            card.Controls.Add(l);

            if (hint != null)
            {
                Label h = new Label();
                h.Text = hint;
                h.Font = new Font("Microsoft YaHei UI", 8.5f);
                h.ForeColor = C_SUB;
                h.AutoSize = true;
                h.BackColor = C_CARD;
                h.Location = new Point(96, 12);
                card.Controls.Add(h);
            }
        }

        static GraphicsPath Round(Rectangle r, int radius)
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
}