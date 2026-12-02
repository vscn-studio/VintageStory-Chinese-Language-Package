# 游戏本体翻译

每个 Vintage Story 游戏版本使用独立目录，并按最终资源路径存放语言文件：

```text
<game-version>/assets/game/lang/zh-cn.json
<game-version>/assets/game/lang/en.json
<game-version>/assets/game/README.txt
```

在与 `lang` 同级的 `README.txt` 中每行写一位译者。社区成员可写为 `[HansJack](https://vintagestory.top/u/hansjack)`，没有主页链接时只写姓名。打包器将所选版本的姓名和主页写入包内记录，供发布说明和本地预览使用。

例如，游戏版本 `1.22.3` 的简体中文翻译文件路径为：

```text
projects/game/1.22.3/assets/game/lang/zh-cn.json
```

在 `config/packer/default.json` 的 `gameTranslation` 中指定该版本后，Packer 会将它写入发布包的 `assets/game/lang/zh-cn.json`。该版本仅用于选择译文并记录在打包记录和发布信息中，`modinfo.json` 不声明游戏版本依赖，语言包不限制游戏版本。

不要将本体翻译放到 `projects/assets`。那个目录仅用于模组翻译，且会被模组元数据和版本检查流程扫描。
