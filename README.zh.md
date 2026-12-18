# Garden Launcher iOS（简体中文版）

这是 [hanprm9-dot/Garden-Launcher-iOS](https://github.com/hanprm9-dot/Garden-Launcher-iOS) 的 fork，在上游英文 / 越南文双语基础上增加了**简体中文（zh-Hans）**界面，并提供 GitHub Actions 自动构建。

## 下载中文版 IPA

到本仓库的 **Releases** 下载 `Garden-Launcher-<版本>-iOS16-27-zh-Hans.ipa`（iOS / iPadOS 16–27 Standard 版，0% JIT）。

- 安装方式与上游相同：用自己的开发者证书签名，或 SideStore / AltStore Classic 侧载。
- 首次启动在语言选择页选「简体中文」；已装过上游版的，在启动器设置里把 Language 切到「简体中文」，或点顶部语言按钮循环切换（EN → VI → 中文）。
- 本包不含任何游戏文件。需要自备正版 Stardew Valley PC 1.6.15 文件并在启动器内导入，步骤见上游 [INSTALL.md](INSTALL.md)。
- 游戏内语言由你导入的 PC 游戏设置决定（在游戏设置里选中文），与启动器语言相互独立。

## 自动构建说明

`.github/workflows/build-zh-ipa.yml` 在 macos-15 上重新编译开源的原生启动器
（`ModGarden/Embedded.m`，含中文词典 `ModGarden/LocalizationZh.m`），
再把 `SDVModGarden` framework 二进制替换进上游 Standard 版 Release IPA 并重新签名打包。

之所以不从零打包：完整打包需要基础 SDViosport runtime IPA 和补丁后的 runtime DLL，
这些不在本仓库里（见上游 README 的 Building 章节）；上游 Release IPA 已包含它们。
C# 模组 `SDVMobileControls` 的中文代码也已加入仓库，但 CI 不重编它：
其项目引用了需要用户自备的游戏 DLL（如 `Stardew Valley.dll`），无法在公开 CI 中构建，
所以游戏内触控工具栏等 C# 界面暂时仍是英文 / 越南文。

## 中文覆盖范围

- 启动器全部走 `SDVL(英文, 越南文)` 的 UI 字符串（850 条）已译为简体中文，
  词典按英文原文查表，未收录的字符串自动回退英文。
- 首次启动语言选择、设置页语言切换、顶部语言按钮、启动阶段提示已支持中文。

## 许可证

与上游相同：[MIT](LICENSE)。Stardew Valley 版权归 ConcernedApe LLC，本项目与之无关。
