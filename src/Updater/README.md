# 中文社区汉化包更新器

`vscnlangpackupdater` 会在游戏客户端启动后从 GitHub Releases 检查并下载最新版中文社区汉化包（`vscnlangpack`）。汉化包也会从同一发布页补装或更新这个更新器。

两个模组都使用 GitHub 标记为最新正式版的发布标签，并下载各自对应的 ZIP。客户端按配置顺序尝试加速通道，在每个通道先查询 Release API，再尝试最新发布页的标签跳转。通道用尽后还会查询项目的 `vscn.studio` 发布接口。

安装时按加载器报告的来源路径和包内 `modinfo.json` 识别模组 ID 和版本，支持改名的 ZIP 和自定义模组目录。新装写入玩家的 `Mods`，升级则先在原目录校验并安装新包，然后清理同 ID 的旧包。解包目录移入搜索目录旁的 `VscnModBackups`。客户端会提示重启。只装了旧版纯内容汉化包时，首次需手动换入新版汉化包或新版更新器。

## 构建

将 `VINTAGE_STORY` 设置为包含 `VintagestoryAPI.dll` 的 Vintage Story 安装目录，然后运行。面向 Vintage Story 1.22.x 的代码模组目前需要 .NET 10 SDK。

```powershell
dotnet build src/Updater/Updater.csproj -c Release
```

模组文件会复制到：

```text
src/Updater/bin/Release/mod/
```

发布更新器时，将该 `mod` 目录中的内容打包为 `中文社区汉化包更新器-<版本>.zip`。

## 配置

模组首次启动时会写入 `ModConfig/vscnlangpackupdater.json`。

```json
{
  "enabled": true,
  "checkDelayMilliseconds": 3000,
  "httpTimeoutSeconds": 30,
  "notifyWhenUpToDate": false,
  "notifyOnFailure": true,
  "deleteOldPackages": true,
  "githubUrlTemplates": [
    "https://ghproxy.net/{url}",
    "https://gh-proxy.org/{url}",
    "https://v4.gh-proxy.org/{url}",
    "https://v6.gh-proxy.org/{url}",
    "https://axisnow.gh-proxy.org/{url}",
    "https://v6.gh-proxy.com/{url}",
    "https://hk.gh-proxy.com/{url}",
    "https://cdn.gh-proxy.com/{url}",
    "https://edgeone.gh-proxy.com/{url}",
    "{url}"
  ],
  "assetFilePrefix": "中文社区汉化包-",
  "assetFileSuffix": ".zip"
}
```

`httpTimeoutSeconds` 默认为 30 秒，适用于等待响应头或下一段数据。主机有多个地址时，更新器会交错尝试 IPv4 和 IPv6，使用先连通的地址。超时提示会显示主机和操作，例如查询版本或下载 ZIP。详细错误记录在 `Logs/client-main.log`。

`githubUrlTemplates` 同时控制查询和下载的顺序。可调整上述加速地址的顺序或只保留 `["{url}"]` 以直连 GitHub。`{url}` 代表完整原始地址，`{escapedUrl}` 代表 URL 编码后的地址。升级时会补上直连通道，并清理已停用的旧加速地址。

镜像下载的 ZIP 会与 GitHub 或 `vscn.studio` 发布接口提供的 SHA-256 核对。某个镜像下载或校验失败时，客户端会清理临时文件并尝试下一通道。无法获取对应附件的发布方摘要时，客户端直接从 GitHub 下载。安装前还会检查文件大小、ZIP 路径、条目数量、解压大小、模组 ID 和版本。

默认安装名为 `中文社区汉化包-<版本>.zip` 和 `中文社区汉化包更新器-<版本>.zip`。`assetFilePrefix` 和 `assetFileSuffix` 控制汉化包的本地文件名。原来的默认英文前缀会自动迁移，自定义前缀与清理偏好会保留。升级后会自动移除旧模组库专用的 `downloadCdnHost` 设置。
