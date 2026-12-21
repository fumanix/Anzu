# Anzu 命令插件

在“偏好设置 → 插件扩展”分别管理三个命令。按 Alt + Space 唤起搜索框，输入关键词和空格才进入插件。单独输入 `fy`、`kill`、`port` 仍是普通搜索。Ctrl + K 打开当前结果的操作菜单。

| 输入 | 默认操作 | 其他操作 |
| --- | --- | --- |
| `fy hello`、`fy 你好` | 配置 Azure 后按 Enter 翻译，再按 Enter 复制 | 用 `fy ja 你好` 指定日语，或从操作菜单选择语言 |
| `kill 微信` | 请求关闭所选组的主窗口 | 按可执行文件路径分组，按内存合计降序排列 |
| `kill 1234` | 只请求关闭 PID 为 1234 的窗口 | Shift + Enter 复制 PID，Ctrl + Enter 打开文件位置 |
| `port 8080` | 复制当前行的 PID | 查看本机 TCP 监听和 UDP 占用，支持 IPv4 和 IPv6 |

## 翻译与隐私

在“插件扩展 → 翻译设置”输入 [Azure Translator 的密钥和资源区域](https://learn.microsoft.com/azure/ai-services/translator/text-translation/reference/authentication)。全局资源可以留空区域。Anzu 使用 Windows DPAPI 按当前用户加密，保存在 `%LOCALAPPDATA%\Anzu\translator.dpapi`。卸载保留用户配置，需要删除凭据时请先点“移除密钥”。

默认手动提交。开启自动翻译后，在翻译命令中停顿 0.5 秒即会发给微软，可能产生服务费用。Anzu 不记录原文和译文。没有密钥时，可按 Ctrl + K 选择用 Google 翻译打开，确认后才会将短文本放入网址。浏览器历史可能保留原文。

默认按文字特征选择中译英或译为简体中文，混合语言时建议手动指定目标。支持 `zh`、`zh-tw`、`en`、`ja`、`ko`、`fr`、`de`、`es`、`it`、`ru`、`pt`。

## 进程操作的范围

`kill` 结果按可执行文件路径分组。列表优先显示快捷方式名称，其次使用程序描述或不带扩展名的名称。原进程名和 PID 仍可搜索。遇到同名程序，按 Ctrl + K 核对 PID 和程序路径，或直接输入 PID 精确查找。

普通关闭由目标窗口处理，程序可能要求保存文件或拒绝关闭。强制结束可能丢失工作，须在操作菜单选择或按 Ctrl + Shift + Enter，核对路径、数量和 PID 后确认，默认选“否”。只想关闭单个进程时，先输入精确 PID。

只管理当前用户、当前会话内符合权限要求的普通进程。执行前复核进程身份、创建时间和路径，从端口结果发起时还会复核端口归属。不会自动提权，也不会递归结束进程树。关闭进程管理时，端口查询保留只读和复制功能。

## 插件安装位置

在 Anzu 安装目录中可以找到与 `Anzu.exe` 并列的两个插件库。默认路径是 `C:\Program Files\Anzu\`，自定义安装时以实际安装目录为准。

| 文件 | 命令 | 源码 |
| --- | --- | --- |
| `Anzu.Plugins.Translation.dll` | `fy` | [翻译](../src/Anzu.Plugins.Translation) |
| `Anzu.Plugins.SystemTools.dll` | `kill`、`port` | [本机工具](../src/Anzu.Plugins.SystemTools) |

通过“偏好设置 → 插件扩展”启停各个命令。插件随整包更新。把其他 DLL 复制到安装目录不会自动注册插件。

## 开发说明

参考 [DeepSeek Harness](https://www.deepseek.com/harness/zh/) 的扩展思路，Anzu 采用显式注册和按需创建。三个命令共用两份随应用签名发布的插件库，翻译单独一份，进程和端口共用一份。基础应用搜索、文件浏览和计算仍走已有路径。运行不依赖 DeepSeek 服务。

- [ICommandPlugin](../src/Redbrim.Core/Plugins/ICommandPlugin.cs) 定义查询、结果行和动作。插件只返回结果和动作，搜索框及菜单由宿主绘制。
- [PluginRegistry](../src/Redbrim.Core/Plugins/PluginRegistry.cs) 负责关键词匹配、开关、取消、15 秒等待上限和结果检查。关闭或缺失的插件会显示提示，参数不会回落到普通搜索。
- [AppPlugins](../src/Redbrim.App/AppPlugins.cs) 注册工厂和允许访问的网页域名。[LauncherPlugins](../src/Redbrim.App/LauncherPlugins.cs) 处理结果、快捷键、剪贴板及确认。[PluginPreferences](../src/Redbrim.App/PluginPreferences.cs) 由注册信息生成开关。
- [翻译](../src/Anzu.Plugins.Translation/TranslationPlugin.cs) 和 [本机工具](../src/Anzu.Plugins.SystemTools/ProcessPlugin.cs) 各自实现业务逻辑。端口插件复用进程操作及权限检查。

插件在宿主进程内执行，超时和取消依赖插件配合，无法隔离恶意代码或原生崩溃。当前仅支持随应用构建的可信插件，不扫描用户可写目录，不执行外部脚本。

### 新增命令

1. 实现 ICommandPlugin，响应 CancellationToken，查询只返回可选动作。高风险动作提供确认信息，首个动作须为安全默认项。
2. 在 AppPlugins 注册唯一关键词、名称、示例和工厂。新增程序集时同步更新项目引用、解决方案、构建和签名清单。
3. 补充关键词冲突、禁用、组件缺失、异常、超时、取消以及默认动作测试。网络测试使用模拟服务，进程测试只对测试程序自行创建的临时进程操作。
