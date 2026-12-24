# Ray Windows 安装说明

双击 Ray-Setup-0.0.9-x64.exe，按 Windows 提示授权安装。向导默认选择系统的 64 位 Program Files 下的 Ray 文件夹。可点“浏览”改到本机固定磁盘上的新目录，例如 D:\Apps\Ray。请使用管理员管理的父目录。开始菜单会创建快捷方式，桌面图标可选。日常搜索无需管理员权限。

如果没有系统级 x64 .NET 10 桌面运行时，向导将在安装前提示联网，从微软获取约 57.2 MiB 的运行时并校验 SHA-256。离线电脑请先从微软安装相应的桌面运行时。0.0.9 使用 Ray 开发自签名证书，Windows 可能提示未知发布者。请从可信来源获取并核对 SHA-256。

从旧版 Anzu 升级到 Ray 时，请先从托盘退出旧版并在 Windows 中卸载旧程序，保留本地数据。旧版更新器不能安装 Ray。运行 Ray 安装包，使用新的安装目录，不要与旧版共用目录。

首次启动时，若找到旧版数据且还没有 Ray 数据目录，会询问是否迁移。确认后将 %LOCALAPPDATA%\Anzu 重命名为 %LOCALAPPDATA%\Ray，保留设置、记录、翻译凭据和外部插件。选择“否”会保留旧目录并创建全新配置。已有 Ray 数据时不会合并或覆盖。需要开机自启时，请在“常规”中重新开启。

按 Ctrl + , 打开“偏好设置 → 关于”，可关闭默认开启的每日更新检查，也可手动检查。发现 GitHub 新正式版时，点击“立即更新”下载应用更新包，校验签名并按 Windows 提示授权。更新完成后自动重启 Ray，保留设置和外部插件。

在“偏好设置 → 常规”中，可选择双击 Ctrl、录制组合键或仅从托盘唤起。按 Esc 可取消录制。外观可选择跟随系统、浅色或深色，并切换经典蓝或绯红强调色。

Ray 独立运行，无需 Listary 或 Everything。默认按 Alt + Space 唤起，输入 / 浏览磁盘。文件名搜索默认使用 Windows Search，仅在系统已索引的位置查找。可在偏好设置启用本机 Everything，未运行时回退到已启用的 Windows Search。Ray 不接管“打开／另存为”对话框。

普通搜索将应用、文件和目录的路径放在名称下方。桌面应用显示可执行文件路径，只有 Windows 应用标识的条目显示系统启动地址。按住 Shift 或 Ctrl 时，可复制或定位的应用会在右侧显示操作提示。普通关键词搜索默认隐藏 EXE、安装包和快捷方式文件。需要查找这些文件时，输入完整扩展名（如 `Ray.exe` 或 `.msi`），或直接浏览所在目录。

从托盘退出 Ray，再从控制面板或 Windows 设置中的“应用 → 已安装的应用”选择 Ray 卸载。卸载程序会清理程序、内置插件、更新临时文件和执行卸载的账号中指向本次安装的启动项。其他账号需自行关闭自启。个人设置、使用记录、外部插件及公共 .NET 运行时会保留。

重装时可以沿用空目录。若仅有可识别的旧程序文件，向导会先询问是否将旧目录备份至旁边的同名文件夹（带 .backup- 时间标记），确认后再安装。静默安装遇到此类文件会停止。若存在其他文件或目录链接，请先检查目录或选择新的安装位置。

## 常用命令

在“偏好设置 → 命令”中启停命令或修改关键词。输入 `cmd` 或 `psh` 打开终端，`cmda` 和 `psha` 请求管理员权限。从资源管理器唤起时，先在结果中核对工作目录。`touch 文件名` 在当前本地文件夹新建空文件，不覆盖同名文件。`shutdown` 和 `reboot` 均须再次确认，默认取消。

## 插件

内置插件位于安装目录的 `plugins` 子目录，随应用更新。外部插件存放在 `%LOCALAPPDATA%\Ray\plugins\<插件名>\plugin.json`，覆盖安装和卸载均保留。只接受网站搜索、文本复制两种配置，不能运行第三方程序。

在“偏好设置 → 插件”点击“添加示例”，开启后试用 `gh Ray` 和 `hi 小明`。添加第三方插件时，点“打开插件目录”，将解压后含 plugin.json 的文件夹放入，刷新并开启。更改配置后需刷新并重新启用。移除时删除对应插件文件夹再刷新。详见 [插件说明](https://github.com/fumanix/Ray/blob/main/docs/ray-plugins.md)。

唤起 Ray 后，输入关键词和空格。以下三个内置插件可在“偏好设置 → 插件”独立开关。Ctrl + K 查看当前结果的可用操作。

- 快速翻译。在“翻译设置”选择 DeepSeek、通义千问、Azure 或百度翻译，保存对应凭据后点击“试译”。输入 `fy hello` 或 `fy ja 你好`，默认停顿 0.5 秒后发送原文至当前服务，可能产生费用。关闭自动翻译后按 Enter 发送。译文在 Ray 内显示，按 Enter 复制。
- 进程管理。输入 `kill 微信` 按名称查找，或用 `kill 1234` 指定 PID。Enter 请求正常关闭，Shift + Enter 复制 PID。强制结束可能丢失未保存的数据，需通过动作菜单或 Ctrl + Shift + Enter 发起并确认。
- 端口查询。输入 `port 8080` 查看本机 TCP 监听和 UDP 占用，Enter 复制 PID。关闭进程管理插件后只能查询和复制。

Ray 不保存翻译记录。密钥由 Windows 按用户加密保存，卸载会保留用户配置。要清除凭据，请先在“翻译设置”中选择“移除密钥”。

## 开发签名

在项目根目录用 PowerShell 7.2 或更高版本执行 `./packaging/Build-Development.ps1`。重复构建同一版本时，用 `-OutputDir` 指定新目录。需要受信任的本地源码、.NET 10 SDK、Inno Setup 7.1.1 以及微软 Windows SDK 的 x64 SignTool。脚本优先使用 src/Ray.App/bin/tools 下的 sdk、inno、sign 工具目录，也可以通过 PATH 提供 dotnet.exe 和 signtool.exe。

脚本在当前用户个人证书库创建或复用一年期开发证书，不导出私钥，不写入信任库。可以用 `-Thumbprint` 指定已创建的开发证书。主程序、核心库和两个插件 DLL 在生成清单前签名，Inno 编译时签名安装器和卸载器。SHA-256 时间戳由 DigiCert 提供，断网、证书或时间戳校验失败会停止构建。第三方 DLL 保持原样。

发布正式版时，使用与客户端内置公钥对应的证书。构建脚本会生成 `Ray-Update-<版本>-x64.zip` 和 `.sha256`，与安装程序一同上传到 GitHub 的 `v<版本>` 正式版。ZIP 包含应用与内置插件的完整文件及签名清单。客户端只替换有变化的文件。使用其他开发证书时会跳过更新包。发布前请核对更新包存在并通过签名测试。

默认输出在 packaging/dist/development。开发包仍可能显示“未知发布者”。Ray-Development.cer 仅包含公钥证书，无需导入。使用下列命令和从可信渠道取得的开发证书指纹复核，切勿将同目录的证书自动设为受信任根。

~~~powershell
./packaging/Sign-DevelopmentFile.ps1 -VerifyOnly -Thumbprint <证书指纹> -Path <待验证文件>
~~~

验证限定指定的开发签名身份，检查 Windows 文件摘要、CMS 签名、RFC 3161 时间戳和时间戳证书链。离线校验不查询吊销状态。仅对开发证书接受明确的根不受信任结果。GitHub 正式版标记仅表示发布渠道。0.0.9 仍为自签名，未取得 Windows 公共信任。使用公共信任的代码签名证书时应采用标准发布验签。

## 重新构建未签名测试包

在项目根目录使用 PowerShell 7、.NET 10 SDK 和 Inno Setup 7.1.1。预先准备可信的编译器，用全新输出目录构建。ZIP 只供发布审计和文件校验，正常安装请使用 EXE。

~~~powershell
dotnet publish src/Ray.App -c Release --self-contained false -o src/Ray.App/bin/unsigned-0.0.9
./packaging/Build-Package.ps1 -PublishDir src/Ray.App/bin/unsigned-0.0.9 -Version 0.0.9
./packaging/Build-Installer.ps1 -Stage packaging/dist/Ray-0.0.9-win-x64 -Compiler src/Ray.App/bin/tools/inno/ISCC.exe
~~~

只使用本机可信构建生成的 Stage。哈希清单用于发现缺漏和意外修改，无法证明发布者身份。正式分发前请核验第三方许可、升级运行时固定版本与对应哈希、签署程序和安装包，再重新生成分发校验值。
