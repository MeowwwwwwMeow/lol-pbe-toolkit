// PBE 工具箱 —— 统一运行日志
// 三块功能共用一个日志窗口：写入时按来源打前缀，关闭后再打开内容仍在。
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

        public static void Init()
        {
            TryEnsure();
        }

        public static void Write(string source, string text, Color c)
        {
            try
            {
                TryEnsure();
                if (box == null) return;
                if (box.InvokeRequired)
                {
                    try { box.BeginInvoke((MethodInvoker)delegate { Add(source, text, c); }); }
                    catch { }
                    return;
                }
                Add(source, text, c);
            }
            catch { }
        }

        public static void ShowHost()
        {
            TryEnsure();
            if (host == null) return;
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
                try { rtf = box.Rtf; } catch { }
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
                if (!string.IsNullOrEmpty(rtf))
                {
                    try { box.Rtf = rtf; } catch { }
                }
            }
            catch { }
        }
    }
}