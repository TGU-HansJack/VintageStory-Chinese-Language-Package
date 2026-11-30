# VSCN Vintage Story 汉化包

这是一个面向 Vintage Story 游戏本体与模组汉化的聚合语言包仓库。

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
3. 启动游戏后，语言包会以 `vscnlangpack` 这个模组 ID 被识别，并覆盖你已安装且受支持模组的对应简体中文语言文件。
4. 客户端会从官方模组库补装缺少的配套模组，看到安装提示后重启游戏。

## 自动更新模组

客户端加载新版汉化包后会从官方模组库检查并补装或更新 `vscnlangpackupdater`。独立更新器同样会补装或更新 `vscnlangpack`。两者分别按模组 ID 和版本比较，已有安装按加载器提供的实际来源路径定位，并核对 ZIP 或解包目录中的 `modinfo.json`。

缺失的模组安装到玩家的 `Mods`。已有模组在原目录下载安装，文件校验成功后清理同 ID 的旧包，再提示重启游戏。旧的解包目录会移入模组搜索目录旁的 `VscnModBackups`，保留玩家放入的额外文件。只有旧版纯内容汉化包的玩家，首次需要安装一次新版汉化包或新版更新器。

`ModConfig/vscnlangpackupdater.json` 的 `downloadCdnHost` 默认是空字符串，表示直连官方文件地址。需要加速时填写代理官方 `/download/` 路由的域名，例如 `cdn.example.com` 或 `https://cdn.example.com:8443`。CDN 下载或文件校验失败时会重试官方地址。完整配置见[更新器说明](src/Updater/README.md)。

## 参与贡献

提交模组或游戏本体翻译、维护术语表、构建和发布汉化包的步骤见[贡献指南](CONTRIBUTING.md)。
