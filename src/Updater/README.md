# VSCN 汉化包自动更新器

`vscnlangpackupdater` 是一个客户端代码模组，用于在游戏启动后自动检查并下载最新版 VSCN Vintage Story 汉化包。

更新器从官方模组库的 `/api/mod/vscnlangpack` 检查并补装或更新汉化包。新版汉化包自带客户端模块，从同站的 `/api/mod/vscnlangpackupdater` 检查并补装或更新独立更新器。两个 ZIP 分别使用官方模组库中各自的最高包版本号。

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

发布自动更新器时，将该 `mod` 目录中的内容打包为 `中文社区汉化包自动更新器-<版本>.zip`。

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
  "downloadCdnHost": "",
  "assetFilePrefix": "中文社区汉化包-",
  "assetFileSuffix": ".zip"
}
```

`downloadCdnHost` 默认为空，直接使用官方文件地址。需要加速时可填写 `cdn.example.com` 或 `https://cdn.example.com:8443`。CDN 须代理官方模组站的 `/download/` 路由。例如，文件编号为 `142542` 时，更新器会请求 `https://cdn.example.com/download/142542/VintageStory-Chinese-Language-Package-26.11.9.zip`。版本查询始终使用官方 API。

`httpTimeoutSeconds` 默认为 30 秒，适用于等待响应头或下一段数据。主机有多个地址时，更新器会交错尝试 IPv4 和 IPv6，使用先连通的地址。超时提示会显示主机和操作，例如查询版本或下载 ZIP。详细错误记录在 `Logs/client-main.log`。

域名无效或无法构造 CDN 路径时使用官方地址。CDN 超时、下载失败或 ZIP 校验失败时也会回退到官方文件。下载和重定向使用 HTTPS，安装前会检查文件大小、ZIP 路径、条目数量、解压大小，以及包内的模组 ID 和版本。

默认安装名为 `中文社区汉化包-<版本>.zip` 和 `中文社区汉化包自动更新器-<版本>.zip`。`assetFilePrefix` 和 `assetFileSuffix` 控制新汉化包的文件名。原来的默认英文前缀会自动迁移，自定义前缀与清理偏好会保留。旧配置中的 GitHub 下载地址和代理设置会在下次启动时移除。
