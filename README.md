<div align="center">

<p>
  <strong>简体中文</strong> &nbsp;·&nbsp;
  <a href="README.en.md">English</a> &nbsp;·&nbsp;
  <a href="README.vi.md">Tiếng Việt</a> &nbsp;·&nbsp;
  <a href="INSTALL.zh.md">中文安装指南</a> &nbsp;·&nbsp;
  <a href="https://github.com/hanprm9-dot/Garden-Launcher-iOS">上游原仓库</a>
</p>

<img src="assets/Garden-Launcher-Icon.png" alt="Garden Launcher Logo" width="104" height="104" />

<h1>Garden Launcher iOS（简体中文版）</h1>

<p>
  在 iPhone / iPad 上运行 <strong>星露谷物语 PC 1.6.15</strong> + <strong>SMAPI 4.5.2</strong> 模组，<strong>0% JIT</strong>，不用越狱、不用调试器。
  本仓库是上游 <a href="https://github.com/hanprm9-dot/Garden-Launcher-iOS">hanprm9-dot/Garden-Launcher-iOS</a> 的 fork，在原英文 / 越南文基础上增加了完整的<strong>简体中文</strong>界面。
</p>

<p>
  <img src="https://img.shields.io/badge/iOS%20%2F%20iPadOS-14.0%20–%2027+-111827?style=flat-square&logo=apple&logoColor=white" alt="iOS 14-27+" />
  <img src="https://img.shields.io/badge/SMAPI-4.5.2-8957e5?style=flat-square" alt="SMAPI 4.5.2" />
  <img src="https://img.shields.io/badge/界面-简体中文-de2910?style=flat-square" alt="简体中文" />
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-f59e0b?style=flat-square" alt="MIT License" />
  </a>
</p>

</div>

> [!IMPORTANT]
> **本包不含任何游戏文件。** Garden Launcher 是开源启动器，不包含 ConcernedApe LLC 的任何版权文件。你需要自备正版 **星露谷物语 PC 1.6.15** 游戏文件（Steam 或 GOG 版），在启动器内导入后游玩。

---

## 中文版做了什么

上游原版只有英文和越南文，本 fork 补齐了简体中文，覆盖范围：

- **启动器界面全中文**：安装、Mod 库、存档管理、操作与引擎、联机、设置等 875 条界面字符串，首次启动即可选「简体中文」。
- **两个自带触控模组中文**：触控工具栏（背包 / 地图 / 任务 / 存档等按钮、按键编辑）和虚拟手柄（摇杆、触控设置）界面均为中文（触控工具栏 178 条 + 虚拟手柄 85 条）。
- **新装默认设置**：主界面默认简体中文；可见虚拟摇杆 + 双按钮、自动工具（含恢复上一个工具）、自动攻击、自动战斗模式、工具命中位置框默认开启，界面样式默认平滑现代；都可在设置里改，已装用户的原有设置不受影响。
- 「关于」页有「新版本提示」开关（默认关闭）：开启后启动时检查中文版新版本，有新版会提示并可跳转下载；关闭时不联网检查，手动「检查更新」不受影响。
- **SMAPI 中文**：通用模组配置菜单里的 SMAPI 设置项已汉化；SMAPI 本体的控制台日志启动主线（正在加载模组、已加载 N 个模组、模组加载完成等）与模组跳过 / 加载失败的原因（缺依赖、版本太旧、重复安装等）共 160 条显示中文，方便排查红字报错。注意：第三方模组自己打的日志（例如 Content Patcher 的 `TRACE ... edited Data/...`）是模组原文，不在汉化范围，仍为英文；在控制台点「隐藏 TRACE」或「错误与警告」即可滤掉这类调试日志，中文行在日志开头和报错处。
- **未导入游戏文件时的提示页中文**：首次打开若还没导入 PC 游戏文件，「未找到游戏文件」引导页（复制路径说明与「检查文件并启动游戏」按钮）也是中文。
- **中文文档**：本页 + [中文安装指南](INSTALL.zh.md)。
- 英文、越南文界面保留，随时可在设置里切换（EN → VI → 中文）。

游戏本体语言由你导入的 PC 游戏设置决定，在游戏设置里选中文即可，与启动器语言相互独立（触控工具栏中文也需要游戏语言为中文才有中文字形）。

---

## 下载（3.0.15 简体中文版）

上游 3.0.15 更新：修复数字选择菜单（如星露谷展览会转盘）不弹 iOS 键盘、丢出物品立刻吸回背包（加 2.5 秒回收冷却），JIT 版强制协作式 GC 减少随机崩溃。中文汉化与默认设置保持不变。

按你的 iOS 版本选一版下载：

| 版本 | 适用系统 | 下载 |
| :--- | :--- | :--- |
| **iOS 14–15 版** | iOS / iPadOS 14.0 – 15.x | [Garden-Launcher-3.0.15-iOS14-15-zh-Hans.ipa](https://github.com/LightSB/Garden-Launcher-iOS/releases/download/zh-Hans-3.0.15/Garden-Launcher-3.0.15-iOS14-15-zh-Hans.ipa) |
| **iOS 16–27 版（推荐）** | iOS / iPadOS 16.0 – 27+ | [Garden-Launcher-3.0.15-iOS16-27-zh-Hans.ipa](https://github.com/LightSB/Garden-Launcher-iOS/releases/download/zh-Hans-3.0.15/Garden-Launcher-3.0.15-iOS16-27-zh-Hans.ipa) |
| **JIT 版** | iOS / iPadOS 16.0 – 27+ | [Garden-Launcher-3.0.15-JIT-iOS16-27-zh-Hans.ipa](https://github.com/LightSB/Garden-Launcher-iOS/releases/download/zh-Hans-3.0.15/Garden-Launcher-3.0.15-JIT-iOS16-27-zh-Hans.ipa) |

前两版是 Standard 0% JIT：不用任何调试器设置，就能跑真正的 C# Harmony 模组，包括 SVE（星露谷扩展）、里村等大型模组，大多数人选这两版即可。JIT 版为 ARM64 JIT 引擎，需配合 StikDebug / LiveContainer / TrollStore 开启 JIT 后使用，不懂 JIT 的不用下这一版。全部版本见 [Releases](https://github.com/LightSB/Garden-Launcher-iOS/releases)。

不知道自己的系统版本：设置 → 通用 → 关于本机 → iOS 版本。iOS 13 或更低无法安装。

---

## 安装步骤

详细图文步骤见 [中文安装指南](INSTALL.zh.md)，简版如下：

1. **签名安装 IPA**：用自己的开发者证书签名，或 SideStore / AltStore Classic 侧载（TrollStore、Sideloadly 也可以，见上游 [INSTALL.md](INSTALL.md)）。
2. **选中文**：首次启动在语言选择页选「简体中文」；已装过上游版的，在启动器设置里把 Language 切到「简体中文」，或点顶部语言按钮循环切换。
3. **导入游戏文件**：点「导入游戏数据」，选择自备的正版 PC 1.6.15 文件夹或压缩包（`.zip` / `.rar` / `.7z`，需含 `Content/` 和核心 DLL）。
4. **进游戏装模组**：关闭并重新打开 App。进游戏后**三指双击**任意位置打开 Mod 管理（Mod Garden），在里面安装模组压缩包、开关模组、看 SMAPI 日志。

> [!NOTE]
> **升级 / 覆盖安装**：新版 IPA 直接覆盖安装即可，不要先卸载，存档、模组和设置都会保留（与上游版同 Bundle ID，覆盖上游版也一样保留）。

---

## 功能亮点（上游原有功能）

- **0% JIT 跑真 Harmony 模组**：Portraiture、SpaceCore、UI Info Suite 2、CJB、GMCM、SVE、里村、着色器等 C# 模组在普通未越狱设备上直接运行。
- **内置 Mod 管理**：三指双击打开，安装 `.zip` / `.rar` / `.7z` / `.xnb` / 文件夹模组，可视化编辑 `config.json`，切换模组配置档，查看 SMAPI 控制台日志和模组冲突诊断。
- **移动端触控**：多种触控模式、自动工具、按键布局自由编辑，支持 MFi / Xbox / DualSense 手柄和蓝牙键鼠。
- **跨平台存档与局域网联机**：存档可在 PC / 安卓 / iOS 间互导，20 个快速存档槽；局域网联机可与 PC 互联。
- **性能与内存保护**：帧率 / 内存显示、省电帧率档、低内存自动优化。

更多细节见上游英文文档：[模组指南](docs/modding.md) · [联机指南](docs/coop.md) · [常见问题](docs/faq.md) · [更新日志](CHANGELOG.md)。

---

## 常见问题

- **装不上 / 提示不兼容**：多半是版本选错——iOS 14–15 必须用 iOS14-15 版，iOS 16 以上用 iOS16-27 版。
- **界面还是英文**：在启动器设置里把 Language 切到「简体中文」，或点顶部语言按钮循环切换（EN → VI → 中文）。
- **导入游戏文件报错**：确认是 PC 1.6.15 版文件，不要用手机版或旧版本文件；压缩包需包含 `Content/` 文件夹。
- **模组加载红字**：三指双击打开 Mod 管理看 SMAPI 日志，常见原因（缺前置依赖、模组版本太旧、重复安装）已汉化显示，按提示补齐或更新模组。
- **SMAPI 日志还是英文**：先分清是谁打的——SMAPI 本体的启动/报错行是中文（在日志开头，滚到最上面看）；模组自己的日志（如 Content Patcher 的 TRACE 行）保持原文。点控制台的「隐藏 TRACE」或「错误与警告」过滤后更容易看到中文行。
- **触控按钮是英文**：把游戏内语言设为中文；个别键位名称（P / I / B / Q / ALT / ESC 等）保留英文，与键盘对应。
- **需要越狱吗**：不需要。Standard 版 0% JIT，普通侧载即可；JIT 版需另行配合 StikDebug 等工具开启 JIT。

---

## 自动构建说明

`.github/workflows/build-zh-ipa.yml` 用 GitHub Actions 矩阵构建三版中文 IPA（iOS 14–15 / iOS 16–27 / JIT）：在 macOS 上按各版本最低系统（iOS 14.0 / 16.0）重新编译开源原生启动器（`ModGarden/Embedded.m`，含中文词典 `ModGarden/LocalizationZh.m`），替换进上游对应版本 Release IPA；两个自带 C# 触控模组和 SMAPI 日志用 IL 字符串替换汉化（`scripts/ilpatch/`），不重编、不需要游戏文件。

之所以不从零打包：完整打包需要基础 SDViosport runtime IPA 和补丁后的 runtime DLL，这些不在本仓库里（见上游 README 的 Building 章节），上游 Release IPA 已包含它们。

---

## 致谢与上游关系

- **[hanprm9-dot/Garden-Launcher-iOS](https://github.com/hanprm9-dot/Garden-Launcher-iOS)** — 上游原作者，本 fork 的全部启动器功能来自上游，感谢原作者的开源工作。
- **[DeadAKJ/SDViosport](https://github.com/DeadAKJ/SDViosport)** — iOS .NET / MonoGame 宿主基础（MIT）。
- **[SMAPI (Pathoschild)](https://smapi.io/)** — 星露谷模组 API 4.5.2（LGPL-3.0）。
- **ConcernedApe (Eric Barone)** — 《星露谷物语》作者，游戏版权归 ConcernedApe LLC。

本 fork 只做简体中文本地化与自动构建；功能问题请先看上游文档与 [上游 Issues](https://github.com/hanprm9-dot/Garden-Launcher-iOS/issues)，中文翻译问题欢迎在本仓库提 Issue。

## 许可证

与上游相同：[MIT License](LICENSE)。本项目与 ConcernedApe LLC 无关，不含任何游戏文件，请支持正版。
