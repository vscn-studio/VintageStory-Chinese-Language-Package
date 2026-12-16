中文社区汉化包内置 Crawl&Dive 0.2.5 和 Progressive Bleeding 1.7.1 的客户端本地化适配。仅为 `catalog.json` 中审核过的界面文本调用 `Lang.GetUnformatted`，译文保存在各模组的 `zh-cn.json`。其他版本跳过适配。

不替换原模组程序集。配置键、生物族代码、网络动作、数值格式和武器内部标识不进入替换表。武器显示名称在界面文本拼接完成后翻译；动态伤害预览按文字片段翻译；服务器返回的状态在客户端读取后翻译。非简体中文环境返回原文。缺失语言条目时保留原文。

默认打包时，`LanguagePackBootstrap` 将适配代码和映射表编入 `vscnlangpackbootstrap.dll`，使用游戏自带的 Harmony。两款模组可独立启用。若整合包已启用独立适配模组 `hansjackmodpacklocalization`，内置适配会跳过这两款模组，避免重复应用补丁。

旧整合包仍可通过 `dotnet build src/ModpackLocalizationBridge -c Release -p:VintageStoryDir=<游戏目录>` 单独构建适配程序集。

程序集集成检查需要当前安装版本的两个模组 DLL，可从原模组 ZIP 解压到本地 `build` 目录后运行：

```powershell
dotnet run --project tests/ModpackLocalizationBridge.Checks -c Release -p:VintageStoryDir="<游戏目录>" -- "<游戏目录>" "<仓库目录>" "<CrawlandDive.dll 路径>" "<ProgressiveBleeding.dll 路径>"
```

检查使用默认汉化包的客户端程序集，直接读取 `projects/assets/crawlanddive` 和 `projects/assets/progressivebleeding` 的译文，验证爬行警告、配置界面和服务器状态等文本。游戏及原模组 DLL 不纳入 Git。
