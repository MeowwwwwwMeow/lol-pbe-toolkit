# LoL PBE Toolkit

Windows 单文件小工具集，解决英雄联盟 PBE（公开测试服）客户端的几个常见问题：**界面语言切不回中文**、**客户端卡在检查更新**，以及**重新装/更新官方 PBE 客户端**。

三个版本并存，功能是包含关系，按需选一个下载即可：

| 版本 | 程序文件 | 形态 | 内容 |
| --- | --- | --- | --- |
| v1 | `PBE-Locale-Switcher-v1.exe`<br>`PBE-Update-Fixer-v1.exe` | 两个独立单文件 | 语言切换 / 卡更新修复，各自只做一件事，体积最小 |
| v2 | `PBE-Toolkit-v2.exe` | 单文件 · 两页签 | v1 两个功能合进一个程序 |
| v3 | `PBE-Toolkit-v3.exe` | 单文件 · 三页签 | v2 + 下载/更新引导页 |

## 共同特性

- **单文件**，不安装、不写启动项、不常驻后台，关掉窗口就退出
- **启动即提权**：程序内嵌 `requireAdministrator` manifest，双击会弹 UAC。因为要结束客户端进程、改写 `ProgramData` 下的配置
- **自动检测安装位置**：不写死磁盘路径，扫描盘符与常见目录找客户端；也可以手动指定
- **改动可回退**：动任何文件前先备份，支持一键还原
- **可设只读**：改完可选择把配置文件设为只读，防止客户端下次启动时覆写回默认值
- **中文标题、英文文件名**：程序窗口标题为中文，发布文件名保持 ASCII（GitHub 会改写非 ASCII 资产名）

## 语言切换（v1 之一 · v2/v3 第一页）

PBE 客户端偶尔会把界面语言固定为英文，游戏内设置改了也不生效。工具的做法是直接落配置：

1. 结束正在运行的客户端进程（不改文件前必须先退干净）
2. 把语言配置项写成 `zh_CN`
3. 把正式服的中文语言包 `zh-CN.pak` 放进 PBE 客户端对应的语言目录
4. 保存后重新启动客户端

YAML 类配置要求缩进规范、`locale` 键值大小写敏感，工具会按解析结果写回而不是整段覆盖，避免连带破坏其它设置。

## 卡更新修复（v1 之一 · v2/v3 第二页）

症状是客户端长期停在「正在检查更新」，或报无法连接更新服务。常见原因是多个客户端实例互斥、上次异常退出留下的锁文件，或补丁服务被拦。

工具做的事：列出当前运行的所有客户端进程及其安装目录 → 结束残留实例 → 清理锁文件与临时补丁目录 → 可选地把配置设为只读 → 重新拉起客户端。

## 下载 / 更新引导（v3 第三页）

先说明现状：**Riot 已经不再单独分发 PBE 独立安装包**，PBE 现在是 Riot Client 内部的一个 patchline。所以这一页不是镜像站，而是按官方路径把客户端引导到位：

1. **选定目录**。Riot 安装器限制：不能直接装在盘符根目录，路径里不能含中文
2. **探测官方安装器**。候选地址是 `riotgamespatcher-a.akamaihd.net` 的 deploy 目录 —— 该目录始终指向当前发布版，所以每次拿到的都是最新安装器
3. **下载**，带进度条与取消，落在 `<选定目录>\_installer\pbe-installer.exe`
4. **安装**，以 `--installdir="<选定目录>" --skip-to-install --disable-auto-launch` 拉起安装器
5. **启动并更新到最新**，以 `--launch-product=league_of_legends --launch-patchline=pbe` 拉起官方客户端，之后的版本增量更新全部由官方客户端自己完成

已知限制：

- 安装参数由官方安装器解析。如果某个版本忽略这些参数，会退回交互式安装，按向导选同一个目录即可
- 网络环境若拦了 Riot 的 CDN（代理、加速器、防火墙），探测会全部失败，先关掉代理再试
- 只走 Riot 官方域名：不镜像、不解包、不改包

## 系统要求

- Windows 10 / 11（x64）
- .NET Framework 4.x（系统自带）
- 需要管理员权限

## 从源码构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

- 只用 .NET Framework 自带的 `csc.exe`，不需要 Visual Studio，也不需要 .NET SDK
- 图标在构建时用 GDI+ 画出「PBE」正方形徽标并打包成 7 个尺寸的 ico，仓库不存二进制图标，图标可由源码复现
- `build.ps1` 刻意保持纯 ASCII：Windows PowerShell 5.1 会用系统 ANSI 代码页解码无 BOM 的脚本，中文文件名改由码位拼装
- 产物在 `dist\`，每个程序输出中文名与 ASCII 名各两份

## 目录结构

```
src/LocaleSwitcher/    语言切换（v1 独立版）
src/UpdateFixer/       卡更新修复（v1 独立版）
src/Combined/          合并外壳 PbeToolkit.cs + 下载器 Downloader.cs（v2/v3）
build.ps1              构建全部四个目标
.github/workflows/     推送 VERSION 后自动构建并按主版本发布 Release
VERSION                当前版本号
```

## 说明

个人自用工具，与 Riot Games 无任何关联。所有操作只读写本机客户端的配置文件与语言包，不修改游戏本体、不注入进程、不做任何影响对局公平性的改动。使用风险自负。

## 许可证

[MIT](LICENSE)
