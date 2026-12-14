// PBE 工具箱 —— 统一运行日志
// 三块功能共用一个日志窗口：写入时按来源打前缀，关闭后再打开内容仍在。
//
// 线程模型（v3.2.0 修正）：所有写入都先回到主窗口线程再落到 RichTextBox。
// 旧版依赖 box.InvokeRequired 判断，而日志窗口从未显示时 RichTextBox 还没有句柄，
// InvokeRequired 会返回 false，于是修复线程直接在工作线程上 AppendText，
// 把这个控件的句柄创建在了线程池线程上 —— 之后界面一打开日志就可能报
// 「无法访问已释放的对象。对象名: RichTextBox。」。现在统一用主窗口作锚点。
using System;
using System.Drawing;
using System.Windows.Forms;

namespace PbeToolkit
{
    static class LogHub
    {
        static PbeLocaleTool.LogHost host;
        static RichTextBox box;
        static string rtf;
        static Control anchor;      // 主窗口：用来把写入切回 UI 线程
        static int sinceSave;       // RTF 快照节流计数

        public static void Init()
        {
            TryEnsure();
        }

        // 外壳把主窗口交进来，日志就永远在正确的线程上写
        public static void Attach(Control uiAnchor)
        {
            anchor = uiAnchor;
            TryEnsure();
        }

        public static void Write(string source, string text, Color c)
        {
            try
            {
                if (anchor != null)
                {
                    if (anchor.IsDisposed) return;
                    if (anchor.InvokeRequired)
                    {
                        try { anchor.BeginInvoke((MethodInvoker)delegate { Write(source, text, c); }); }
                        catch { }
                        return;
                    }
                }
                else if (box != null && !box.IsDisposed && box.InvokeRequired)
                {
                    try { box.BeginInvoke((MethodInvoker)delegate { Write(source, text, c); }); }
                    catch { }
                    return;
                }

                TryEnsure();
                if (box == null || box.IsDisposed) return;
                Add(source, text, c);
            }
            catch { }
        }

        public static void ShowHost()
        {
            TryEnsure();
            if (host == null || host.IsDisposed) return;
            host.Show();
            host.BringToFront();
        }

        static void Add(string source, string text, Color c)
        {
            try
            {
                TryEnsure();
                if (box == null || box.IsDisposed) return;
                box.SelectionStart = box.TextLength;
                box.SelectionLength = 0;
                box.SelectionColor = Color.FromArgb(0x6B, 0x72, 0x80);
                box.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + source + "  ");
                box.SelectionColor = c;
                box.AppendText(text + "\r\n");
                box.SelectionColor = box.ForeColor;
                box.SelectionStart = box.TextLength;
                box.ScrollToCaret();
                // RTF 快照只用来在窗口被销毁后恢复内容，每 8 条存一次即可，
                // 逐条序列化整个富文本会让长日志越写越卡。
                if (++sinceSave >= 8)
                {
                    sinceSave = 0;
                    try { rtf = box.Rtf; } catch { }
                }
            }
            catch { }
        }

        static void TryEnsure()
        {
            if (host != null && !host.IsDisposed && box != null && !box.IsDisposed) return;
            try
            {
                host = new PbeLocaleTool.LogHost("运行日志 · PBE 工具箱");
                box = host.Log;
                sinceSave = 0;
                if (!string.IsNullOrEmpty(rtf))
                {
                    try { box.Rtf = rtf; } catch { }
                }
            }
            catch { }
        }
    }
}