// UI 缩放的唯一入口：把一个按 96dpi 设计好的固定尺寸窗口，
// 按「当前系统 DPI」和「屏幕可用区域」一起算出一个缩放系数，再整体等比缩放。
//
// 为什么不用 WinForms 自带的 AutoScaleMode：
//   这套界面全是手写的绝对坐标，AutoScale 只在 InitializeComponent 时机生效，
//   动态挂上去的子窗口（三块功能带、高级窗、日志窗）拿不到缩放，容易一半大一半小。
//   统一在布局完成后做一次 Control.Scale，再接一遍字体，行为可控。
//
// 100% DPI（系数 1.0）时这里所有方法直接返回，界面与旧版完全一致，不可能引入回归。
using System;
using System.Drawing;
using System.Windows.Forms;

namespace PbeUi
{
    static class Scale
    {
        // 由 Init() 算出；1.0 表示不缩放
        public static float Factor = 1f;

        // 设计稿尺寸（含边框的粗略包围盒），用于判断屏幕放不放得下
        const float DesignW = 910f;
        const float DesignH = 706f;

        public static void Init()
        {
            float k = 1f;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    k = g.DpiX / 96f;
            }
            catch { k = 1f; }

            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                float byH = (wa.Height - 24f) / DesignH;
                float byW = (wa.Width - 24f) / DesignW;
                if (k > byH) k = byH;   // 老屏 / 任务栏占地方时往下压，别让窗口顶出屏幕
                if (k > byW) k = byW;
            }
            catch { }

            // 手动覆盖：设环境变量 PBE_UI_SCALE=1.25 就能固定启用某个缩放比，
            // 一是给「系统 DPI 没被正确识别」的机器兜底，二是方便用同一台机器验证别的比例。
            // 本程序带 requireAdministrator，提权启动的新会话拿不到父进程的临时环境变量，
            // 所以进程级读不到时再查「用户级 / 机器级」持久变量（setx PBE_UI_SCALE 1.25 可生效）。
            string forced = ReadScaleOverride();
            if (!string.IsNullOrEmpty(forced))
            {
                float fv;
                if (float.TryParse(forced.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out fv) && fv >= 0.5f && fv <= 3f)
                    k = fv;
            }

            if (k < 0.85f) k = 0.85f;   // 再小字就看不清了
            if (k > 2.00f) k = 2.00f;
            if (Math.Abs(k - 1f) < 0.03f) k = 1f;   // 100%（含 96~99dpi 抖动）按原样
            Factor = k;
        }

        // 进程级 → 用户级 → 机器级，依次找 PBE_UI_SCALE
        static string ReadScaleOverride()
        {
            string v = Environment.GetEnvironmentVariable("PBE_UI_SCALE");
            if (!string.IsNullOrEmpty(v)) return v;
            try
            {
                v = Environment.GetEnvironmentVariable("PBE_UI_SCALE", EnvironmentVariableTarget.User);
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch { }
            try
            {
                v = Environment.GetEnvironmentVariable("PBE_UI_SCALE", EnvironmentVariableTarget.Machine);
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch { }
            return null;
        }

        // 在窗体布局完成后调用一次。designW/H 是这份界面在 96dpi 下的客户区尺寸。
        public static void Apply(Form f, int designW, int designH)
        {
            if (f == null || Factor == 1f) return;
            float k = Factor;
            f.SuspendLayout();
            try
            {
                try { f.Font = new Font(f.Font.FontFamily, f.Font.Size * k, f.Font.Style, GraphicsUnit.Point); }
                catch { }
                ScaleFonts(f, k);
                f.Scale(new SizeF(k, k));
                f.ClientSize = new Size((int)Math.Round(designW * k), (int)Math.Round(designH * k));
            }
            finally
            {
                f.ResumeLayout(true);
            }
        }

        // 只缩放「自己设过字体」的控件：没设过的是继承父级，父级已经放大过一遍，
        // 再乘一次就会变成平方，字会撑爆格子。
        static void ScaleFonts(Control parent, float k)
        {
            Font pf = parent.Font;
            foreach (Control ch in parent.Controls)
            {
                try
                {
                    Font cf = ch.Font;
                    if (cf != null && !ReferenceEquals(cf, pf))
                        ch.Font = new Font(cf.FontFamily, cf.Size * k, cf.Style, GraphicsUnit.Point);
                }
                catch { }
                ScaleFonts(ch, k);
            }
        }
    }
}