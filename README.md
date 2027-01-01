# 中文社区汉化包

这是一个面向 Vintage Story 游戏本体与模组汉化的聚合语言包仓库。

[![Downloads](https://img.shields.io/github/downloads/vscn-studio/VintageStory-Chinese-Language-Package/total?style=flat-square&label=Downloads)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases)
[![Release](https://img.shields.io/github/v/release/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square&label=Translation)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases)
[![Contributors](https://img.shields.io/github/contributors/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/graphs/contributors)
[![Stars](https://img.shields.io/github/stars/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/stargazers)
![Language](https://img.shields.io/badge/Language-Simplified%20Chinese-blue?style=flat-square)
[![License](https://img.shields.io/github/license/vscn-studio/VintageStory-Chinese-Language-Package?style=flat-square)](LICENSE)
![Game](https://img.shields.io/badge/Game-Vintage%20Story-6b8e23?style=flat-square)
![Localization](https://img.shields.io/badge/Type-Localization-orange?style=flat-square)
![Community](https://img.shields.io/badge/Maintained%20by-VSCN%20Studio-8b5a2b?style=flat-square)

## 相关页面

| 名称 | 地址 |
| --- | --- |
| VSCN-Studio 网站 | <https://vscn.studio> |
| 译名标准化页面 | <https://vscn-studio.github.io/VintageStory-Chinese-Language-Package/docs/terminology/> |
| 游戏模组库 | <https://mods.vintagestory.at/vscnlangpack> |
| GitHub Releases | <https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases> |

## 安装到 Vintage Story

1. 从官方模组库或 GitHub Releases 下载汉化包 ZIP。
2. 将下载的 ZIP 放入 Vintage Story 的 `Mods` 目录。
3. 启动游戏，选择简体中文，确认模组列表中已启用 `vscnlangpack`，再进入世界查看译文。客户端会在普通模组之后、主题包之前读取汉化包。
4. 客户端会从 GitHub Releases 补装缺少的配套模组。自动补装或更新汉化包后，当前世界会刷新译文。重启游戏后加载新版代码。

汉化包内置 [Crawl&Dive 0.2.5、Progressive Bleeding 1.7.1、Modular Beds 0.7.0、AstraTerra 0.16.1 和 Vintage Fireworks 0.26.3 的客户端适配](src/ModpackLocalizationBridge/README.md)，可翻译匍匐与飞扑警告、快捷键名称、出血模组的设置界面、随材质和寝具变化的床名与提示、天文仪器读数、星图和观测日志，以及烟花发色材料提示、口径和烟花秀消息。无需另装独立适配补丁或修改服务器。

## 自动更新模组

进入单人或联机世界后，在聊天框输入 `.vscnupdate`，即可手动检查并安装本机汉化包和更新器的最新正式版。指令会刷新简体中文译文。已打开的手册和界面可关闭后重开，更新后的模组代码在重启游戏后生效。

客户端上的中文社区汉化包（`vscnlangpack`）会从本仓库的 GitHub Releases 补装或更新中文社区汉化包更新器（`vscnlangpackupdater`）。更新器也会从同一发布页补装或更新汉化包。两者都会检查最新正式版，并根据模组 ID 和版本识别已有安装，支持改过文件名的 ZIP 和自定义模组目录。

缺失的模组安装到玩家的 `Mods`。已有模组在原目录下载安装，文件校验成功后清理同 ID 的旧包，再提示重启游戏。旧的解包目录会移入模组搜索目录旁的 `VscnModBackups`，保留玩家放入的额外文件。只有旧版纯内容汉化包的玩家，首次需要安装一次新版汉化包或新版更新器。

默认通过九个 GitHub 加速地址依次尝试更新，最后回退到 GitHub 直连。可在 `ModConfig/vscnlangpackupdater.json` 的 `githubUrlTemplates` 中调整顺序。完整配置见[更新器说明](src/Updater/README.md)。

### 开服前更新

独立服务器把新版汉化包或更新器 ZIP 放进 `Mods` 即可。服务器在加载模组资源前检查、校验并安装两个包，本次开服就会使用新版语言文件。此时游戏已经载入的 DLL 会在下次启动时换新。单人游戏也在进入世界前检查一次，等客户端完成模组扫描再替换 ZIP。

要在**扫描模组前更新 DLL 和语言文件**，请在独立服务器的开服脚本或单人游戏的启动环境中配置 `VscnServerStartup.dll`。安装步骤见[开服前更新](src/Updater/README.md#开服前更新)。

在 `Logs/server-main.log` 中搜索 `[VSCN]` 可核对更新时机和加载结果。将服务器数据目录 `ModConfig/vscnlangpackupdater.json` 中的 `enabled` 设为 `false` 可关闭更新。

客户端和服务器各自管理本地安装。玩家可以带着汉化包加入未安装它的服务器，也可以用原版客户端加入已安装汉化包的服务器。玩家界面的汉化由本地客户端提供。

## 参与贡献

提交模组或游戏本体翻译、维护术语表、构建和发布汉化包的步骤见[贡献指南](CONTRIBUTING.md)。
