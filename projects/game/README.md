# 游戏本体翻译

每个 Vintage Story 游戏版本使用独立目录，并按最终资源路径存放语言文件：

```text
<game-version>/assets/game/lang/zh-cn.json
<game-version>/assets/game/lang/en.json
<game-version>/assets/game/README.txt
```

在与 `lang` 同级的 `README.txt` 中写一行译者姓名。多名译者用 `、` 分隔，例如 `HansJack、law、Aimli`。Packer 会读取所选版本的名单，将姓名写入包内打包记录，并用于发布说明和本地预览的贡献者统计。

例如，游戏版本 `1.22.3` 的简体中文翻译文件路径为：

```text
projects/game/1.22.3/assets/game/lang/zh-cn.json
```

在 `config/packer/default.json` 的 `gameTranslation` 中指定该版本后，Packer 会将它写入发布包的 `assets/game/lang/zh-cn.json`。该版本仅用于选择译文并记录在打包记录和发布信息中，`modinfo.json` 不声明游戏版本依赖，语言包不限制游戏版本。

不要将本体翻译放到 `projects/assets`。那个目录仅用于模组翻译，且会被模组元数据和版本检查流程扫描。
