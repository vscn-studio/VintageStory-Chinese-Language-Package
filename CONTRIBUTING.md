# 贡献指南

模组翻译资源按模组名、目标模组版本和真实 `modid` 组织；游戏本体翻译按游戏版本独立保存。最终由本地打包器生成一个可直接放入 Vintage Story `Mods` 目录的聚合包 zip。

## 仓库结构

```text
config/packer/default.json
projects/assets/<mod-name>/<mod-version>/<modid>/lang/zh-cn.json
projects/assets/<mod-name>/<mod-version>/<modid>/lang/builtin
projects/assets/<mod-name>/<mod-version>/<modid>/lang/source
projects/assets/<mod-name>/<mod-version>/<modid>/lang/decompiled
projects/assets/<mod-name>/<mod-version>/<modid>/README.txt
projects/game/<game-version>/assets/game/README.txt
projects/game/<game-version>/assets/game/lang/zh-cn.json
projects/game/<game-version>/assets/game/lang/en.json
projects/translation-terminology/<language>/*.json
projects/dictionaries/vs-wiki/zh-cn.dictionary.json
src/Packer
src/ServerStartup
src/Updater
tests/Packer.Tests
```

其中：

- `<mod-name>` 仅用于仓库内组织，不进入最终产物。
- `<mod-version>` 表示目标模组版本，不表示游戏版本。
- `<modid>` 必须使用被汉化模组的真实 `modid`。
- 每个汉化目录的 `README.txt` 与 `lang` 文件夹同级，每行填写一位汉化作者。
- `projects/game` 存放游戏本体翻译；它与模组翻译分开管理，不参与模组数量统计。
- `projects/translation-terminology/<language>/*.json` 是按主题拆分的译名标准化术语表，用于 Weblate 术语协作。
- `projects/dictionaries/vs-wiki/zh-cn.dictionary.json` 是从 Vintage Story Wiki 抽取的来源字典，供生成或校对术语表时参考。
- `src/Updater` 是客户端和独立服务器均可安装的代码模组 `vscnlangpackupdater`，游戏内名称为“中文社区汉化包更新器”，用于从 GitHub Releases 检查并下载最新版中文社区汉化包。
- `src/ServerStartup` 是独立服务器的启动钩子，复用更新器的下载和安装逻辑，在扫描模组前更新两个 ZIP。接入步骤见[开服前更新](src/Updater/README.md#开服前更新)。

可选地，你也可以在同目录保留源语言文件，例如：

```text
projects/assets/<mod-name>/<mod-version>/<modid>/lang/en.json
```

打包时只会输出 `zh-cn.json`。如果某个版本不应进入语言包主包，可以在对应 `lang` 目录放置一个空的标记文件：

- `builtin`：作者内置汉化。
- `source`：基于源码翻译。
- `decompiled`：基于反编译翻译。

这三种标记在打包器中的行为完全一致：对应版本会参与版本判断，但不会被打包输出。

## 新增翻译

1. 在 `projects/assets` 下创建目录：

   ```text
   projects/assets/<mod-name>/<mod-version>/<modid>/lang/
   ```

2. 放入简体中文语言文件：

   ```text
   projects/assets/<mod-name>/<mod-version>/<modid>/lang/zh-cn.json
   ```

3. 保证 `zh-cn.json` 是合法 JSON，且根节点是对象。

4. 在 `lang` 同级新建 UTF-8 编码的 `README.txt`，每行填写一位汉化作者。例如文件路径为

   ```text
   projects/assets/hideracks/1.0.1/hideracks/README.txt
   ```

   社区成员可附论坛个人主页，其他贡献者只写名字。

   ```text
   [HansJack](https://vintagestory.top/u/hansjack)
   Alice
   ```

   打包器按实际选中的版本和资源目录读取姓名与主页，忽略空行和重复署名。同一名字同时出现纯文本和链接时保留链接。历史文件中用「、」分隔的名单也可读取。文件缺失或为空时，发布说明显示“未记录”。

   请按实际译文来源填写汉化作者，不要直接使用模组作者或聚合汉化包作者。引用 BetterChinese 译文时，可参考其对应模组目录中版本 `.txt` 文件的“汉化人员”记录，并保留本仓库已有的翻译贡献者；其他版本需核对译文来源，无法确认时留空。

   模组 ID 和目标版本从目录获取，其他信息无需填写。打包和生成发布说明均不读取模组索引、不请求模组站 API。`README.txt` 本身不作为游戏资源打包，作者名单保存在 ZIP 的 `assets/vscnlangpack/config/package-record.json` 中。

当同一个真实 `modid` 同时存在多个目标模组版本时，打包器会默认选择最高版本；如果版本无法比较、同一归一化版本重复，或最终输出路径发生冲突，打包会直接失败并列出冲突来源。

`excludedVersions` 可填写版本号以排除所有项目的该版本，也可填写 `项目目录/版本号` 以排除单个历史目录。默认配置排除了 `immersivewoodworking/1.2.0`，该目录误收录了 Logging Expanded 的旧译文。

如果最高版本目录中存在 `lang/builtin`、`lang/source` 或 `lang/decompiled` 标记，打包器会跳过该模组，不会回退打包旧版本社区翻译。

## 游戏本体翻译

游戏本体翻译使用独立目录，并与最终包中的资源路径保持一致：

```text
projects/game/<game-version>/assets/game/lang/zh-cn.json
```

可选地，在同一目录中保留官方英文源文件：

```text
projects/game/<game-version>/assets/game/lang/en.json
```

`en.json` 不会进入语言包，用于版本比对和翻译校对。`zh-cn.json` 应为该游戏版本的完整翻译快照；更新游戏时新增版本目录，不要覆盖已发布版本的源文件。

在 `projects/game/<game-version>/assets/game/README.txt` 按上述格式填写译者，每行一人。打包和预览都读取选中游戏版本的名单。发布说明从包内打包记录获取译者姓名和主页。

默认打包配置已包含 `1.23.0-rc.1` 本体翻译。可在 `config/packer/default.json` 的 `gameTranslation` 中选择版本，设为 `null` 则只打包模组翻译：

```json
"gameTranslation": {
  "contentRoot": "projects/game",
  "targetVersion": "1.23.0-rc.1"
}
```

`targetVersion` 是精确选择，不会自动改用目录中的更高版本。打包器会读取：

```text
projects/game/1.23.0-rc.1/assets/game/lang/zh-cn.json
```

并输出为：

```text
assets/game/lang/zh-cn.json
```

`targetVersion` 仅选择本体译文的来源版本，并记录在打包记录和发布信息中；生成的 `modinfo.json` 不声明游戏版本依赖，语言包不会因游戏版本不同而被依赖检查阻止加载。本体翻译不计入模组翻译数量，在发布变更表中单独标记为“游戏本体”。`assets/game/lang/zh-cn.json` 由本体翻译独占；若某个模组项目也试图输出该路径，打包会失败并指出冲突来源。

## 译名标准化术语表

术语表网页展示入口：

```text
docs/terminology/
```

网页直接读取 `projects/translation-terminology/zh-cn/*.json` 作为数据源。

译名标准化文件位于：

```text
projects/translation-terminology/zh-cn/
```

每个分类文件都是一个普通 JSON 对象，扁平键值结构：

```json
{
  "temporal gear": "时空齿轮",
  "translocator": "传送器"
}
```

键名为英文术语，值为标准中文译名。

当前简体中文术语文件如下：

```text
overview.json                     标准化概况
blocks.json                       方块
items.json                        物品
creatures-and-entities.json       生物与实体
rocks-minerals-and-metals.json    岩石、矿物与金属
food-farming-and-cooking.json     食物、农业与烹饪
mushroom.json                     蘑菇
crafting-and-processing.json      工艺与加工
mechanical-power.json             机械动力
environment-and-worldgen.json     环境与世界生成
biomes.json                       生物群系
status-stats-and-damage.json      状态、属性与伤害
ui-commands-and-server.json       界面、命令与服务器
temporal-lore-and-story.json      时空、传说与剧情
mod-common-terms.json             模组通用术语
technical-content.json            技术性内容
other.json                        其他
```

Weblate 的文件掩码必须包含 `*` 来表示语言代码，因此每个分类组件应使用如下形式：

```text
projects/translation-terminology/*/blocks.json
projects/translation-terminology/*/items.json
projects/translation-terminology/*/temporal-lore-and-story.json
```

其中 `*` 会匹配当前的 `zh-cn` 目录。新增其他语言时，应放在同一层级，例如 `projects/translation-terminology/en/blocks.json` 或 Weblate 采用的对应语言代码目录。

Weblate 接入时建议将这些文件分别作为 JSON 组件导入，并在组件设置中启用 `Use as a glossary`。不要把 `projects/translation-terminology/*/*.json` 当作单个术语组件的文件掩码使用，因为这些文件名表示分类，不表示语言代码。

## 环境要求

- .NET SDK 10 或更高，另需 .NET 8 运行时执行打包器。
- 将 `VINTAGE_STORY` 设为包含 `VintagestoryAPI.dll` 的游戏目录。汉化包和独立更新器都包含客户端代码，发布构建默认使用 1.22.3 API。

## 本地打包

在仓库根目录运行：

```powershell
dotnet run --project src/Packer -- pack --config config/packer/default.json
```

默认输出文件：

```text
build/中文社区汉化包-<version>.zip
```

产物根目录固定为：

```text
modinfo.json
modicon.png
vscnlangpackbootstrap.dll               （客户端汉化适配和启动更新检查）
LICENSE                                 （MIT 许可证与版权声明）
CONTRIBUTORS.txt                        （按实际入包译文合并的贡献者名单）
assets/vscnlangpack/config/package-record.json  （本次实际入包记录）
assets/game/lang/zh-cn.json             （启用游戏本体翻译时）
assets/<真实modid>/lang/zh-cn.json
```

打包记录包含每份入包译文的资源路径、目标版本、SHA-256 和汉化作者，与译文一起写入 ZIP。根目录的 `CONTRIBUTORS.txt` 汇总实际入包译文署名，并单独列出项目维护与版权方。`LICENSE` 会随每次打包写入 ZIP。保留不同版本的 ZIP，即可比较前后打包结果：

```powershell
dotnet run --project src/Packer -- pack --config config/packer/default.json --package-version 26.11.2
dotnet run --project src/Packer -- describe-release --config config/packer/default.json --package-version 26.11.2 --release-kind release --previous-package build/中文社区汉化包-26.11.1.zip
```

`describe-release` 读取已经生成的当前版本 ZIP，不会重新扫描源文件。首次打包时省略 `--previous-package`，全部内容记为新增；指定的旧包不存在、损坏或记录格式不支持时会报错，不会按首次发布继续。旧 ZIP 没有打包记录时，按其中译文的实际内容比较，无法恢复的旧模组版本和汉化署名会注明未知。

变更表仅列新增、更新和移除项；目标版本、译文内容或汉化署名改变均算更新，未变更项目不列出。游戏本体翻译也参与比较。没有变化时只显示“本次没有翻译变更”。`describe-package` 仍可用于本地查看当前目录的完整打包预览，不用于 Release 表格。

## 构建自动更新器

构建 updater 时需要将 `VINTAGE_STORY` 指向包含 `VintagestoryAPI.dll` 的游戏安装目录：

```powershell
dotnet build src/Updater/Updater.csproj -c Release
dotnet build src/ServerStartup/ServerStartup.csproj -c Release -o build/server-startup
```

更新器模组和启动钩子的输出路径分别为

```text
src/Updater/bin/Release/mod/
build/server-startup/VscnServerStartup.dll
```

## 运行测试

```powershell
dotnet test
python -m unittest discover -s tests/ReleaseWorkflow
```

测试会覆盖路径扫描、版本选择、冲突处理、JSON 校验、zip 输出结构以及 CLI 参数契约。

设置 `VINTAGE_STORY` 后，可用 `dotnet test tests/Updater.Tests/Updater.Tests.csproj` 验证 GitHub 发布附件选择、API 限流回退和旧汉化包升级。

## GitHub Actions

模组最新版本检查由 `.github/workflows/mod-version-check.yml` 在汉化资源变更时、每日定时和手动触发。工作流从汉化目录读取真实模组 ID，查询 Vintage Story 模组库 API，并在 Actions 摘要与构建产物中生成汉化版本和模组库最新版本对照表。

Release 通过 `.github/workflows/release.yml` 手动触发。`game_version` 默认选择 `1.23.0-rc.1`，`include_game_translation` 默认勾选，将该版本的本体翻译加入语言包；取消勾选可只发布模组翻译。`updater_api_version` 独立指定更新器的构建 API，默认保留 `1.22.3`，不影响汉化包的目标版本。API 版本含预发布后缀时会从 `unstable` 目录下载，否则从 `stable` 下载。版本号会按 UTC+8 当前年月和已有标签自动生成，格式为 `YY.M.N`：例如 2026 年 7 月第一次修订为 `26.7.1`；如果当前月份已有最新标签 `v26.7.8`，下一次发布为 `26.7.9`；如果进入 8 月且没有 `v26.8.*` 标签，则从 `26.8.1` 开始。

发布时会下载最近一次已发布的语言包 ZIP（包括预发布，按发布时间选择，跳过草稿），与本次实际打包记录对比，生成仅包含新增、更新和移除翻译的 Release 表格。第一次发布没有旧包时全部列为新增。下载或 API 查询失败会停止工作流，避免误生成全量变更。

ZIP 内的 `README.md` 使用同一份变更说明。Release 说明只列出本次发生变更的译文。模组库最新版本检测由独立工作流生成，不影响 Release 说明。

构建产物为 `中文社区汉化包-<version>.zip`、`中文社区汉化包更新器-<version>.zip` 和独立附件 `VscnServerStartup.dll`。GitHub 发布页用两个中文名显示 ZIP 附件，下载链接分别使用 `vscnlangpack-<version>.zip` 和 `vscnlangpackupdater-<version>.zip`，避免 GitHub 规范化文件名后重名。
