// 版本资源：编译后体现在 exe 属性 -> 详细信息
// 版本号不写在这里，由 build.ps1 读 VERSION 生成 _ver.cs 一起编译
using System.Reflection;
using System.Runtime.InteropServices;

#if LOCALE
[assembly: AssemblyTitle("PBE 语言切换器")]
[assembly: AssemblyDescription("PBE 客户端语言切换工具。只改配置文件，不常驻、不联网、不写服务。")]
#elif FIXER
[assembly: AssemblyTitle("PBE 卡更新修复")]
[assembly: AssemblyDescription("PBE 卡更新修复工具。清理 lockfile 与残留实例，让客户端重新进入就绪状态。")]
#elif TOOLKIT_PRO
[assembly: AssemblyTitle("PBE 工具箱 Pro")]
[assembly: AssemblyDescription("PBE 工具箱（含下载器）：语言切换、卡更新修复、客户端下载与更新。")]
#else
[assembly: AssemblyTitle("PBE 工具箱")]
[assembly: AssemblyDescription("PBE 工具箱：语言切换与卡更新修复，两个页签，一个 exe。")]
#endif

[assembly: AssemblyProduct("PBE 工具箱")]
[assembly: AssemblyCompany("MeowwwwwwMeow")]
[assembly: AssemblyCopyright("Copyright (c) 2026 MeowwwwwwMeow. MIT License.")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]
[assembly: AssemblyConfiguration("Release")]
[assembly: ComVisible(false)]