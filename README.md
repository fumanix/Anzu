<p align="center">
  <img src="assets/brand/png/anzu-128.png" width="88" alt="Anzu 红帽图标">
</p>

<h1 align="center">Anzu</h1>

<p align="center"><strong>Windows 键盘启动器</strong><br>
按下 <kbd>Alt</kbd> + <kbd>Space</kbd>，用一个搜索框打开应用、查找文件、计算和翻译。</p>

<p align="center">
  <a href="https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Setup-0.0.7-x64.exe"><strong>下载 Windows x64 正式版 · 2.73 MiB</strong></a>
  · <a href="https://github.com/fumanix/Anzu/releases">所有版本</a>
  · <a href="docs/anzu-plugins.md">插件指南</a>
  · <a href="packaging/README.md">安装与打包</a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/calculator.png">
    <img src="docs/images/calculator-light.png" alt="在 Anzu 中直接计算，按回车复制结果" width="620">
  </picture>
</p>

**想打开微信，记得拼音首字母就够了。** 输入 `wx`，选中微信，按 Enter 启动。找文件时输入文件名，看路径区分同名文档。想打开所在文件夹，按 Ctrl + Enter 即可。

Anzu 可以独立使用。默认通过 Windows Search 查找已索引的本机文件，也可以接入已运行的 Everything。无需安装 Listary。

## 第一次使用

1. 从 [GitHub Releases](https://github.com/fumanix/Anzu/releases/tag/v0.0.7) 下载以 `-x64.exe` 结尾的安装包。当前正式版为 **0.0.7**，使用开发自签名证书，Windows 可能显示“未知发布者”。请核对[校验值](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Setup-0.0.7-x64.exe.sha256)，无需导入证书。
2. 运行向导并授权安装。默认目录为 `C:\Program Files\Anzu`，首次安装可以更改。2.73 MiB 的安装包不含运行时。缺少 x64 .NET 10 桌面运行时时，向导会提示从微软获取。
3. 从开始菜单启动 Anzu，按 **Alt + Space** 唤起。若与其他启动器冲突，从托盘打开偏好设置，在“常规”里重新录制热键。主题和强调色也可以在“常规 → 外观”中更改。

## 在搜索框里试一试

| 想做什么 | 输入 | 接下来 |
| --- | --- | --- |
| 打开应用 | `微信`、`weixin` 或 `wx` | 用中文、拼音或首字母搜索已安装的应用 |
| 查找文件 | `会议纪要` | 根据路径选文件，按 Ctrl + Enter 定位 |
| 浏览目录 | `/`、`~` 或 `D:\` | 查看磁盘、个人文件夹或指定目录，进入后继续输入筛选 |
| 随手计算 | `0.1+0.2` 或 `=24*365` | 按 Enter 复制计算结果 |
| 翻译文字 | `fy hello` 或 `fy ja 你好` | 停顿 0.5 秒自动翻译，按 Enter 复制译文 |
| 打开终端 | `cmd`、`psh` | 管理员模式用 `cmda` 或 `psha` |
| 创建空文件 | `touch 会议记录.md` | 在资源管理器中唤起 Anzu，文件已存在时不会覆盖 |
| 关机或重启 | `shutdown`、`reboot` | 需要二次确认，默认取消 |
| 关闭应用 | `kill 微信` | 按 Ctrl + K 核对进程，再按需请求关闭主窗口 |
| 查端口占用 | `port 8080` | 查看本机 TCP 监听和 UDP 占用，按 Enter 复制 PID |

应用、文件和文件夹在名称下显示路径。桌面应用显示程序路径，仅有 Windows 应用标识时显示系统启动地址。按住 Ctrl 或 Shift 可在右侧查看定位或复制提示。常规搜索默认隐藏 EXE、安装包和快捷方式文件，需要时可以输入 `.exe`、`.msi` 等扩展名或直接浏览目录。

### 常用快捷键

| 按键 | 作用 |
| --- | --- |
| **↑ / ↓**、**Enter** | 选择并执行当前结果 |
| **Alt + 1 … 6** | 执行当前可见的第 1 至 6 项 |
| **Ctrl + K** | 查看所选结果的操作，例如打开文件位置、复制路径或设为首选 |
| **Ctrl + Enter**、**Shift + Enter** | 定位文件或复制路径。在进程列表中 Shift + Enter 复制 PID |
| **Esc** | 清空输入、返回上一级或收起搜索框 |
| **Ctrl + ,**、**F1** | 打开偏好设置、查看快捷键帮助 |

## 命令与插件

在“偏好设置 → 命令”中开关七个常用命令或修改关键词。点击“预览命令效果”即可查看当前配置下的结果，预览时不会执行命令。终端默认在唤起时的本地资源管理器目录打开，未识别到目录时使用用户主目录。

在“偏好设置 → 插件”中分别开关翻译、进程管理和端口查询。输入**关键词和空格**才进入插件，单独输入 `fy` 仍按普通关键词搜索。

**试用外部插件**　进入“插件 → 添加示例”，打开开关。输入 `gh Anzu` 搜索 GitHub，或输入 `hi 小明` 按 Enter 复制问候语。

**安装第三方插件**　点“打开插件目录”，将含 `plugin.json` 的文件夹放入，点“刷新”并开启。外部插件支持网站搜索和文本复制。可下载[示例模板](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Plugin-Templates-0.0.7.zip)或查看[配置说明](docs/anzu-plugins.md)。

<details>
<summary>查看命令和插件设置界面</summary>

![常规设置与外观](docs/images/preferences.png)

![常用命令](docs/images/commands.png)

![内置插件与外部插件设置](docs/images/plugin-list.png)

![翻译设置](docs/images/translation-settings.png)

</details>

- **快速翻译**　在“插件 → 快速翻译 → 设置”选择 DeepSeek、通义千问、Azure 或百度翻译，保存对应服务的密钥后点击“试译”。自动翻译仅将原文发送至选定服务，可单独关闭以改用 Enter 提交。详见[配置与隐私](docs/anzu-plugins.md#翻译与隐私)。
- **进程管理** 按可执行文件路径分组。遇到同名应用时，按 Ctrl + K 核对 PID 和路径，或用 `kill 1234` 精确选择。默认请求正常关闭，强制结束需要确认，未保存的内容可能丢失。
- **端口查询** 仅读取本机端口信息。关闭进程管理后，端口查询保留只读和复制功能。

## 更新与个人数据

- **旧版首次升级**　使用 0.0.5 或更早版本时，请先从托盘退出 Anzu，运行 0.0.7 安装程序，沿用原目录，保留个人设置。
- **从 0.0.6 升级**　可直接在应用内更新。若要同时去掉控制面板名称中的版本号和“（自签名）”后缀，请退出 Anzu 并用 0.0.7 安装包覆盖安装。版本号仍显示在版本列中。
- **自动检查更新**　从 0.0.6 起，默认每天向 GitHub 查询一次正式版。按 `Ctrl + ,` 打开“偏好设置 → 关于”，可关闭自动检查或手动检查。托盘菜单也支持检查更新。
- **立即更新**　发现新版后，点击“立即更新”才会下载签名更新包。Anzu 校验后请求 Windows 管理员授权，只替换有变化的应用和内置插件文件，完成后自动重启。无需另行下载安装程序。
- **卸载与重装**　从托盘退出 Anzu，再通过控制面板卸载。安装向导支持重用空目录。如果发现能识别的旧程序文件，向导会询问是否先备份。包含其他文件或目录链接时，请先检查目录或另选安装位置。

![版本与更新](docs/images/about.png)

**从预览版升级**　Anzu 从首个正式版 `0.0.1` 起重新编号。此前的 `1.0.0-preview.*` 属于早期预览系列。请以 [GitHub 最新正式版](https://github.com/fumanix/Anzu/releases/latest) 为准。

设置、使用频次和首选项保存在 `%LOCALAPPDATA%\Anzu`。卸载会保留个人配置。如需清除记录或翻译密钥，请在卸载前分别使用“常规 → 清理记录”和“插件 → 快速翻译 → 设置 → 选择对应服务 → 移除密钥”。

## 从源码构建

在 Windows x64 上安装 .NET 10 SDK，在仓库根目录运行以下 PowerShell 命令。

```powershell
dotnet restore Anzu.slnx -m:1
dotnet build Anzu.slnx -c Release --no-restore -m:1
dotnet test tests/Anzu.Core.Tests -c Release --no-build
.\Start-Anzu.cmd
```

应用使用 C# 和 WPF。六个项目及必要的上游文件已包含在仓库中，无需克隆完整的上游项目。

| 位置 | 内容 |
| --- | --- |
| [桌面应用](src/Anzu.App) | 搜索框、结果列表、热键、应用目录和文件搜索 |
| [核心库](src/Anzu.Core) | 查询状态、计算器、插件注册和动作约束 |
| [翻译插件](src/Anzu.Plugins.Translation) · [本机工具](src/Anzu.Plugins.SystemTools) | 翻译服务、进程管理和端口查询 |
| [测试](tests) · [打包脚本](packaging) | 核心测试、WPF 界面检查、安装器和开发签名 |

内置插件位于安装目录下的 `plugins`，随应用升级。外部插件位于 `%LOCALAPPDATA%\Anzu\plugins`，按用户独立保存，覆盖升级保留。Anzu 仅读取外部插件的 JSON 配置，不执行第三方 DLL、EXE 或脚本。见[插件开发说明](docs/anzu-plugins.md)。

## 致谢与第三方声明

Anzu 使用了 [Flow Launcher 与 Wox 的 MIT 许可代码](vendor/Flow.Launcher/LICENSE)，包括改造后的单实例逻辑。具体来源见[版本记录](vendor/Flow.Launcher/source.json)。拼音数据来自 ToolGood.Words.Pinyin，Windows Search 接口使用 tlbimp-Microsoft.Search.Interop。详见[第三方声明](notices/THIRD-PARTY.md)及[许可文件](notices/licenses)。
