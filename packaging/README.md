# Anzu Windows 安装说明

双击 Anzu-Setup-0.0.4-x64.exe，按 Windows 提示授权安装。向导默认选择系统的 64 位 Program Files 下的 Anzu 文件夹。可点“浏览”改到本机固定磁盘上的新目录，例如 D:\Apps\Anzu。请使用管理员管理的父目录。开始菜单会创建快捷方式，桌面图标可选。应用本身不主动提权。

如果没有系统级 x64 .NET 10 桌面运行时，向导将在安装前提示联网，从微软获取约 57.2 MiB 的运行时并校验 SHA-256。离线电脑请先从微软安装相应的桌面运行时。0.0.4 使用 Anzu 开发自签名证书，Windows 可能提示未知发布者。请从可信来源获取并核对 SHA-256。

从 0.0.1、0.0.2、0.0.3 或 `1.0.0-preview.*` 升级时，请先从托盘退出 Anzu，运行 0.0.4 安装包并沿用原安装目录，个人设置保留。

从 0.0.3 起，按 Ctrl + , 打开“偏好设置 → 常规”即可查看版本并检查更新，也可从托盘菜单检查更新。发现新正式版后点“下载更新”，浏览器将从 GitHub 下载安装包。下载后请退出 Anzu 并手动覆盖安装。

使用过 Redbrim 的用户，请先关闭旧版自启并从托盘退出，以免争用 Alt + Space。Anzu 使用独立的安装目录和 %LOCALAPPDATA%\Anzu 配置，不改动旧版程序、快捷方式、设置和历史记录。确认 Anzu 工作正常后，可在 Windows“已安装的应用”中卸载 Redbrim preview.4。

Anzu 独立运行，无需 Listary 或 Everything。按 Alt + Space 唤起，输入 / 浏览磁盘。文件名搜索默认使用 Windows Search，仅在系统已索引的位置查找。可在偏好设置启用本机 Everything，未运行时回退到已启用的 Windows Search。Anzu 不接管“打开／另存为”对话框。

普通搜索将应用、文件和目录的路径放在名称下方。桌面应用显示可执行文件路径，只有 Windows 应用标识的条目显示系统启动地址。按住 Shift 或 Ctrl 时，可复制或定位的应用会在右侧显示操作提示。普通关键词搜索默认隐藏 EXE、安装包和快捷方式文件。需要查找这些文件时，输入完整扩展名（如 `Anzu.exe` 或 `.msi`），或直接浏览所在目录。

卸载前建议各账号在偏好设置关闭自启。从 Windows 设置中的“应用 → 已安装的应用”选择 Anzu 卸载。保留个人设置、使用记录和公共 .NET 运行时。若要清除使用记录，请在退出前通过偏好设置清除。卸载程序不遍历其他用户配置。

## 插件

内置插件位于安装目录的 `plugins` 子目录，由安装向导更新。外部插件存放在 `%LOCALAPPDATA%\Anzu\plugins\<插件名>\plugin.json`，覆盖安装和卸载均保留。只接受网站搜索、文本复制两种配置，不能运行第三方程序。

在“偏好设置 → 插件”点击“添加示例”，开启后试用 `gh Anzu` 和 `hi 小明`。添加第三方插件时，点“打开插件目录”，将解压后含 plugin.json 的文件夹放入，刷新并开启。更改配置后需刷新并重新启用。移除时删除对应插件文件夹再刷新。详见 [插件说明](https://github.com/fumanix/Anzu/blob/v0.0.4/docs/anzu-plugins.md)。

按 Alt + Space 唤起，输入关键词和空格。三个内置命令可在“偏好设置 → 插件”独立开关。Ctrl + K 查看当前结果的可用操作。

- 快速翻译。输入 `fy hello` 或 `fy ja 你好`。先在“翻译设置”保存 Azure Translator 密钥和适用的区域，按 Enter 发送，译文出现后再按 Enter 复制。自动翻译默认关闭，开启后在 fy 模式停顿半秒就会发送。未配置密钥时，可用 Ctrl + K 选择网页翻译并确认，原文可能留在浏览器历史中。
- 进程管理。输入 `kill 微信` 按名称查找，或用 `kill 1234` 指定 PID。Enter 请求正常关闭，Shift + Enter 复制 PID。强制结束可能丢失未保存的数据，需通过动作菜单或 Ctrl + Shift + Enter 发起并确认。
- 端口查询。输入 `port 8080` 查看本机 TCP 监听和 UDP 占用，Enter 复制 PID。关闭进程管理插件后只能查询和复制。

Anzu 不保存翻译记录。密钥由 Windows 按用户加密保存，卸载会保留用户配置。要清除凭据，请先在“翻译设置”中选择“移除密钥”。

## 开发签名

在项目根目录用 PowerShell 7.2 或更高版本执行 `./packaging/Build-Development.ps1`。重复构建同一版本时，用 `-OutputDir` 指定新目录。需要受信任的本地源码、.NET 10 SDK、Inno Setup 7.1.1 以及微软 Windows SDK 的 x64 SignTool。脚本优先使用 src/Redbrim.App/bin/tools 下的 sdk、inno、sign 工具目录，也可以通过 PATH 提供 dotnet.exe 和 signtool.exe。

脚本在当前用户个人证书库创建或复用一年期开发证书，不导出私钥，不写入信任库。可以用 `-Thumbprint` 指定已创建的开发证书。主程序、核心库和两个插件 DLL 在生成清单前签名，Inno 编译时签名安装器和卸载器。SHA-256 时间戳由 DigiCert 提供，断网、证书或时间戳校验失败会停止构建。第三方 DLL 保持原样。

默认输出在 packaging/dist/development。开发包仍可能显示“未知发布者”。Anzu-Development.cer 仅包含公钥证书，无需导入。使用下列命令和从可信渠道取得的开发证书指纹复核，切勿将同目录的证书自动设为受信任根。

~~~powershell
./packaging/Sign-DevelopmentFile.ps1 -VerifyOnly -Thumbprint <证书指纹> -Path <待验证文件>
~~~

验证限定指定的开发签名身份，检查 Windows 文件摘要、CMS 签名、RFC 3161 时间戳和时间戳证书链。离线校验不查询吊销状态。仅对开发证书接受明确的根不受信任结果。GitHub 正式版标记仅表示发布渠道。0.0.4 仍为自签名，未取得 Windows 公共信任。使用公共信任的代码签名证书时应采用标准发布验签。

## 重新构建未签名测试包

在项目根目录使用 PowerShell 7、.NET 10 SDK 和 Inno Setup 7.1.1。预先准备可信的编译器，用全新输出目录构建。ZIP 只供发布审计和文件校验，正常安装请使用 EXE。

~~~powershell
dotnet publish src/Redbrim.App -c Release --self-contained false -o src/Redbrim.App/bin/unsigned-0.0.4
./packaging/Build-Package.ps1 -PublishDir src/Redbrim.App/bin/unsigned-0.0.4 -Version 0.0.4
./packaging/Build-Installer.ps1 -Stage packaging/dist/Anzu-0.0.4-win-x64 -Compiler src/Redbrim.App/bin/tools/inno/ISCC.exe
~~~

只使用本机可信构建生成的 Stage。哈希清单用于发现缺漏和意外修改，无法证明发布者身份。正式分发前请核验第三方许可、升级运行时固定版本与对应哈希、签署程序和安装包，再重新生成分发校验值。
