// PBE 语言切换器 —— 独立单文件 GUI 工具
// 通过客户端自身配置切换界面语言：关闭客户端 -> 备份 -> 改 yaml 的 locale 字段 -> 可一键还原
// 特性：不常驻、不写注册表、不装服务、不设开机自启、不替换任何 pak/wad
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PbeLocaleTool
{
    static class P
    {
        public static readonly Color Bg       = Color.FromArgb(0x0E, 0x11, 0x16);
        public static readonly Color Card     = Color.FromArgb(0x16, 0x1B, 0x23);
        public static readonly Color CardHi   = Color.FromArgb(0x1D, 0x24, 0x2E);
        public static readonly Color Border   = Color.FromArgb(0x2A, 0x33, 0x40);
        public static readonly Color Text     = Color.FromArgb(0xE8, 0xEA, 0xF0);
        public static readonly Color Sub      = Color.FromArgb(0x8B, 0x8B, 0x9C);
        public static readonly Color Dim      = Color.FromArgb(0x6B, 0x72, 0x80);
        public static readonly Color Accent   = Color.FromArgb(0x3B, 0x82, 0xF6);
        public static readonly Color AccentHi = Color.FromArgb(0x55, 0x94, 0xF8);
        public static readonly Color Ok       = Color.FromArgb(0x3D, 0xD6, 0x8C);
        public static readonly Color Warn     = Color.FromArgb(0xF5, 0xA6, 0x23);
        public static readonly Color Err      = Color.FromArgb(0xF0, 0x5B, 0x5B);
        public static readonly Color LogBg    = Color.FromArgb(0x0B, 0x0D, 0x12);
    }

    static class U
    {
        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            if (rad <= 0) { p.AddRectangle(r); return p; }
            int d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void FillRound(Graphics g, Rectangle r, int rad, Color c)
        {
            using (var path = Round(r, rad))
            using (var b = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(b, path);
            }
        }
        public static void StrokeRound(Graphics g, Rectangle r, int rad, Color c, float w)
        {
            using (var path = Round(r, rad))
            using (var pn = new Pen(c, w))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawPath(pn, path);
            }
        }
        public static string Ellipsis(Graphics g, string s, Font f, int maxW)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (TextRenderer.MeasureText(g, s, f).Width <= maxW) return s;
            string t = s;
            while (t.Length > 4)
            {
                t = t.Substring(0, t.Length - 1);
                if (TextRenderer.MeasureText(g, t + "...", f).Width <= maxW) return t + "...";
            }
            return t;
        }
    }

    class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = P.Bg;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(P.Bg);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            U.FillRound(g, r, 10, P.Card);
            U.StrokeRound(g, r, 10, P.Border, 1f);
        }
    }

    // 日志窗口：主界面不再常驻日志，需要时从「高级」菜单打开
    class LogHost : Form
    {
        public readonly RichTextBox Log;

        public LogHost(string title)
        {
            Text = title;
            ClientSize = new Size(640, 400);
            BackColor = Color.FromArgb(0x0E, 0x11, 0x16);
            ForeColor = Color.FromArgb(0xE8, 0xEA, 0xF0);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            Padding = new Padding(10);

            Log = new RichTextBox();
            Log.Dock = DockStyle.Fill;
            Log.BackColor = Color.FromArgb(0x0B, 0x0D, 0x12);
            Log.ForeColor = Color.FromArgb(0xB6, 0xC2, 0xD4);
            Log.BorderStyle = BorderStyle.None;
            Log.ReadOnly = true;
            Log.Font = new Font("Consolas", 9f);
            Log.DetectUrls = false;
            Log.ScrollBars = RichTextBoxScrollBars.Vertical;
            Controls.Add(Log);

            // 日志窗是独立顶层窗口，跟着系统 DPI 一起缩放
            Load += (s, e) => PbeUi.Scale.Apply(this, 640, 400);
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
    class RoundButton : Control
    {
        public bool Primary = false;
        public bool Danger = false;
        public Color Surface = P.Bg;
        bool hover = false, down = false;
        public RoundButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            BackColor = P.Bg;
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
            var g = e.Graphics;
            g.Clear(Surface);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg, fg, bd;
            if (Primary) { bg = down ? Color.FromArgb(0x2C, 0x66, 0xC9) : (hover ? P.AccentHi : P.Accent); fg = Color.White; bd = bg; }
            else if (Danger) { bg = down ? Color.FromArgb(0x5A, 0x1F, 0x1F) : (hover ? Color.FromArgb(0x3A, 0x1A, 0x1A) : P.CardHi); fg = P.Err; bd = hover ? P.Err : P.Border; }
            else { bg = hover ? P.CardHi : Color.FromArgb(0x1A, 0x20, 0x29); fg = P.Text; bd = hover ? Color.FromArgb(0x3A, 0x44, 0x55) : P.Border; }
            U.FillRound(g, r, 7, bg);
            U.StrokeRound(g, r, 7, bd, 1f);
            Font f2 = FitFont();
            TextRenderer.DrawText(g, Text, f2, r, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (!object.ReferenceEquals(f2, Font)) f2.Dispose();
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return P.Accent; } }
        public override Color MenuItemSelectedGradientBegin { get { return P.Accent; } }
        public override Color MenuItemSelectedGradientEnd { get { return P.Accent; } }
        public override Color MenuItemBorder { get { return P.Accent; } }
        public override Color MenuBorder { get { return P.Border; } }
        public override Color ToolStripDropDownBackground { get { return P.CardHi; } }
        public override Color ImageMarginGradientBegin { get { return P.CardHi; } }
        public override Color ImageMarginGradientMiddle { get { return P.CardHi; } }
        public override Color ImageMarginGradientEnd { get { return P.CardHi; } }
        public override Color SeparatorDark { get { return P.Border; } }
        public override Color SeparatorLight { get { return P.Border; } }
    }

    class LangPicker : Control
    {
        public string Value = "zh_CN";
        public event EventHandler ValueChanged;
        bool hover;
        readonly ContextMenuStrip menu;

        public LangPicker(string[] items)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = new Font("Consolas", 10f, FontStyle.Bold);
            BackColor = P.Card;
            Cursor = Cursors.Hand;
            Height = 32;

            menu = new ContextMenuStrip();
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
            menu.BackColor = P.CardHi;
            menu.ForeColor = P.Text;
            menu.ShowImageMargin = false;
            menu.Padding = new Padding(2);
            foreach (var it in items)
            {
                var mi = new ToolStripMenuItem(it);
                mi.ForeColor = P.Text;
                mi.BackColor = P.CardHi;
                mi.Font = new Font("Consolas", 10f);
                string v = it;
                mi.Click += (s, e) =>
                {
                    if (Value != v) { Value = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
                };
                menu.Items.Add(mi);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            menu.Show(this, new Point(0, Height + 2));
            base.OnClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : P.Card);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            U.FillRound(g, r, 7, hover ? Color.FromArgb(0x22, 0x2A, 0x36) : P.CardHi);
            U.StrokeRound(g, r, 7, hover ? P.Accent : Color.FromArgb(0x33, 0x3D, 0x4C), 1f);
            TextRenderer.DrawText(g, Value, Font, new Rectangle(14, 0, Width - 44, Height), P.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cx = Width - 22, cy = Height / 2;
            using (var pn = new Pen(P.Sub, 1.8f))
            {
                g.DrawLine(pn, cx - 5, cy - 2, cx, cy + 3);
                g.DrawLine(pn, cx, cy + 3, cx + 5, cy - 2);
            }
        }
    }

    class DarkCheck : CheckBox
    {
        public DarkCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = new Font("Microsoft YaHei UI", 9f);
            ForeColor = P.Sub;
            BackColor = P.Card;
            Cursor = Cursors.Hand;
            Height = 24;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int s = 16, y = (Height - s) / 2;
            var box = new Rectangle(0, y, s, s);
            if (Checked) { U.FillRound(g, box, 4, P.Accent); }
            else { U.FillRound(g, box, 4, Color.FromArgb(0x1E, 0x25, 0x31)); U.StrokeRound(g, box, 4, P.Border, 1f); }
            if (Checked)
            {
                using (var pn = new Pen(Color.White, 2f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLines(pn, new Point[] {
                        new Point(4, y + 8), new Point(7, y + 11), new Point(12, y + 5) });
                }
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(s + 8, 0, Width - s - 8, Height), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }

    class RowView : Control
    {
        public string Title = "";
        public string PathText = "";
        public string ValueText = "";
        public int State = 0;      // 0 未知/灰 1 已对齐(绿) 2 不一致(黄) 3 缺失(红) 4 未启用(灰)
        public bool Hover = false;
        public RowView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = P.Card;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(P.Card);
            var r = new Rectangle(0, 1, Width - 1, Height - 3);
            if (Hover) U.FillRound(g, r, 7, P.CardHi);

            Color dot = State == 1 ? P.Ok : State == 2 ? P.Warn : State == 3 ? P.Err : P.Dim;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Color.FromArgb(48, dot))) g.FillEllipse(b, 12, Height / 2 - 7, 14, 14);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 15, Height / 2 - 4, 8, 8);

            var fTitle = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            var fPath = new Font("Consolas", 8.5f);
            var fVal = new Font("Consolas", 9f, FontStyle.Bold);

            int x = 36;
            int badgeW = 0;
            string badge = ValueText;
            if (!string.IsNullOrEmpty(badge)) badgeW = TextRenderer.MeasureText(g, badge, fVal).Width + 20;
            int textW = Width - x - badgeW - 24 - 20;

            TextRenderer.DrawText(g, U.Ellipsis(g, Title, fTitle, textW), fTitle,
                new Rectangle(x, Height / 2 - 19, textW, 18), State == 4 ? P.Dim : P.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, U.Ellipsis(g, PathText, fPath, textW), fPath,
                new Rectangle(x, Height / 2 + 1, textW, 16), P.Dim, TextFormatFlags.Left | TextFormatFlags.NoPadding);

            if (!string.IsNullOrEmpty(badge))
            {
                var br = new Rectangle(Width - badgeW - 16, Height / 2 - 12, badgeW, 24);
                Color bb = State == 1 ? Color.FromArgb(38, P.Ok) : State == 2 ? Color.FromArgb(38, P.Warn) : State == 3 ? Color.FromArgb(38, P.Err) : Color.FromArgb(24, 0x30, 0x3B, 0x4B);
                U.FillRound(g, br, 6, bb);
                TextRenderer.DrawText(g, badge, fVal, br, dot, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            fTitle.Dispose(); fPath.Dispose(); fVal.Dispose();
        }
    }

    class MainForm : Form
    {
        const string APP = "PBE 语言切换器";
        const string VER = "1.0";

        readonly List<RowView> rows = new List<RowView>();
        LangPicker combo;
        DarkCheck chkLive, chkClose, chkLaunch, chkLock;
        RoundButton btnApply, btnRestore, btnRefresh, btnOpen, btnLog, btnUnlock;
        RichTextBox log;
        Label lblTargetHint;
        Form advHost;
        LogHost logHost;
        Panel content;
        Label badge;
        RoundButton advBtn;
        bool embedded;

        public MainForm()
        {
            Text = APP;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(900, 288);
            BackColor = P.Bg;
            Font = new Font("Microsoft YaHei UI", 9f);
            DoubleBuffered = true;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildTitleBar();
            BuildLangCard();
            BuildRows();
            BuildButtons();
            BuildLog();

            BuildContentHost();

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            Shown += (s, e) => { Refresh_(); Append("程序已启动。纯本地操作，不联网、不驻留、不写注册表。", P.Ok); };

            // 独立运行时自己负责 DPI/小屏缩放；被外壳嵌入时由外壳统一缩放，别再动尺寸
            Load += (s, e) => { if (!embedded) PbeUi.Scale.Apply(this, 900, 288); };
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
        }

        // ---------- 顶栏 ----------
        Panel titleBar;
        Label btnClose, btnMin;

        // 被合并外壳嵌入时，关窗/最小化由外壳统一负责，这里把自绘按钮收掉
        public void SetEmbedded(bool emb)
        {
            embedded = emb;
            if (btnClose != null) btnClose.Visible = !emb;
            if (btnMin != null) btnMin.Visible = !emb;
            if (badge != null) badge.Visible = !emb;
            if (advBtn != null) advBtn.Visible = !emb;
            if (titleBar != null) titleBar.Visible = !emb;
            if (content == null) return;
            content.Top = emb ? 0 : 68;
            ClientSize = new Size(900, emb ? 220 : 288);
        }

        // 单页布局：所有内容放进 content，嵌入外壳时把标题条腾出来
        void BuildContentHost()
        {
            content = new Panel();
            content.Bounds = new Rectangle(0, 68, 900, 220);
            content.BackColor = P.Bg;
            Controls.Add(content);

            var moves = new List<Control>();
            foreach (Control c in Controls) if (c != titleBar && c != content && c != advBtn) moves.Add(c);
            foreach (var c in moves) { Controls.Remove(c); content.Controls.Add(c); }
            SetEmbedded(false);
        }

        // 把四个开关交给统一的高级设置窗（合并版只有一个入口）
        public int MountAdvanced(Control host)
        {
            // 高级窗口被真正关闭（Alt+F4、Esc 之类不走 UserClosing）时会连带 Dispose 这些开关，
            // 之后再打开高级设置，这里必须能重建，否则会抛「无法访问已释放的对象」。
            if (chkLive == null || chkLive.IsDisposed) chkLive = NewAdvCheck("同时处理正式服清单", true, true);
            if (chkClose == null || chkClose.IsDisposed) chkClose = NewAdvCheck("应用前关闭客户端", true, false);
            if (chkLock == null || chkLock.IsDisposed) chkLock = NewAdvCheck("应用后锁定只读（防覆写）", true, false);
            if (chkLaunch == null || chkLaunch.IsDisposed) chkLaunch = NewAdvCheck("应用后启动客户端", true, false);

            Control[] arr = new Control[] { chkLive, chkClose, chkLock, chkLaunch };
            int n = 0;
            foreach (Control c in arr)
            {
                if (c == null) continue;
                host.Controls.Add(c);
                c.Location = new Point(18, 40 + n * 28);
                c.Width = 420;
                c.Height = 24;
                c.BackColor = P.Card;
                n++;
            }
            return 40 + n * 28;
        }

        DarkCheck NewAdvCheck(string text, bool def, bool bindRefresh)
        {
            var c = new DarkCheck { Text = text, BackColor = P.Bg, Checked = def, Width = 420, Height = 24 };
            if (bindRefresh) c.CheckedChanged += (s, e) => Refresh_();
            return c;
        }

        public void OpenAdv()
        {
            try { advHost.Show(); advHost.BringToFront(); } catch (ObjectDisposedException) { }
        }

        public void OpenLog()
        {
#if LOCALE
            EnsureLog();
            logHost.Show();
            logHost.BringToFront();
#else
            PbeToolkit.LogHub.ShowHost();
#endif
        }
        void BuildTitleBar()
        {
            titleBar = new Panel { Bounds = new Rectangle(0, 0, 900, 68), BackColor = P.Bg };
            titleBar.MouseDown += DragMove;
            Controls.Add(titleBar);

            var logo = new Panel { Bounds = new Rectangle(24, 18, 32, 32), BackColor = P.Bg };
            logo.Paint += (s, e) =>
            {
                var g = e.Graphics;
                U.FillRound(g, new Rectangle(0, 0, 31, 31), 8, P.Accent);
                TextRenderer.DrawText(g, "语", new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                    new Rectangle(0, 0, 31, 31), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            logo.MouseDown += DragMove;
            titleBar.Controls.Add(logo);

            var t = new Label
            {
                Text = APP,
                Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold),
                ForeColor = P.Text,
                AutoSize = false,
                Bounds = new Rectangle(68, 8, 380, 30),
                BackColor = Color.Transparent
            };
            t.MouseDown += DragMove;
            titleBar.Controls.Add(t);

            var st = new Label
            {
                Text = "独立运行 · 不常驻 · 无服务 · 无开机自启 · 仅改配置文件",
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = P.Dim,
                AutoSize = false,
                Bounds = new Rectangle(68, 40, 520, 18),
                BackColor = Color.Transparent
            };
            st.MouseDown += DragMove;
            titleBar.Controls.Add(st);

            btnClose = new Label
            {
                Text = "✕", Font = new Font("Segoe UI", 11f), ForeColor = P.Sub,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(858, 16, 30, 30), BackColor = Color.Transparent
            };
            btnClose.MouseEnter += (s, e) => { btnClose.ForeColor = P.Err; btnClose.BackColor = Color.FromArgb(0x2A, 0x16, 0x18); };
            btnClose.MouseLeave += (s, e) => { btnClose.ForeColor = P.Sub; btnClose.BackColor = Color.Transparent; };
            btnClose.Click += (s, e) => Close();
            titleBar.Controls.Add(btnClose);

            btnMin = new Label
            {
                Text = "—", Font = new Font("Segoe UI", 11f), ForeColor = P.Sub,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(824, 16, 30, 30), BackColor = Color.Transparent
            };
            btnMin.MouseEnter += (s, e) => { btnMin.ForeColor = P.Text; btnMin.BackColor = P.CardHi; };
            btnMin.MouseLeave += (s, e) => { btnMin.ForeColor = P.Sub; btnMin.BackColor = Color.Transparent; };
            btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;
            titleBar.Controls.Add(btnMin);

            bool admin = IsAdmin();
            badge = new Label
            {
                Text = admin ? "管理员" : "受限权限",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = admin ? P.Ok : P.Warn,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Bounds = new Rectangle(620, 22, 116, 20)
            };
            titleBar.Controls.Add(badge);
        }

        void DragMove(object s, MouseEventArgs e) { }

        public static bool IsAdmin()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                var pr = new System.Security.Principal.WindowsPrincipal(id);
                return pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84) // WM_NCHITTEST：顶栏空白区当标题栏拖动
            {
                long lp = m.LParam.ToInt64();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                var p = PointToClient(new Point(sx, sy));
                if (p.Y >= 0 && p.Y < 62 && p.X > 4 && p.X < 810)
                    m.Result = (IntPtr)2; // HTCAPTION
            }
        }

        // ---------- 语言卡片 ----------
        void BuildLangCard()
        {
            var card = new Card { Bounds = new Rectangle(24, 0, 392, 186) };
            Controls.Add(card);

            var h = new Label
            {
                Text = "语言与目录", Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = P.Text, Bounds = new Rectangle(18, 10, 160, 20), BackColor = P.Card
            };
            card.Controls.Add(h);

            combo = new LangPicker(new string[] { "zh_CN", "zh_TW", "zh_MY", "en_US", "ko_KR", "ja_JP" });
            combo.Bounds = new Rectangle(18, 34, 178, 32);
            combo.Value = "zh_CN";
            combo.ValueChanged += (s, e) => { UpdateHint(); Refresh_(); };
            card.Controls.Add(combo);

            lblTargetHint = new Label
            {
                Text = "",
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = P.Dim,
                AutoSize = false,
                Bounds = new Rectangle(204, 32, 176, 54),
                BackColor = P.Card
            };
            card.Controls.Add(lblTargetHint);

            var pbe = new Label
            {
                Text = "", Font = new Font("Consolas", 8.5f), ForeColor = P.Dim,
                Bounds = new Rectangle(18, 80, 358, 34), BackColor = P.Card, Name = "lblPbe"
            };
            card.Controls.Add(pbe);

            var btnRedetect = new RoundButton
            {
                Text = "检测 PBE 路径", Surface = P.Card, Bounds = new Rectangle(18, 124, 132, 30),
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnRedetect.Click += (s, e) =>
            {
                Discover(true);
                foreach (var line in pd.Trace) Append(line, P.Sub);
                Refresh_();
                Append(pbeRoot == null ? "仍未找到 PBE 目录，请用【指定目录】手动选择。" : "检测完成：" + pbeRoot, pbeRoot == null ? P.Warn : P.Ok);
            };
            card.Controls.Add(btnRedetect);

            var btnPick = new RoundButton
            {
                Text = "指定 PBE 目录", Surface = P.Card, Bounds = new Rectangle(156, 124, 132, 30),
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            btnPick.Click += (s, e) => PickDir();
            card.Controls.Add(btnPick);
        }
        void PickDir()
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择 PBE 的安装目录（应包含 LeagueClient.exe 或 Config 文件夹）";
                fbd.ShowNewFolderButton = false;
                if (pbeRoot != null) fbd.SelectedPath = pbeRoot;
                if (fbd.ShowDialog(this) != DialogResult.OK) return;

                string d = fbd.SelectedPath;
                if (!PathDetector.IsPbeDir(d))
                {
                    var r = MessageBox.Show(
                        "该目录里没找到 LeagueClient.exe、LeagueClientUx.exe 或 Config\\LeagueClientSettings.yaml。\n\n" +
                        "选中的是：\n" + d + "\n\n仍要保存这个路径吗？",
                        APP, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) return;
                }

                PathDetector.SaveOverride(d);
                Discover(true);
                Refresh_();
                Append("已手动指定 PBE 目录：" + d + (Directory.Exists(d) ? "" : "（注意：该目录当前不存在）"), P.Ok);
            }
        }

        void UpdateHint()
        {
            string lang = combo.Value;
            if (lang == "zh_CN")
                lblTargetHint.Text = "写入 zh_CN，PBE 自带官方简中资源，重启客户端即显示中文。";
            else if (lang == "en_US")
                lblTargetHint.Text = "恢复英文，PBE 默认语言，可用于排查显示异常。";
            else
                lblTargetHint.Text = "写入 " + lang + "，仅当该语言在可用列表内才稳定生效。";
        }

        // ---------- 配置文件行 ----------
        void BuildRows()
        {
            var card = new Card { Bounds = new Rectangle(424, 0, 452, 186) };
            Controls.Add(card);

            var h = new Label
            {
                Text = "配置文件状态", Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = P.Text, Bounds = new Rectangle(18, 10, 160, 20), BackColor = P.Card
            };
            card.Controls.Add(h);

            var tip = new Label
            {
                Text = "点任意一行可在资源管理器中定位",
                Font = new Font("Microsoft YaHei UI", 8.5f), ForeColor = P.Dim,
                Bounds = new Rectangle(180, 12, 260, 18), BackColor = P.Card
            };
            card.Controls.Add(tip);

            string[] titles = { "PBE 产品清单", "Riot Client 全局配置", "PBE 客户端配置 (LCU)", "正式服产品清单" };
            for (int i = 0; i < 4; i++)
            {
                var rv = new RowView { Bounds = new Rectangle(12, 32 + i * 38, 428, 38) };
                int idx = i;
                rv.Click += (s, e) => RevealFile(idx);
                card.Controls.Add(rv);
                rows.Add(rv);
            }
        }
        // ---------- 按钮 ----------
        void BuildButtons()
        {
            btnApply = new RoundButton { Text = "应用语言设置", Primary = true, Bounds = new Rectangle(24, 192, 160, 32) };
            btnApply.Click += (s, e) => Apply();

            btnRestore = new RoundButton { Text = "从备份还原", Danger = true, Bounds = new Rectangle(192, 192, 128, 32) };
            btnRestore.Click += (s, e) => Restore();

            btnUnlock = new RoundButton { Text = "解除只读锁定", Bounds = new Rectangle(328, 192, 128, 32) };
            btnUnlock.Click += (s, e) => UnlockAll(true);

            btnRefresh = new RoundButton { Text = "刷新状态", Bounds = new Rectangle(464, 192, 116, 32) };
            btnRefresh.Click += (s, e) => { Refresh_(); Append("已刷新状态。", P.Sub); };

            btnOpen = new RoundButton { Text = "打开 PBE 目录", Bounds = new Rectangle(588, 192, 120, 32) };
            btnOpen.Click += (s, e) => OpenDir(pbeRoot);

            btnLog = new RoundButton { Text = "读取客户端实际语言", Bounds = new Rectangle(716, 192, 160, 32) };
            btnLog.Click += (s, e) => ReadClientLocale();

            Controls.Add(btnApply); Controls.Add(btnRestore); Controls.Add(btnUnlock);
            Controls.Add(btnRefresh); Controls.Add(btnOpen); Controls.Add(btnLog);
        }

        // ---------- 高级 / 日志 ----------
        // 主界面不常驻日志区：日志和少用的开关收进「高级」菜单背后的独立小窗
        void BuildLog()
        {
            logHost = new LogHost("运行日志 · PBE 语言切换器");
            log = logHost.Log;

            advHost = new Form();
            advHost.Text = "高级设置 · 语言切换";
            advHost.ClientSize = new Size(440, 236);
            advHost.Load += (s, e) => PbeUi.Scale.Apply(advHost, 440, 236);
            advHost.BackColor = P.Bg;
            advHost.ForeColor = P.Text;
            advHost.Font = new Font("Microsoft YaHei UI", 9f);
            advHost.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            advHost.MaximizeBox = false;
            advHost.MinimizeBox = false;
            advHost.ShowInTaskbar = false;
            advHost.StartPosition = FormStartPosition.CenterScreen;
            advHost.FormClosing += (s, e) =>
            {
                if (e.CloseReason != CloseReason.ApplicationExitCall && e.CloseReason != CloseReason.WindowsShutDown) { e.Cancel = true; ((Form)s).Hide(); }
            };


            chkLive = new DarkCheck { Text = "同时处理正式服清单", Bounds = new Rectangle(18, 42, 220, 24), BackColor = P.Bg, Checked = true };
            chkLive.CheckedChanged += (s, e) => Refresh_();
            advHost.Controls.Add(chkLive);

            chkClose = new DarkCheck { Text = "应用前关闭客户端", Bounds = new Rectangle(18, 72, 220, 24), BackColor = P.Bg, Checked = true };
            advHost.Controls.Add(chkClose);

            chkLock = new DarkCheck { Text = "应用后锁定只读（防覆写）", Bounds = new Rectangle(18, 102, 260, 24), BackColor = P.Bg, Checked = true };
            advHost.Controls.Add(chkLock);

            chkLaunch = new DarkCheck { Text = "应用后启动客户端", Bounds = new Rectangle(18, 132, 220, 24), BackColor = P.Bg, Checked = true };
            advHost.Controls.Add(chkLaunch);

            advBtn = new RoundButton
            {
                Text = "高级 ▾", Surface = P.Bg, Bounds = new Rectangle(770, 26, 106, 30),
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            advBtn.Click += (s, e) => ShowAdvMenu(advBtn);
            Controls.Add(advBtn);
            advBtn.BringToFront();
        }

        void ShowAdvMenu(Control anchor)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
            m.BackColor = P.CardHi;
            m.ForeColor = P.Text;
            m.ShowImageMargin = false;
            m.Font = new Font("Microsoft YaHei UI", 9f);

            ToolStripMenuItem a = new ToolStripMenuItem("高级设置");
            a.ForeColor = P.Text; a.BackColor = P.CardHi;
            a.Click += (s, e) =>
            {
                try { advHost.Show(); advHost.BringToFront(); } catch (ObjectDisposedException) { }
            };
            m.Items.Add(a);

            ToolStripMenuItem b = new ToolStripMenuItem("运行日志");
            b.ForeColor = P.Text; b.BackColor = P.CardHi;
            b.Click += (s, e) => OpenLog();
            m.Items.Add(b);

            m.Show(anchor, new Point(0, anchor.Height + 2));
        }
        void Append(string msg, Color c)
        {
#if !LOCALE
            PbeToolkit.LogHub.Write("语言", msg, c);
            return;
#endif
            EnsureLog();
            if (log == null) return;
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = P.Dim;
            log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] ");
            log.SelectionColor = c;
            log.AppendText(msg + "\n");
            log.SelectionStart = log.TextLength;
            log.ScrollToCaret();
            // 每 8 条存一次快照：逐条序列化整个富文本，日志一长就会越写越慢
            if (++sinceSave >= 8)
            {
                sinceSave = 0;
                try { logRtf = log.Rtf; } catch { }
            }
        }

        string logRtf;
        int sinceSave;

        void EnsureLog()
        {
            if (logHost != null && !logHost.IsDisposed && log != null && !log.IsDisposed) return;
            logHost = new LogHost("运行日志 · PBE 语言切换器");
            log = logHost.Log;
            if (!string.IsNullOrEmpty(logRtf))
            {
                try { log.Rtf = logRtf; } catch { }
            }
        }

        // ---------- 路径发现 ----------
        readonly PathDetector pd = new PathDetector();

        string pbeRoot { get { return pd.PbeRoot; } }
        string rcRoot { get { return pd.RiotClientRoot; } }
        string PbeProductFile { get { return pd.PbeProductFile; } }
        string LiveProductFile { get { return pd.LiveProductFile; } }
        string RcConfigFile { get { return pd.RcConfig; } }
        string LcuFile { get { return pd.LcuFile; } }

        static readonly Regex ReLocale = new Regex(@"^(\s*locale\s*:\s*)(.*)$", RegexOptions.Multiline);
        static readonly Regex ReKey = new Regex(@"^\s*locale\s*:\s*""?([^""\r\n]*)""?\s*$", RegexOptions.Multiline);

        static Encoding ReadEnc(string path, out bool bom)
        {
            var b = File.ReadAllBytes(path);
            bom = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
            return new UTF8Encoding(false);
        }

        string ReadAllSmart(string path)
        {
            bool bom;
            var enc = ReadEnc(path, out bom);
            string s = File.ReadAllText(path, enc);
            if (bom && s.Length > 0 && s[0] == '\uFEFF') s = s.Substring(1);
            return s;
        }

        void WriteAllSmart(string path, string text)
        {
            bool bom;
            ReadEnc(path, out bom);
            File.WriteAllText(path, text, new UTF8Encoding(bom));
        }

        List<string> GetLocales(string path)
        {
            var res = new List<string>();
            if (path == null || !File.Exists(path)) return res;
            try
            {
                string s = ReadAllSmart(path);
                foreach (Match m in ReKey.Matches(s))
                {
                    string v = m.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(v)) res.Add(v);
                }
            }
            catch { }
            return res;
        }

        void Discover()
        {
            Discover(false);
        }

        DateTime lastDetect = DateTime.MinValue;

        // 探测要枚举各盘目录，连点「刷新状态」时没必要每次都全盘重扫
        void Discover(bool force)
        {
            if (!force && (DateTime.Now - lastDetect).TotalSeconds < 2.0) return;
            pd.Detect();
            lastDetect = DateTime.Now;
        }

        // ---------- 刷新 ----------
        void Refresh_()
        {
            string lang = combo.Value;
            Discover();

            var found = FindLabel(Controls);

            string text0 = pbeRoot == null
                ? "未检测到 PBE 目录 · 点右侧【指定目录】手动选择，或先启动一次客户端让系统写入元数据"
                : "PBE：" + pbeRoot + "\r\n来源：" + pd.PbeSource;
            if (found != null) found.Text = text0;

            SetRow(0, "PBE 产品清单", @"Metadata\league_of_legends.pbe\league_of_legends.pbe.product_settings.yaml", PbeProductFile, lang, true);
            SetRow(1, "Riot Client 全局配置", @"Riot Client\Config\RiotClientSettings.yaml", RcConfigFile, lang, true);
            SetRow(2, "PBE 客户端配置 (LCU)", @"Config\LeagueClientSettings.yaml", LcuFile, lang, pbeRoot != null);
            SetRow(3, "正式服产品清单（可选）", @"Metadata\league_of_legends.live\league_of_legends.live.product_settings.yaml", LiveProductFile, lang, chkLive.Checked);

            if (btnApply != null) btnApply.Enabled = pbeRoot != null || File.Exists(LiveProductFile);
        }

        Label FindLabel(Control.ControlCollection cs)
        {
            foreach (Control c in cs)
            {
                var l = c as Label;
                if (l != null && l.Name == "lblPbe") return l;
                if (c.Controls.Count > 0)
                {
                    var inner = FindLabel(c.Controls);
                    if (inner != null) return inner;
                }
            }
            return null;
        }

        void SetRow(int i, string title, string shortPath, string fullPath, string lang, bool enabled)
        {
            var rv = rows[i];
            rv.Title = title;
            rv.Tag = fullPath;

            bool exists = fullPath != null && File.Exists(fullPath);
            bool ro = exists && IsReadOnly(fullPath);
            rv.PathText = (ro ? "[只读] " : "") + shortPath;

            if (!enabled) { rv.ValueText = "未启用"; rv.State = 4; rv.Invalidate(); return; }
            if (!exists) { rv.ValueText = "缺失"; rv.State = 3; rv.Invalidate(); return; }

            var vals = GetLocales(fullPath);
            if (vals.Count == 0) { rv.ValueText = "无 locale"; rv.State = 2; rv.Invalidate(); return; }

            bool allMatch = vals.All(v => string.Equals(v, lang, StringComparison.OrdinalIgnoreCase));
            rv.ValueText = string.Join(" / ", vals.Distinct().ToArray());
            rv.State = allMatch ? 1 : 2;
            rv.Invalidate();
        }

        // ---------- 应用 ----------
        void Apply()
        {
            string lang = combo.Value;
            if (pbeRoot == null && !File.Exists(LiveProductFile))
            {
                Append("未检测到 PBE 安装目录，也没有可用配置，已中止。请点【指定目录】手动选择 PBE 目录。", P.Err);
                return;
            }

            var procs = ClientProcesses();
            if (procs.Count > 0)
            {
                if (!chkClose.Checked)
                {
                    var r = MessageBox.Show(
                        "检测到客户端正在运行（" + string.Join("、", procs.ToArray()) + "）。\n\n" +
                        "客户端运行时会实时回写配置，直接修改会被覆盖。\n是否关闭这些进程后继续？",
                        APP, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) { Append("用户取消：客户端在运行，未做修改。", P.Warn); return; }
                }
                KillClients(procs);
            }

            Discover();
            int changed = 0, skipped = 0;
            var targets = new List<KeyValuePair<string, string>>();
            targets.Add(new KeyValuePair<string, string>("PBE 产品清单", PbeProductFile));
            targets.Add(new KeyValuePair<string, string>("Riot Client 全局", RcConfigFile));
            if (LcuFile != null) targets.Add(new KeyValuePair<string, string>("PBE 客户端 (LCU)", LcuFile));
            if (chkLive.Checked) targets.Add(new KeyValuePair<string, string>("正式服产品清单", LiveProductFile));

            foreach (var t in targets)
            {
                if (!File.Exists(t.Value)) { Append("跳过（文件不存在）：" + t.Key, P.Warn); skipped++; continue; }
                if (!CanWrite(t.Value))
                {
                    Append("权限不足：" + t.Key + " 受系统保护，需以管理员身份运行本程序。", P.Err);
                    skipped++; continue;
                }
                try
                {
                    var before = GetLocales(t.Value);
                    int n = RewriteLocale(t.Value, lang);
                    var after = GetLocales(t.Value);
                    if (n == 0) { Append("未命中 locale 字段：" + t.Key, P.Warn); skipped++; continue; }
                    Append(t.Key + "  locale " + string.Join("/", before.ToArray()) + " → " + string.Join("/", after.ToArray()), P.Ok);
                    changed++;
                }
                catch (Exception ex) { Append("写入失败 " + t.Key + "：" + ex.Message, P.Err); skipped++; }
            }

            Append("完成：成功 " + changed + " 项，跳过 " + skipped + " 项。目标语言 " + lang + "。", changed > 0 ? P.Ok : P.Warn);

            if (chkLock.Checked && changed > 0)
                LockFiles(targets.ConvertAll(x => x.Value), true);

            Refresh_();

            if (chkLaunch.Checked) LaunchClient();
        }

        // ---------- 只读锁定 ----------
        void LockFiles(List<string> paths, bool announce)
        {
            int locked = 0;
            foreach (var p in paths)
            {
                if (p == null || !File.Exists(p)) continue;
                if (IsReadOnly(p)) { locked++; continue; }
                try
                {
                    SetReadOnly(p, true);
                    if (IsReadOnly(p)) locked++;
                    if (announce) Append("已锁定只读：" + Path.GetFileName(p), P.Ok);
                }
                catch (UnauthorizedAccessException) { Append("锁定失败（需管理员权限）：" + Path.GetFileName(p), P.Err); }
                catch (Exception ex) { Append("锁定失败 " + Path.GetFileName(p) + "：" + ex.Message, P.Err); }
            }
            if (announce) Append("只读锁定完成，共 " + locked + " 个文件。客户端将无法覆写这些配置；若客户端提示“设置无法保存”，点【解除只读锁定】即可。", P.Ok);
        }

        void UnlockAll(bool announce)
        {
            Discover();
            var paths = new List<string> { PbeProductFile, LiveProductFile, RcConfigFile };
            if (LcuFile != null) paths.Add(LcuFile);
            int n = 0;
            foreach (var p in paths)
            {
                if (p == null || !File.Exists(p)) continue;
                if (!IsReadOnly(p)) continue;
                SetReadOnly(p, false);
                if (!IsReadOnly(p)) { n++; if (announce) Append("已解除只读：" + Path.GetFileName(p), P.Ok); }
                else if (announce) Append("解除失败：" + Path.GetFileName(p), P.Err);
            }
            // 备份文件也一并解锁，否则还原时可能被挡
            foreach (var p in paths)
            {
                if (p == null) continue;
                string bak = p + ".pbel10n.bak";
                if (File.Exists(bak) && IsReadOnly(bak)) SetReadOnly(bak, false);
            }
            if (announce)
            {
                if (n == 0) Append("当前没有处于只读锁定的配置文件。", P.Sub);
                else Append("已解除 " + n + " 个文件的只读锁定。", P.Ok);
            }
            Refresh_();
        }

        int RewriteLocale(string path, string lang)
        {
            Backup(path);
            string s = ReadAllSmart(path);
            int hits = 0;
            string outp = ReLocale.Replace(s, m =>
            {
                hits++;
                return m.Groups[1].Value + "\"" + lang + "\"";
            });
            if (hits > 0)
            {
                bool ro = IsReadOnly(path);
                if (ro) SetReadOnly(path, false);
                try { WriteAllSmart(path, outp); }
                finally { if (ro) SetReadOnly(path, true); }
            }
            return hits;
        }

        static bool IsReadOnly(string p)
        {
            try { return (File.GetAttributes(p) & FileAttributes.ReadOnly) != 0; }
            catch { return false; }
        }

        static void SetReadOnly(string p, bool ro)
        {
            try
            {
                var a = File.GetAttributes(p);
                a = ro ? (a | FileAttributes.ReadOnly) : (a & ~FileAttributes.ReadOnly);
                File.SetAttributes(p, a);
            }
            catch { }
        }

        static bool CanWrite(string p)
        {
            try
            {
                bool ro = IsReadOnly(p);
                if (ro) { SetReadOnly(p, false); }
                bool ok = true;
                try { using (var fs = new FileStream(p, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { } }
                catch { ok = false; }
                if (ro) SetReadOnly(p, true);
                return ok;
            }
            catch { return false; }
        }

        readonly Regex ReKeyOnly = new Regex(@"^(\s*)locale(\s*:\s*)(.*)$", RegexOptions.Multiline | RegexOptions.Compiled);

        void Backup(string path)
        {
            string bak = path + ".pbel10n.bak";
            if (File.Exists(bak)) { Append("已有原始备份，保持不动：" + Path.GetFileName(bak), P.Dim); return; }
            File.Copy(path, bak, false);
            Append("已备份 " + Path.GetFileName(path) + " → .pbel10n.bak", P.Sub);
        }

        // ---------- 还原 ----------
        void Restore()
        {
            var files = new List<string> { PbeProductFile, RcConfigFile, LiveProductFile };
            if (LcuFile != null) files.Add(LcuFile);

            int n = 0;
            var procs = ClientProcesses();
            if (procs.Count > 0) KillClients(procs);

            // 还原前先解锁，否则只读文件会被挡住
            UnlockAll(false);

            foreach (var f in files)
            {
                string bak = f + ".pbel10n.bak";
                if (!File.Exists(bak)) continue;
                try
                {
                    bool ro = IsReadOnly(f);
                    if (ro) SetReadOnly(f, false);
                    File.Copy(bak, f, true);
                    if (ro) SetReadOnly(f, true);
                    Append("已还原 " + Path.GetFileName(f), P.Ok);
                    n++;
                }
                catch (UnauthorizedAccessException) { Append("权限不足，无法还原 " + Path.GetFileName(f) + "（需管理员权限）", P.Err); }
                catch (Exception ex) { Append("还原失败 " + Path.GetFileName(f) + "：" + ex.Message, P.Err); }
            }

            if (n == 0) Append("没有找到本工具的备份文件（*.pbel10n.bak），无可还原内容。", P.Warn);
            else Append("还原完成，共 " + n + " 个文件。备份文件保留在同目录，可手动删除。", P.Ok);
            Refresh_();
        }

        // ---------- 进程 ----------
        List<string> ClientProcesses()
        {
            var names = new[] { "Riot Client", "LeagueClientUx", "LeagueClient" };
            var res = new List<string>();
            foreach (var n in names)
            {
                try { var ps = Process.GetProcessesByName(n); foreach (var p in ps) { res.Add(n); p.Dispose(); } }
                catch { }
            }
            return res.Distinct().ToList();
        }

        void KillClients(List<string> names)
        {
            foreach (var n in names)
            {
                foreach (var p in Process.GetProcessesByName(n))
                {
                    try
                    {
                        p.Kill();
                        Append("已终止进程 " + n + " (PID " + p.Id + ")", P.Warn);
                        p.WaitForExit(3000);
                    }
                    catch (Exception ex) { Append("终止失败 " + n + "：" + ex.Message, P.Err); }
                    finally { p.Dispose(); }
                }
            }
            System.Threading.Thread.Sleep(600);
        }

        void LaunchClient()
        {
            if (rcRoot == null) { Append("未找到 Riot Client 目录，跳过启动。", P.Warn); return; }
            string exe = Path.Combine(rcRoot, "Riot Client.exe");
            if (!File.Exists(exe)) { Append("未找到 Riot Client.exe，跳过启动。", P.Warn); return; }
            try
            {
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = rcRoot });
                Append("已启动 Riot Client：" + exe, P.Ok);
            }
            catch (Exception ex) { Append("启动失败：" + ex.Message, P.Err); }
        }

        // ---------- 客户端实际语言 ----------
        void ReadClientLocale()
        {
            if (pbeRoot == null) { Append("未找到 PBE 目录，无法读取日志。", P.Err); return; }
            string logDir = Path.Combine(pbeRoot, @"Logs\LeagueClient Logs");
            if (!Directory.Exists(logDir)) { Append("日志目录不存在：" + logDir, P.Warn); return; }

            var files = new DirectoryInfo(logDir).GetFiles("*.log")
                .OrderByDescending(f => f.LastWriteTime).Take(6).ToList();
            bool any = false;
            foreach (var fi in files)
            {
                try
                {
                    string txt = TailText(fi.FullName, 400 * 1024);
                    var ms = Regex.Matches(txt, @"(Locale command line override:\s*'([^']*)'|Using\s+(\w+)\s+as player locale)");
                    for (int i = Math.Max(0, ms.Count - 2); i < ms.Count; i++)
                    {
                        var m = ms[i];
                        string v = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                        Append("客户端日志：" + fi.Name + " → " + v, P.Ok);
                        any = true;
                    }
                }
                catch { }
            }
            if (!any) Append("日志中暂未找到语言记录（客户端可能很久未启动，或日志已轮转）。", P.Warn);
        }

        static string TailText(string path, int bytes)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long len = fs.Length;
                long start = Math.Max(0, len - bytes);
                fs.Seek(start, SeekOrigin.Begin);
                var buf = new byte[len - start];
                int read = fs.Read(buf, 0, buf.Length);
                return Encoding.UTF8.GetString(buf, 0, read);
            }
        }

        // ---------- 杂项 ----------
        void RevealFile(int idx)
        {
            var rv = rows[idx];
            string p = rv.Tag as string;
            if (p == null || !File.Exists(p)) { Append("文件不存在，无法定位。", P.Warn); return; }
            try { Process.Start("explorer.exe", "/select,\"" + p + "\""); } catch { }
        }

        void OpenDir(string dir)
        {
            if (dir == null || !Directory.Exists(dir)) { Append("目录不存在。", P.Warn); return; }
            try { Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(e.Exception.Message, "PBE 语言切换器 · 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    Exception ex = e.ExceptionObject as Exception;
                    MessageBox.Show("后台线程出错，程序即将关闭。\n\n" + (ex == null ? "未知异常" : ex.GetType().Name + "：" + ex.Message),
                        "PBE 语言切换器 · 未处理异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };

            // 最高权限由内嵌 manifest 的 requireAdministrator 保证（双击即弹 UAC 提权），
            // 此处不再做运行时自提升，避免 UAC 被策略拦截时出现反复重启。
            PbeUi.Scale.Init();
            Application.Run(new MainForm());
        }
    }
}