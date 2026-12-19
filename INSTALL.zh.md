# Garden Launcher iOS 安装指南（简体中文版）

[English](INSTALL.md) · [Tiếng Việt](INSTALL.vi.md) · [返回中文说明](README.zh.md)

Garden Launcher 只支持 iOS / iPadOS 14.0 及以上，iOS 13 或更低装不了。
查看系统版本：设置 → 通用 → 关于本机 → iOS 版本。

## 第一步：选对 IPA 版本

到本仓库 **Releases** 下载简体中文版，按设备系统选：

| 版本 | 适用系统 | 说明 |
| :--- | :--- | :--- |
| `Garden-Launcher-<版本>-iOS14-15-zh-Hans.ipa` | iOS / iPadOS 14.0 – 15.x | Standard，0% JIT，经典生命周期 |
| `Garden-Launcher-<版本>-iOS16-27-zh-Hans.ipa` | iOS / iPadOS 16.0 – 27+ | Standard，0% JIT，推荐大多数人用这个 |
| `Garden-Launcher-<版本>-JIT-iOS16-27-zh-Hans.ipa` | iOS / iPadOS 16.0 – 27+ | ARM64 JIT，需配合 StikDebug / LiveContainer / TrollStore 开启 JIT |

前两版是 Standard 0% JIT：不用任何调试器设置，C# Harmony 模组（含 SVE、里村等大型模组）都能跑。
JIT 版与 Standard 版 Bundle ID 不同，会作为独立 App 安装，存档和模组不互通；不懂 JIT 的选 Standard 版即可。
三版下载直链见 [README 下载表](README.md#下载313-简体中文版)。

## 第二步：签名安装

和上游相同，任选一种：自己的开发者证书签名、SideStore、AltStore Classic、
TrollStore（仅部分低版本系统）、Sideloadly（需电脑，7 天续签）。
已装过上游版的直接覆盖安装，存档和模组会保留（同 Bundle ID）。

## 第三步：选中文并导入游戏

1. 首次启动在语言选择页选「简体中文」；已装过上游版的，在启动器设置里把
   Language 切到「简体中文」，或点顶部语言按钮循环切换（EN → VI → 中文）。
2. 点「导入游戏数据」，选择你自备的正版 Stardew Valley PC 1.6.15 文件夹或压缩包
   （Steam / GOG 版，含 `Content/` 和核心 DLL）。本包不含任何游戏文件。
3. 关闭并重新打开 App。进游戏后三指双击任意位置打开 Mod 管理（Mod Garden）。
4. 游戏内语言在游戏设置里选中文，与启动器语言相互独立；触控工具栏中文需要
   游戏语言为中文才有中文字形。

## 常见问题

- **装不上 / 提示不兼容**：多半是版本选错，iOS 14–15 必须用 iOS14-15 版。
- **界面还是英文**：设置里切到「简体中文」；英文模式下触控模组仍显示中文是正常取舍。
- **导入报错**：确认游戏文件是 PC 1.6.15 版，不要用手机版或旧版文件。
- 更多问题见上游 [FAQ](docs/faq.md)（英文）。
