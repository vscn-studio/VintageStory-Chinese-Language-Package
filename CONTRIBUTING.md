# 贡献指南

模组翻译资源按模组名、目标模组版本和真实 `modid` 组织；游戏本体翻译按游戏版本独立保存。最终由本地打包器生成一个可直接放入 Vintage Story `Mods` 目录的聚合包 zip。

初次贡献或使用 AI 辅助翻译时，请先看[汉化与校对](#汉化与校对)和[提交前检查](#提交前检查)。仓库给 AI 编辑器的指令见 [AGENTS.md](AGENTS.md)。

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

## 汉化与校对

### 给 AI 准备上下文

1. 写明游戏版本、模组版本、真实 `modid`、需要处理的目录及依赖。用同版本原包的 `modinfo.json`、`assets/<域>/lang/` 和仓库已有译文核对。模组可以拆分多个语言文件，也可能在 `game:` 或其他模组的域下提供兼容条目。
2. 先对照新旧原文找出新增、改义、移除的键，再把对应中文、相邻条目、物品名和手册一起交给 AI。保留已经校正的配方、链接、角色语气和译者署名。合并多份原文前先查重，遇到同键异义时查实际加载来源。
3. 按玩法分批校对。把同一道工序的材料、半成品、成品、操作提示和任务台词放在一起读。比照目标版本本体、[术语表](projects/translation-terminology/zh-cn)及依赖模组，逐处确认一词多义的情况。
4. 英文文件不全时，查同版本原包、其他语言、配方、配置和调用位置。历史中文独有键可能来自兼容补丁或代码。仍缺依据时保留原译，在 PR 中列出键名和疑问，避免按猜测补写或删除。

可以把以下内容连同目标文件发给 AI，先填好方括号中的信息。

```text
请阅读 AGENTS.md 和 CONTRIBUTING.md。目标为 [游戏版本]、[模组名及版本]，只处理 [目录或键名]。
同版本原包在 [路径]，相关依赖为 [模组及版本]。按键对照新增和变更内容，沿用已有正确译文。
先查游戏中的物品名与实际操作，再翻译玩家可见文本。逐项核实配方、任务、数值、单位、按键和链接。
核对键名、重复键、占位符及其参数含义、富文本和最终打包内容。保留原署名，本次贡献者为 [姓名与主页]。
提交前列出偏离英文原文的依据、实际运行的检查和仍需确认的条目。
```

### 验证玩家实际看到的文本

- **操作和配方**。顺着“拿什么、对准什么、按什么、持续多久、得到什么”走一遍。核实主副手、按住和单击、普通操作和潜行操作。按任务触发条件查交付物，按配方查自己制作的材料。合成栏里同一个字母出现多次，要将格数乘以每格数量。分阶段建造还要说明是否含主方块和外围结构。
- **数值和状态**。区分升、份、件、堆、游戏小时和现实时间，核对温度的正负号、区间端点、倍率及默认配置。译文与英文说明冲突时，记录同版本配置路径、配方名或调用位置，让审阅者能复查。整合包覆盖了默认值时，注明适用范围。
- **占位符**。逐键比较原文与译文中每种占位符的完整写法和出现次数。保留 `{0}`、`{1:0.#}`、`{0:F0}`、`{global.quest-seafarer-drake-tradeship-boards-progress}` 等标记。语序调整后，用一组能区分各参数的值试填，例如水、每秒 2 升、80°C。若文案出现“压力 80°C”，应回查传参。
- **富文本和换行**。保留标签嵌套、属性、颜色、`<hk>` 内的按键标识和 `<icon>` 资源名。JSON 文件中的 `\n` 解析为换行，`\\n` 会显示反斜杠和字母 n。按原文段落和界面用途处理 `<br>`，检查截断、句中断行、零宽字符及 `[[术语0]]` 等临时标记。
- **手册链接**。`handbook://` 指向具体页面，核对域、物品或方块类型、变体及实际收录的页面。保留有效直链。`handbooksearch://` 使用能搜到目标的中文名称。核对链接文字和目标是否对应，尤其是同一句里有多个链接时。若原链接失效，先查注册变体，再选择有效直链或可验证的检索词，并在 PR 中说明。
- **中文表达**。物品名保留材质、颜色、加工阶段和品质，组合名称要读完整，避免“鸡蛋蛋黄”“塞塞子的”。特质名和效果分别处理，例如“礼貌”是特质名，提示写“‘礼貌’特质的惩罚已解除”。角色对白可保留原有幽默，参考 [趣味文案修订](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/commit/3eeec867d21951d6a50dd6d08d9217bd34fde331)与[角色口吻修订](https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/commit/5d8ea982ccd1461395bf03e066da61cb79f42a05)。

### 15 个 PR 中的校对实例

下表取自 #22～#26、#28～#37 的提交与后续校订。示例用量和操作对应当时的模组版本，升级时重新核对。

| PR | 校对场景 | 可复查的例子 |
| --- | --- | --- |
| #22、#28 | 材质与成套变体 | Bricklayers 的 `opaque-white` 要同时表达“不透明”和“白色”。Rustbound Magic 的手环、项链、阶级和效果应与手册链接指向的装备逐项相符。 |
| #23、#25 | 手册导航 | 检查熊船首像、纸包弹等带属性的物品能否打开。FoodShelves 已有效的直链应保留，避免整批改成搜索。 |
| #24、#26 | 版本和署名 | 新版本单独建档。以实际入包的资源目录为准，逐行保留原作者与主页，追加本次贡献者，检查同名纯文本和链接是否重复。 |
| #29、#30 | 配方动作 | 永续炖羹要写清从碗倒回锅中的方向与限制。厨艺火炮 dev.36 分离蛋清用 Shift，可查 `BehaviorEggCrack.cs`。 |
| #31～#33 | 跨模组烹饪 | 区分一锅的投入和每份的用量。食品扩展核心 dev.20 的橡子咖啡每份橡子粉配 0.5 升水。分别核对餐食模块的份数、核心的树液和厨师秘籍的树脂采集条件。 |
| #34 | 任务与制作 | Seafarer 0.5.15 的 `config/quests/drake-tricks.json` 要求交普通亚麻布 20 块、生脂肪块 6 块。自行制作按 `recipes/barrel/oiled-canvas.json` 每 4 块布配 1 升油，密封 24 小时。 |
| #35 | 参数与建造成本 | PPEX 0.6.4 的 `pipe-info-flow` 第三个参数是温度，压力另行显示。按 `blocktypes/engine/` 下的 `stages` 累加，瓦特和康沃尔引擎放置主方块后分别需要 4 和 46 块金属板。 |
| #36、#37 | 批量替换与发布 | `raspberry` 对齐“树莓”，食物 `pie` 用“馅饼”。核对“斯佩耳特”在谷物、酒类、模组、术语表及 ZIP 中的写法，检查实际选中的本体版本。 |

## 提交前检查

1. 以 UTF-8 严格解析中文 JSON，检查根对象、重复键、空译文和漏译。比较同版本源文件与译文的键集合，保留大小写、通配符、域前缀和原有拼写。重复键要在转成字典之前检查。检查差异时区分新增、删除和只改译文的键。
2. 逐条检查本次修改的占位符、链接、富文本、数字和单位。抽查最容易混淆的变体，实际代入名称和数值，读一遍完整提示。可以先在目标目录检索疑点，再逐条判断。

   ```powershell
   rg -n -F -e '[[术语' -e '\\n' projects/assets/seafarer/0.5.15/seafarer/lang/zh-cn.json
   git diff --check HEAD
   git diff --stat HEAD
   ```

3. 按下文的[环境要求](#环境要求)运行[测试](#运行测试)并[实际打包](#本地打包)。在 ZIP 的 `assets/vscnlangpack/config/package-record.json` 中按 `path` 核对版本和贡献者，再打开相应的 `zh-cn.json` 核对关键译文。更新本体目标版本时，同时核对本地 `gameTranslation.targetVersion` 和发布工作流的 `game_version`。
4. PR 描述列出目标版本、改动范围、偏离原文的原因与依据、验证结果及待确认项。区分脚本检查、打包和游戏内实测。涉及交互时，写出复现步骤及预期显示，便于他人复测。

<details>
<summary>用 Python 3 检查重复键、缺失条目、占位符和热键</summary>

从仓库根目录运行下列示例，把 `folder` 换成待查的语言目录。适用于成对的、值为字符串的标准 JSON 文件。若上游文件含注释、跨行字符串或按主题拆分，请先按游戏读取方式在临时目录整理对照数据，保留原包文件。输出的差异需要结合模组上下文复核。

```python
from collections import Counter
from pathlib import Path
import json
import re

def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"重复键 {key}")
        result[key] = value
    return result

def load(name):
    data = json.loads((folder / name).read_text(encoding="utf-8-sig"), object_pairs_hook=unique)
    if not isinstance(data, dict):
        raise ValueError(f"{name} 的根节点必须是对象")
    return data

folder = Path("projects/assets/ppex/0.6.4/ppex/lang")
source = load("en.json")
translated = load("zh-cn.json")
print("中文缺少", sorted(source.keys() - translated.keys()))
print("中文独有", sorted(translated.keys() - source.keys()))
pattern = re.compile(r"\{[^{}\n]+\}|<hk>[^<]+</hk>")
for key in sorted(source.keys() & translated.keys()):
    before = Counter(pattern.findall(source[key]))
    after = Counter(pattern.findall(translated[key]))
    if before != after:
        print(key, "缺少", before - after, "多出", after - before)
```

</details>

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
