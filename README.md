# LoL PBE Toolkit

面向《英雄联盟》测试服（PBE）客户端的 Windows 小工具集。全部是单文件、免安装的 C# WinForms 程序，不依赖任何第三方库，运行时只需要系统自带的 .NET Framework 4.8。

| 程序 | 解决的问题 | 体积 |
|---|---|---|
| **PBE 工具箱 / 工具箱 Pro** | 语言切换 + 卡更新修复 + 客户端下载更新，三块功能在同一页 | 约 100 / 112 KB |
| **PBE 语言切换器** | 客户端界面语言不是中文，想切回中文（或其他语言），且能一键还原 | 约 57 KB |
| **PBE 卡更新修复** | 客户端卡在"正在计算"、更新进度不动、或登录一直转圈 | 约 59 KB |

> 本项目为非官方工具，与 Riot Games 没有任何关联。仅供学习与个人使用，使用前请阅读文末的免责声明。

---

> ## 🚨 第一次双击会弹出「你要允许此应用对你的设备进行更改吗？」—— 点「是」
>
> **这不是病毒告警，也不是推广。** 程序内置 `requireAdministrator` 清单（源码里直接可见：`src/*/app.manifest`），Windows 因此在每次启动时强制确认一次。点「否」程序会直接退出，不会以半残状态继续跑。

**为什么非要管理员权限：**

- 语言切换器要改写客户端目录里的 `Config\LeagueClientSettings.yaml`，这个目录位于 `Program Files` 一类受保护位置，普通权限写不进去；
- 卡更新修复要结束 `RiotClientServices`、`Riot Client`、`LeagueClientUx` 等进程，并删除仍被句柄占着的 `Config\lockfile`，这两件事都必须提权。

**如果你不放心：**

1. Release 里的 exe 全部由 GitHub Actions 从本仓库源码现编，构建流程写在 `.github/workflows/release.yml`，产物与源码一一对应；
2. 你也可以本地跑一次 `build.ps1` 自己编一份，比对体积与行为；
3. 程序没有购买代码签名证书，所以文件属性里"数字签名"是空的、"未知发布者"是预期现象——**没有签名不等于有问题，只是没花钱买证书**。

Windows 11 上还可能多一层 SmartScreen：「Windows 已保护你的电脑」→ 点「更多信息」→「仍要运行」。同理，这是"无签名新程序"的默认拦截，不是查出了病毒。

---

> ## 🔐 下完先核对 SHA256，再双击
>
> 每个 Release 的说明底部都有一张 **SHA256 表**，由构建流程在编译完的当场算出、直接写进说明，不是手抄的。
>
> 核对方法（PowerShell）：
>
> ```powershell
> Get-FileHash .\PBE-Toolkit-v3.exe -Algorithm SHA256
> ```
>
> 把输出与 Release 页的 SHA256 表逐字比对：**一致 → 文件与本仓库 Actions 构建出来的完全相同；不一致 → 文件被别人动过，别运行。**
>
> 不想下二进制也可以：clone 本仓库后跑 `build.ps1`，源码只有 `src/` 下几个 `.cs` 文件，没有混淆、没有壳。

---

## 工具一览

### PBE 工具箱（v3，推荐）

单页界面，三块功能纵向排在同一页，不需要来回切页签：

- **语言切换**：选目标语种 → 应用前自动结束客户端 → 备份原配置 → 改写 `locale` → 重启并回读校验；
- **卡更新修复**：一键清进程 + 清 lockfile + 重启 + 等到真正就绪；
- **下载更新**：从官方源拉安装器、指定安装目录、装完直接启动客户端更新；
- **高级设置**：三块功能的开关集中在同一个窗口里，按功能分三张卡；
- **统一日志**：三块功能的运行记录汇到一个窗口，按来源标注。

`PBE工具箱.exe` 是不含下载模块的精简版，`PBE工具箱Pro.exe` 是完整版。两个都是单文件。

### PBE 语言切换器（v1 独立版）

只做语言切换，界面更小，适合只想改语言的人。

### PBE 卡更新修复（v1 独立版）

只做卡更新修复，适合只卡更新的情况。

---

## 下载

不想自己编译的话，直接去 [Releases](https://github.com/MeowwwwwwMeow/lol-pbe-toolkit/releases) 下载现成的 exe。每次修改 `VERSION` 文件，GitHub Actions 就会重新编译并发布一版，附件由本仓库源码构建而成。

---

## 一、语言切换

### 它做什么

把客户端界面语言改成你想要的语种，并在改动前把原始配置备份好，随时可以还原。

### 原理

客户端界面语言由配置文件 `Config/LeagueClientSettings.yaml` 中的 `locale` 字段决定。工具在客户端完全关闭后读写这个字段，流程是：

1. 结束正在运行的客户端进程（避免配置在退出时被覆盖）
2. 把原文件复制一份到备份目录
3. 改写 `locale:` 的值为目标语言（如 `zh_CN`、`en_US`）
4. 重启客户端

**不替换任何 `pak` / `wad` 资源文件，不注入进程，不改动游戏本体。**

### 特性

- **五级路径自动探测**：配置文件里登记的安装位置、常见盘符的标准路径、注册表、磁盘根目录扫描、运行中进程的映像路径，依次尝试。安装目录不固定也能找到。
- **改前备份，可一键还原**：备份文件保留在 `%LOCALAPPDATA%\PBELocaleTool\backup\`。
- **只读保护**：写入后可选把配置文件设为只读，防止客户端启动时把语言改回去。
- 界面实时显示目标文件路径与当前 `locale` 值，点配置行可直接在资源管理器中定位。

---

## 二、卡更新修复

### 它做什么

当客户端卡在更新或登录阶段时，清理掉残留的进程与锁文件，然后重新拉起客户端并确认它真的起来了。

### 背景：为什么会"卡更新"

Riot 客户端启动时会在 `Config\lockfile` 上做互斥。如果上一次的进程没有干净退出（崩溃、被强杀、多个实例并存），会出现这种情况：

- 新的启动器发现 lockfile 已被占用，于是把请求转交给那个"旧实例"就自己退出了；
- 而旧实例处于僵死状态，既不推进更新也不响应界面；
- 用户看到的就是"更新卡住"或"一直转圈"。

启动器日志里的典型表现是 `Result: 100` 加 `Unhandled post run action: 100`，然后两秒内自己退出——看起来一切正常，实际上什么都没做。

### 原理

按顺序做四件事，每一步都可能失败，所以每步都有校验：

1. **结束全部相关进程**，包括 `RiotClientServices`、`Riot Client`（Electron 各子进程）、`LeagueClient`、`LeagueClientUx`、`LeagueClientUxRender`、`RiotClientCrashHandler`、`RiotClientFoundation`、`League of Legends`。三轮循环：先发关闭窗口消息，再强制结束，最后复查到进程数归零。**不杀干净就清不掉锁文件，因为句柄还被占着。**
2. **清理锁文件**：`Config\lockfile`、`lockfile_`、`lockfile.bak`，以及 PBE 游戏目录下的 lockfile。失败重试六次，删除前先备份。
3. **重新启动客户端**：`RiotClientServices.exe --launch-product=league_of_legends --launch-patchline=pbe`。
4. **等待真正就绪**：轮询 lockfile 是否被重建、`LeagueClientUx` 是否出现，最长等 180 秒。**不就绪就如实报失败，不会假装成功。**

最后解析 LCU 端口做一次核验，并统计修复后的服务实例数——如果还有多个实例并存，会明确告诉你建议重启电脑。

### 特性

- **强制单实例**：工具自身用全局互斥量防止重复启动。
- **五级路径自动探测**，配合"手动指定路径"兜底。
- **全程日志**：写入 `%LOCALAPPDATA%\PBEFixer\logs\`，出问题可以直接看。
- **可选深度修复**（默认关闭）：`netsh winsock reset` + `ipconfig /flushdns`。仅在确认是网络栈问题时才需要，勾选后需重启系统才完全生效。
- 界面实时显示进程数与实例数，多实例并存会标红提示。

---

## 三、下载更新（仅工具箱 Pro）

- 安装目录默认取客户端当前实际所在的那一级（读注册表 / 配置文件 / 已装路径，取不到才退回默认值），不要求手填；
- 「检测下载源」探一下官方分发域名是否可达；
- 「下载安装器」从官方源拉当天的最新安装器，带进度与取消；
- 「开始安装」按主界面选的目录自动拼 `--installdir=` 参数，参数原文在「高级设置」里可改；
- 「检测本地安装」「启动并更新到最新」用于确认本地版本并直接拉起客户端更新。

---

## 系统要求

- Windows 10 / 11，64 位
- .NET Framework 4.8（Windows 10 1903 及以上、Windows 11 均自带，无需单独安装）
- 管理员权限（程序已内置提权清单，双击时点"是"，见文首说明）

## 界面缩放

界面按 96 dpi（100%）设计，启动时按系统缩放比例整体等比放大：125% → 1.25 倍，150% → 1.5 倍，最高 2 倍。同时会读屏幕**工作区**（已扣掉任务栏）算一个上限，1366×768 这类老屏就算系统设了 150%，也会压回 1.0，保证窗口不顶出屏幕、底部卡片不被任务栏切掉。

想手动固定一个比例（比如系统 DPI 识别不对、或老屏想再收一点）：

```powershell
setx PBE_UI_SCALE 1.25      # 写进用户环境变量，下次启动生效
setx PBE_UI_SCALE ""        # 取消
```

程序是提权启动的，父进程临时 `set` 的变量进不来，所以要用 `setx` 写到用户环境变量。

## 构建

仓库里只有源码，不含编译产物。编译需要 .NET Framework 自带的 `csc.exe`（所有 Windows 机器都有）。

### 一键构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

脚本按 `VERSION` 生成版本资源，然后依次编译四个目标：

| 目标 | 源码 | 产物 |
|---|---|---|
| 语言切换器 | `src/LocaleSwitcher/*.cs` | `PBE语言切换器.exe` |
| 卡更新修复 | `src/UpdateFixer/*.cs` | `PBE卡更新修复.exe` |
| 工具箱 | `src/Combined/PbeToolkit.cs` + `LogHub.cs` + 上面两套源码 | `PBE工具箱.exe` |
| 工具箱 Pro | 同上 + `Downloader.cs` | `PBE工具箱Pro.exe` |

产物输出到 `dist\`，同时写一份英文名副本（GitHub 会改写中文资产名，发布时用得上）。

### 手动构建

```powershell
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

# 语言切换器
& $csc /target:winexe /platform:anycpu /optimize+ `
  /win32manifest:src\LocaleSwitcher\app.manifest `
  /out:dist\PBE语言切换器.exe `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  src\LocaleSwitcher\PbeLocaleTool.cs src\LocaleSwitcher\PathDetector.cs

# 卡更新修复
& $csc /target:winexe /platform:anycpu /optimize+ `
  /win32manifest:src\UpdateFixer\app.manifest `
  /out:dist\PBE卡更新修复.exe `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  src\UpdateFixer\PbeFixer.cs
```

> 程序图标不依赖任何图片文件：`build.ps1` 在编译前用 GDI+ 现画一个圆角正方形的蓝色徽章，正中写 "PBE"，再封装成 16/24/32/48/64/128/256 七种尺寸的 `.ico` 交给编译器。图标完全由源码决定，改颜色或改字样只需要改脚本。

> Framework 自带的编译器只支持到 C# 5，源码刻意没有使用新版语法特性（如字符串插值、`out var`、模式匹配），以保证用系统自带编译器就能编过。

## 目录结构

```
.
├── src/
│   ├── LocaleSwitcher/          # 语言切换器
│   │   ├── PbeLocaleTool.cs     # 主程序（UI + 语言读写逻辑）
│   │   ├── PathDetector.cs      # 五级路径探测模块
│   │   └── app.manifest         # 提权清单
│   ├── UpdateFixer/             # 卡更新修复
│   │   ├── PbeFixer.cs          # 主程序（进程管理 + 锁清理 + 就绪校验）
│   │   └── app.manifest
│   ├── Combined/                # 工具箱：把上面两套源码装进一个单页外壳
│   │   ├── PbeToolkit.cs        # 单页外壳 + 统一高级设置窗
│   │   ├── Downloader.cs        # 下载更新页（仅 Pro）
│   │   ├── LogHub.cs            # 三块功能共用的统一日志
│   │   └── app.manifest
│   └── AssemblyInfo.cs          # 四套版本/产品资源，按编译符号切换
├── .github/
│   ├── release-notes.md         # Release 正文（提权与 SHA256 说明在最前）
│   └── workflows/
│       └── release.yml          # 改动 VERSION 时自动编译、算 SHA256 并发布
├── build.ps1
├── CHANGELOG.md                 # 每版改了什么、加了什么、修了哪些 bug
├── VERSION
├── LICENSE
└── README.md
```

## 更新记录

每个版本具体改了哪些地方、修了哪些 bug，都写在 **[CHANGELOG.md](CHANGELOG.md)**，按版本倒序排列。

当前版本 **3.2.0**（2026-12-14）：不加新功能，集中修 bug —— 日志跨线程建句柄、日志越长越卡（RTF 全量序列化）、正式服目录被误判成 PBE、下载异常后按钮永久卡死且可能装成正式服、本地检测阻塞界面、高级设置关一次后再开报「无法访问已释放的对象」、主窗关闭后进程不退出。

## 常见问题

**Q：会不会修改游戏文件，导致被封号？**
所有工具都不替换游戏资源文件、不注入进程、不改内存。语言切换器只改客户端自己的配置文件，修复工具只做进程管理和删除锁文件。但客户端配置的非官方修改本身可能被服务条款限制，具体请自行判断。

**Q：为什么语言切换器的窗口和工具箱第一块长得一样？**
它们是同一套界面代码。工具箱把三个页面搬进同一个单页外壳，功能、坐标、配色完全一致，所以看起来一模一样是故意的。

**Q：修复后还是卡怎么办？**
先看日志目录里的记录，确认进程是否真的全部结束。如果 `RiotClientServices` 始终残留，用任务管理器手动结束后再跑一次，或者重启电脑。

**Q：改完语言又变回去了？**
客户端退出时可能重写配置。打开「高级设置」勾上"应用后锁定只读"，或者确认修改时客户端已经完全关闭。

**Q：Smart App Control 拦住了？**
Smart App Control 只信任有签名的程序，未签名程序一律会被拦，这不是换安装包格式能解决的（`.msi` 同样过不去）。自用场景下把它切成"评估"或关闭即可；给第三方分发则必须购买代码签名证书。

**Q：能不能不出提权弹窗？**
不能。写 `Program Files` 下的配置、结束他人进程都要求管理员权限。可以把清单改成 `asInvoker` 去掉弹窗，但那样程序会因为权限不足而失败一半——比弹窗更糟。

---

## 免责声明

本项目按"现状"提供，不附带任何明示或暗示的担保。

1. 本项目与 Riot Games、腾讯及其他任何公司均无关联，未获其授权或认可。
2. 工具只操作本机文件与进程，不修改游戏资源、不绕过任何安全机制、不提供任何游戏内优势。
3. 修改客户端配置文件、结束客户端进程等操作**可能被视为对客户端的不当修改**，是否违反你所适用的游戏服务条款需自行判断。
4. 使用本工具产生的一切后果（包括但不限于客户端异常、配置丢失、账号处罚）由使用者自行承担。
5. 运行前建议先备份重要配置，或至少确认你知道怎么用备份还原。

如果你不接受以上任何一条，请勿使用。

## 许可证

[MIT License](LICENSE)