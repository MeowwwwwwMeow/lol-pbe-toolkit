// PBE 工具箱 —— 合并版外壳
// 把「语言切换」与「卡更新修复」两个功能合并进同一个单文件程序，用页签切换。
// 两个功能模块各自保留原有的独立实现（PbeLocaleTool.MainForm / PbeFix.MainForm），
// 本文件只负责承载它们，不复制、不改写它们的业务逻辑。
using System;
using System.Drawing;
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

            // 最高权限由内嵌 manifest 的 requireAdministrator 保证，双击即弹 UAC 提权。
            Application.Run(new ShellForm());
        }
    }

    class ShellForm : Form
    {
        static readonly Color C_BG = Color.FromArgb(0x0E, 0x11, 0x16);
        static readonly Color C_CARD = Color.FromArgb(0x16, 0x1B, 0x23);
        static readonly Color C_CARD_HI = Color.FromArgb(0x1D, 0x24, 0x2E);
        static readonly Color C_SUB = Color.FromArgb(0x8B, 0x8B, 0x9C);
        static readonly Color C_TEXT = Color.FromArgb(0xE8, 0xEA, 0xF0);
        static readonly Color C_ACCENT = Color.FromArgb(0x3B, 0x82, 0xF6);

        readonly TabControl tabs;
        bool shuttingDown;

        public ShellForm()
        {
            Text = "PBE 工具箱";
            BackColor = C_BG;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(980, 800);
            MinimumSize = new Size(840, 660);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            tabs.BackColor = C_CARD;
            tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabs.ItemSize = new Size(132, 38);
            tabs.SizeMode = TabSizeMode.Fixed;
            tabs.Padding = new Point(16, 6);
            tabs.DrawItem += Tabs_DrawItem;
            Controls.Add(tabs);

            TabPage pageLocale = NewPage("语言切换");
            TabPage pageFix = NewPage("卡更新修复");
            tabs.TabPages.Add(pageLocale);
            tabs.TabPages.Add(pageFix);

#if WITH_DOWNLOADER
            TabPage pageDownload = NewPage("下载更新");
            tabs.TabPages.Add(pageDownload);
#endif

            Embed(new PbeLocaleTool.MainForm(), pageLocale);
            Embed(new PbeFix.MainForm(), pageFix);

#if WITH_DOWNLOADER
            EmbedPanel(new DownloaderPanel(), pageDownload);
#endif

            // 允许用环境变量指定启动时停在哪一页，方便脚本截图/自检；不设则落在第一页
            string startTab = Environment.GetEnvironmentVariable("PBE_START_TAB");
            int index;
            if (!string.IsNullOrEmpty(startTab) && int.TryParse(startTab, out index)
                && index >= 0 && index < tabs.TabPages.Count)
            {
                tabs.SelectedIndex = index;
            }

            FormClosing += (s, e) => { shuttingDown = true; };
        }

        TabPage NewPage(string title)
        {
            TabPage page = new TabPage(title);
            page.BackColor = C_BG;
            page.Padding = new Padding(0);
            // 窗口被拖小时页面可滚动，避免业务界面被裁掉
            page.AutoScroll = true;
            return page;
        }

        // 把独立程序窗体装进页签：去掉边框、保持它自己的设计尺寸（不拉伸，
        // 免得两个程序各自的绝对定位布局被打乱），并拦掉它自己的关闭行为，
        // 让它只能随外壳一起退出，避免按 Esc 或误点关闭后留下一个空白页。
        void Embed(Form child, TabPage host)
        {
            child.TopLevel = false;
            child.FormBorderStyle = FormBorderStyle.None;
            child.StartPosition = FormStartPosition.Manual;
            child.MinimumSize = Size.Empty;
            child.MaximumSize = Size.Empty;

            Size design = child.ClientSize;
            child.Dock = DockStyle.None;
            child.Location = Point.Empty;
            child.Size = new Size(design.Width, design.Height + 4);

            FormClosingEventHandler guard = (s, e) =>
            {
                if (!shuttingDown) e.Cancel = true;
            };
            child.FormClosing += guard;

            host.Controls.Add(child);
            child.Show();
        }

#if WITH_DOWNLOADER
        // 下载器是 UserControl（不是独立窗体），直接按它自己的设计尺寸摆进去
        static void EmbedPanel(Control panel, TabPage host)
        {
            Size design = panel.Size;
            panel.Dock = DockStyle.None;
            panel.Location = Point.Empty;
            panel.Size = design;
            host.Controls.Add(panel);
        }
#endif

        void Tabs_DrawItem(object sender, DrawItemEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = tabs.GetTabRect(e.Index);
            bool selected = (tabs.SelectedIndex == e.Index);

            using (SolidBrush back = new SolidBrush(selected ? C_CARD_HI : C_CARD))
                g.FillRectangle(back, r);

            if (selected)
            {
                using (SolidBrush accent = new SolidBrush(C_ACCENT))
                    g.FillRectangle(accent, new Rectangle(r.X, r.Bottom - 3, r.Width, 3));
            }

            TextRenderer.DrawText(
                g,
                tabs.TabPages[e.Index].Text,
                tabs.Font,
                r,
                selected ? C_TEXT : C_SUB,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
