# 中文社区汉化包更新器

`vscnlangpackupdater` 会在游戏客户端启动后从 GitHub Releases 检查并下载最新版中文社区汉化包（`vscnlangpack`）。汉化包也会从同一发布页补装或更新这个更新器。

独立服务器安装新版汉化包或更新器任意一个 ZIP 后，会在加载模组资源前检查两个包，等待下载、校验和安装完成，再继续开服。两者同时安装时也只检查一次。服务器会跳过已禁用的模组和仅支持客户端的发布包。

两个模组均设置 `side: universal`、`requiredOnClient: false` 和 `requiredOnServer: false`，允许客户端或服务器单独安装。独立服务器加载后将它们标为服务端本地模组，玩家可以使用不同版本的汉化包。

两个模组都使用 GitHub 标记为最新正式版的发布标签，并下载各自对应的 ZIP。更新程序按配置顺序尝试加速通道，在每个通道先查询 Release API，再尝试最新发布页的标签跳转。通道用尽后还会查询项目的 `vscn.studio` 发布接口。

安装时按加载器报告的来源路径和包内 `modinfo.json` 识别模组 ID 和版本，支持改名的 ZIP 和自定义模组目录。新装写入当前数据目录的 `Mods`，升级则先在原目录校验并安装新包，然后清理同 ID 的旧包。解包目录移入搜索目录旁的 `VscnModBackups`。客户端会跳过 `ModsByServer` 下的联机缓存。自动补装或更新汉化包后，客户端会刷新当前世界的简体中文译文，重启游戏后加载新版代码。只装了旧版纯内容汉化包时，首次需手动换入新版汉化包或新版更新器。

## 游戏内手动更新

安装带有此指令的汉化包或更新器后，在单人或联机世界的聊天框输入 `.vscnupdate`。开头用英文句点。指令在本机检查两个包的最新正式版，下载并校验需要更新的 ZIP，在聊天框显示各自的结果。检查进行中再次输入会提示稍后重试。

检查成功后会重新载入简体中文译文。已有的新版汉化包也能直接刷新。打开过的手册和界面可能需要关闭后重开，缓存的文字和新版 DLL 随重启游戏生效。`enabled` 设为 `false` 时仍可手动更新，客户端已禁用的模组会跳过。

## 开服前更新

**直接安装 ZIP**。将新版汉化包或更新器放进 `Mods`。独立服务器会在 `StartPre` 阶段完成更新，将新版语言文件交给游戏本次加载。游戏在这个阶段之前已经载入了模组 DLL，代码更新随下次启动生效。从 27.1.3 及以前的版本升级时，首次请手动替换至少一个 ZIP，或使用下面的启动钩子。

单人游戏由内置服务器在 `StartPre` 阶段检查、下载并校验两个包。客户端和内置服务器共用进程，客户端还会扫描一次模组。更新器等这次扫描结束再替换 ZIP，避免重复载入不同版本的同名 DLL。两端都在读取语言文件前切换到新版资源。连接远程服务器时，客户端仍按本地配置独立检查。

**在扫描模组前更新 DLL 和语言文件**。从 GitHub Releases 下载 `VscnServerStartup.dll`，放到独立服务器或游戏程序目录。两个模组 ZIP 放在原来的模组目录。将下面的环境变量写入开服脚本或服务面板的进程环境，保留原来的启动参数。

Windows 批处理文件与服务器程序放在同一目录时，可这样启动。

```bat
@echo off
setlocal
set "DOTNET_STARTUP_HOOKS=%~dp0VscnServerStartup.dll"
"%~dp0VintagestoryServer.exe" %*
```

在服务器程序目录中使用 PowerShell 时，可这样启动。

```powershell
$env:DOTNET_STARTUP_HOOKS = (Resolve-Path .\VscnServerStartup.dll).Path
.\VintagestoryServer.exe
```

单人游戏也可以使用同一个钩子。启动客户端前设置 `DOTNET_STARTUP_HOOKS`，然后运行 `Vintagestory.exe`。使用启动器时，在对应实例的环境变量中填入钩子的绝对路径。每次打开本地世界时，内置服务器会先完成更新，再扫描模组。已在当前进程中载入过的 DLL 需要重启游戏才能换新。连接远程服务器时仍由客户端自行检查。

Linux 在服务器程序目录中运行以下命令。

```sh
DOTNET_STARTUP_HOOKS="$PWD/VscnServerStartup.dll" dotnet VintagestoryServer.dll
```

服务面板中请填写 DLL 的绝对路径。已有其他启动钩子时，将路径追加到原值，Windows 用 `;` 分隔，Linux 用 `:` 分隔。移除 DLL 前先从启动配置中移除该路径。

两种方式都读取服务器实际使用的模组目录，包括 `--dataPath`、`ModPaths` 和 `--addModPath`。缺少的包优先安装到数据目录的 `Mods`。自定义搜索路径排除了该目录时，安装到首个自定义模组目录。更新失败或超时后服务器继续加载本地模组。

在 `Logs/server-main.log` 搜索 `[VSCN]`。使用启动钩子时，检查记录出现在 `Will search the following paths for mods` 之前。直接安装 ZIP 时，检查记录出现在 `External Origins in load order` 之前。`[VSCN] 本次启动已加载` 会标明实际加载的包版本或新切换的语言资源版本。

## 构建

将 `VINTAGE_STORY` 设置为包含 `VintagestoryAPI.dll` 的 Vintage Story 安装目录，然后运行。面向 Vintage Story 1.22.x 的代码模组目前需要 .NET 10 SDK。

```powershell
dotnet build src/Updater/Updater.csproj -c Release
dotnet build src/ServerStartup/ServerStartup.csproj -c Release -o build/server-startup
```

模组文件会复制到：

```text
src/Updater/bin/Release/mod/
```

发布更新器时，将该 `mod` 目录中的内容打包为 `中文社区汉化包更新器-<版本>.zip`，并单独上传 `build/server-startup/VscnServerStartup.dll`。

## 配置

客户端和独立服务器首次启动时各自在数据目录写入 `ModConfig/vscnlangpackupdater.json`。将 `enabled` 设为 `false` 可关闭本机自动更新。`checkDelayMilliseconds` 只用于客户端连接远程服务器后的后台检查，默认延迟 3 秒。独立服务器和单人游戏在启动阶段立即检查，两个包共用 `serverStartupTimeoutSeconds` 指定的网络等待时间，默认 45 秒，可设为 5 到 600 秒。

```json
{
  "enabled": true,
  "checkDelayMilliseconds": 3000,
  "httpTimeoutSeconds": 30,
  "serverStartupTimeoutSeconds": 45,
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

镜像下载的 ZIP 会与 GitHub 或 `vscn.studio` 发布接口提供的 SHA-256 核对。某个镜像下载或校验失败时，更新程序会清理临时文件并尝试下一通道。无法获取对应附件的发布方摘要时，更新程序直接从 GitHub 下载。安装前还会检查文件大小、ZIP 路径、条目数量、解压大小、模组 ID 和版本。

默认安装名为 `中文社区汉化包-<版本>.zip` 和 `中文社区汉化包更新器-<版本>.zip`。`assetFilePrefix` 和 `assetFileSuffix` 控制汉化包的本地文件名。原来的默认英文前缀会自动迁移，自定义前缀与清理偏好会保留。升级后会自动移除旧模组库专用的 `downloadCdnHost` 设置。
