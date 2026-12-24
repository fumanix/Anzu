<p align="center">
  <img src="assets/brand/png/anzu-128.png" width="80" alt="Anzu">
</p>

<h1 align="center">Anzu</h1>

<p align="center"><strong>按下 <kbd>Alt</kbd> + <kbd>Space</kbd>，输入名字，回车打开。</strong><br>
一款 Windows 键盘启动器。打开应用、查找文件、计算和翻译，都在同一个搜索框里。</p>

<p align="center">
  <a href="https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Setup-0.0.7-x64.exe"><strong>下载 Windows x64 版 · 2.73 MiB</strong></a>
  · <a href="#安装与第一次搜索">安装指南</a>
  · <a href="https://github.com/fumanix/Anzu/releases/latest">版本记录</a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/search-dark.png">
    <img src="docs/images/search-light.png" alt="输入微信，按 Enter 打开微信，按 Alt + 3 打开企业微信" width="820">
  </picture>
</p>

电脑上装了微信、微信开发者工具和企业微信？输入 `微信`，看图标和路径就能分清。像图中这样，按 **Enter** 打开第一项，按 **Alt + 3** 直接打开企业微信。想再少打几个字，试试拼音首字母 `wx`。

## 安装与第一次搜索

1. **[下载 Anzu 0.0.7 安装包](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Setup-0.0.7-x64.exe)**。适用于 Windows x64。请选以 `.exe` 结尾的文件，更新包和源码 ZIP 无需下载。
2. **运行安装向导**。按提示授权，沿用默认目录 `C:\Program Files\Anzu`，也可以点“浏览”改位置。安装包不含 x64 .NET 10 桌面运行时，缺少时向导会提示从微软下载。
3. **从开始菜单打开 Anzu**。按 <kbd>Alt</kbd> + <kbd>Space</kbd>，输入 `记事本`，按 <kbd>Enter</kbd> 打开。下次在其他窗口里也能用同一组按键唤起搜索。

> 当前版本使用带时间戳的开发自签名证书，Windows 可能显示“未知发布者”。请从本仓库下载并核对 [SHA-256 校验值](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Setup-0.0.7-x64.exe.sha256)。无需导入证书。

**快捷键已被占用？** 从系统托盘打开“偏好设置 → 常规”，点击“唤起快捷键”录制其他组合键，或选“仅从托盘唤起”。使用默认组合键时，Anzu 会接管 Windows 的 Alt + Space 窗口菜单快捷键。

## 还记得文件名，忘了存在哪？

准备出门旅行，表格在文档里，照片在另一个文件夹里。输入 `旅行`，文件和文件夹会一起列出来。看第二行路径，就知道打开的是哪一份。

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/files-dark.png">
    <img src="docs/images/files-light.png" alt="搜索旅行，找到旅行计划表、照片文件夹和清单" width="648">
  </picture>
</p>

- **接着编辑**　按 Enter 打开选中的文件。
- **找同一目录里的其他资料**　按 Ctrl + Enter 打开所在位置。
- **复制路径备用**　按 Shift + Enter 复制完整路径。

Anzu 可以独立使用，无需安装 Listary 或 Everything。默认搜索范围由 Windows Search 索引决定。找不到文件时，打开“偏好设置 → 搜索 → 检查索引范围”。如果你已启动 Everything，可以在这里开启“优先使用 Everything”。知道目录时，也可以直接输入 `D:\` 浏览。

## 算完就复制，回到原来的窗口

三张票每张 128 元，再加 56 元车费。直接输入 `128*3+56`，按 Enter 复制结果，回到聊天窗口粘贴就行。

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/calc-dark.png">
    <img src="docs/images/calc-light.png" alt="在搜索框输入 128*3+56，按回车复制结果 440" width="648">
  </picture>
</p>

## 翻译一句话，留在搜索框里

输入 `fy See you tomorrow.`，停顿半秒就能看到译文。按 Enter 复制。要指定目标语言，试试 `fy ja 明天见`。

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/translate-dark.png">
    <img src="docs/images/translate-light.png" alt="输入 fy See you tomorrow.，框内显示明天见。" width="648">
  </picture>
</p>

**首次使用需配置翻译服务。** 在“偏好设置 → 插件 → 快速翻译 → 设置”选择 DeepSeek、通义千问、Azure 或百度翻译，保存自己的凭据后点击“试译”。开启自动翻译时，停顿 0.5 秒后会把原文发给所选服务，可能产生费用。关闭后按 Enter 才会发送。[查看配置与隐私说明](docs/anzu-plugins.md#翻译与隐私)

*文中的文件、路径和译文用于演示，实际结果取决于本机内容和所选服务。*

## 把常做的事变成几个字母

| 想做什么 | 在搜索框中输入 | 接下来 |
| --- | --- | --- |
| 在当前文件夹打开终端 | `cmd` 或 `psh` | 在资源管理器中唤起，核对工作目录，带盾牌的选项会申请管理员权限 |
| 新建文件 | `touch 会议记录.md` | 在当前资源管理器目录创建空文件，已有同名文件会保留 |
| 关闭应用 | `kill 微信` | 按 Ctrl + K 查看操作，先尝试正常关闭，注意保存工作 |
| 查端口占用 | `port 8080` | 查看占用端口的进程，按 Enter 复制 PID |
| 关机或重启 | `shutdown` 或 `reboot` | 执行前再次确认，默认选中取消 |

在“偏好设置 → 命令”中点关键词即可改名，按 Enter 保存。点击“预览命令效果”可以查看下拉结果，预览不会执行命令。

<details>
<summary><strong>查看命令设置和插件示例</strong></summary>

![七个命令的关键词与开关](docs/images/commands.png)

进入“偏好设置 → 插件”，点击“添加示例”并启用。输入 `gh Anzu` 在 GitHub 搜索，或输入 `hi 小明` 复制问候语。

![内置插件和外部插件](docs/images/plugin-list.png)

[下载插件模板](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Plugin-Templates-0.0.7.zip) · [安装和编写插件](docs/anzu-plugins.md)

</details>

## 让 Anzu 用起来更顺手

按 **Ctrl + ,** 打开偏好设置。常规页可以改唤起键、设置登录时启动，或选择跟随系统、浅色和深色外观。Anzu 会参考使用频次和以往选择调整排序，你也可以清理记录。

<details>
<summary><strong>查看常规设置和常用快捷键</strong></summary>

![常规设置](docs/images/preferences.png)

| 按键 | 在搜索框中的作用 |
| --- | --- |
| ↑ / ↓、Enter | 选择并执行当前结果 |
| Alt + 1 到 6 | 直接执行当前可见的第 1 至 6 项 |
| Ctrl + K | 打开操作菜单，例如定位、复制路径或设为首选 |
| Ctrl + Enter | 打开文件所在位置 |
| Shift + Enter 或 Ctrl + Shift + C | 复制路径，在进程列表中复制 PID |
| Alt + ← | 从目录或操作菜单返回上一级 |
| Esc | 清空输入、返回或收起搜索框 |
| Ctrl + ,、F1 | 打开偏好设置、查看快捷键提示 |

目前可自定义全局唤起组合键。表中的框内快捷键固定。

</details>

<details>
<summary><strong>更新、卸载和个人数据</strong></summary>

- **查看版本**　打开“偏好设置 → 关于”。从 0.0.6 起，默认每天检查一次正式版，可关闭或手动检查。点击“立即更新”才会下载签名更新包，校验后按 Windows 提示授权，完成后自动重启。
- **从旧版升级**　使用 0.0.5 或更早的版本，包括 `1.0.0-preview.*`，请从托盘退出 Anzu 并运行新版安装包，沿用原目录。0.0.6 可直接在应用内更新，若想一并去掉控制面板名称里的“（自签名）”后缀，请用新版安装包覆盖安装。
- **卸载**　从托盘退出 Anzu，再通过控制面板卸载。设置、使用记录和外部插件保留在 `%LOCALAPPDATA%\Anzu`。如需清除记录或翻译密钥，请先在“常规”中清理记录，并在“快速翻译”的设置中逐个选择服务、移除密钥。

![版本与更新](docs/images/about.png)

[查看完整安装与重装说明](packaging/README.md)

</details>

<details>
<summary><strong>开发者指南与源码构建</strong></summary>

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

</details>

## 致谢与第三方声明

Anzu 使用了 [Flow Launcher 与 Wox 的 MIT 许可代码](vendor/Flow.Launcher/LICENSE)，包括改造后的单实例逻辑。具体来源见[版本记录](vendor/Flow.Launcher/source.json)。拼音数据来自 ToolGood.Words.Pinyin，Windows Search 接口使用 tlbimp-Microsoft.Search.Interop。详见[第三方声明](notices/THIRD-PARTY.md)及[许可文件](notices/licenses)。
