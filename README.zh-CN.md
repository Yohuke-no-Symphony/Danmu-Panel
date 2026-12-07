<p align="center">
  <img src="Sources/Yohuke.DanmuPanel/Assets/favicon.png" width="112" alt="Yohuke Danmu Panel 图标" />
</p>

<h1 align="center">Yohuke Danmu Panel</h1>

<p align="center">面向 B 站主播的跨平台弹幕阅读台</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.ja-JP.md">日本語</a>
</p>

<p align="center">
  <a href="#亮点">亮点</a> · <a href="#开发快速开始">开发快速开始</a>
</p>

![Yohuke Danmu Panel 阅读工作台](Screenshots/1.png)

## 亮点

- **专注阅读**：弹幕、SC、礼物与大航海独立展示，支持弹幕置顶和未读管理。
- **自由布局**：面板可停靠、分栏、浮动及保存布局，主窗口与浮动窗口均可独立置顶。
- **多房间管理**：按工作区组织直播间，独立保存阅读状态，支持导入和导出 Danmu Neo 工作区文件。
- **B 站登录**支持在设置 → 账号中使用应用内扫码、短信验证码或内嵌浏览器。
- **翻译与拼音**：通过 OpenAI-compatible API 翻译弹幕和 SC，支持术语表与缓存；用户名、礼物名及弹幕与 SC 正文可显示本地拼音，弹幕与 SC 正文开关独立。所有注音共用逐字上下对齐（默认）或整句拼音排版，悬停汉字可高亮对应音节。弹幕、SC、礼物、大航海和红包面板支持统一文字缩放（50%–500%，默认 100%）。拼音可在面板倍率基础上额外缩放至 100%–200%，默认 100%。
- **随时继续**：SQLite 保存消息、译文、置顶和已读状态，提供浅色／深色主题与中、英、日三语界面。
- **更新检查**：启动后检查新的正式版本；设置 → 更新可关闭启动检查或手动检查，更新提示可跳转 GitHub 发布页下载。
- **设置迁移与分享**：设置 → 数据管理可导入、导出 `.dnsettings.json` 文件，包含外观、配色方案、阅读、翻译、术语表和更新偏好，并保留完整 API Key。账号、工作区、布局与消息记录独立保存；导入确认后立即生效并关闭设置窗口。

## 开发快速开始

安装 **.NET 10 SDK**，在仓库根目录运行：

```sh
dotnet restore Sources/Yohuke.DanmuPanel.sln
dotnet run --project Sources/Yohuke.DanmuPanel/Yohuke.DanmuPanel.csproj
```

按修改模块筛选测试，例如工作台窗口：

```sh
dotnet test Sources/Yohuke.DanmuPanel.Tests/Yohuke.DanmuPanel.Tests.csproj --filter FullyQualifiedName~Windowing.ShellWindowTests
```

## 鸣谢

图标上的角色由 @hshjbbnd 绘制，形象来源为[椎名菜羽](https://space.bilibili.com/623441612)。

## 许可

基于 Danmu Neo，采用 [GPL-3.0](LICENSE) 许可。第三方组件保留各自许可。

## 从源码构建

打开 `Sources/Yohuke.DanmuPanel.sln` 或运行 `release.ps1` 前，请初始化共享的 Bilibili Core 子模块。

```sh
git submodule update --init --recursive
```

### 生成发布包

使用 .NET 10 SDK 和 PowerShell 7.2 或更高版本。在 macOS 上安装 NSIS 编译器后，运行默认发布命令即可同时生成 Windows x64 安装包和 macOS ARM64 DMG。

```sh
brew install makensis
pwsh -NoProfile -File ./release.ps1
```

在 Windows 上，默认发布命令生成 Windows x64 安装包。Windows 安装包需要 NSIS 3.11 或更高版本。脚本依次查找 `-NsisPath` 指定的编译器、`PATH` 中的 `makensis` 和 Windows 上 Program Files 下的标准安装目录。

```sh
pwsh -NoProfile -File ./release.ps1 -RuntimeIdentifier win-x64
pwsh -NoProfile -File ./release.ps1 -RuntimeIdentifier osx-arm64
```

通过 `-RuntimeIdentifier` 可单独生成指定平台的包，`osx-arm64` 需要在 macOS 上执行。所选目标的 `Yohuke-Danmu-Panel-<版本>-win-x64-setup.exe` 和 `Yohuke-Danmu-Panel-<版本>-osx-arm64.dmg` 默认写入 `Artifacts/Publish`。`-Clean` 会清空整个输出目录。使用 `-SkipRestore` 时，需提前还原所有所选目标的依赖。
