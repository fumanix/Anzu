# Anzu 命令插件

按 Ctrl + 逗号打开偏好设置。“命令”管理常用系统操作，“插件”管理翻译、进程、端口和外部插件。按 Alt + Space 唤起搜索框。

## 常用命令

完整输入下列关键词即可匹配命令。点击设置中的关键词，输入 1–10 个英文字母后按 Enter 保存。关键词不能与已有命令或插件冲突。关闭命令后，单独输入它的关键词可继续普通搜索。

| 关键词 | 用途 |
| --- | --- |
| `cmd`、`cmda` | 打开命令提示符，后者请求管理员权限 |
| `psh`、`psha` | 打开 Windows PowerShell，后者请求管理员权限 |
| `touch 会议记录.md` | 在当前资源管理器文件夹新建空文件，不覆盖已有文件 |
| `shutdown`、`reboot` | 关机、重启。再次按 Enter 或 Esc 取消，明确点击确认按钮或按 → 再按 Enter 才执行 |

在本地资源管理器窗口按 Alt + Space，启动终端前可在结果行核对工作目录。目录不明确时终端使用用户主目录，`touch` 提示先打开目标文件夹。只接受文件名，不接受路径或脚本。执行关机或重启前请先保存工作。

点击“预览命令效果”，可切换已启用的关键词查看下拉结果。预览不会打开程序、创建文件、关机或重启。按 Esc 返回命令设置。

![命令设置](images/commands.png)

## 插件关键词

输入关键词和空格才进入插件。单独输入 `fy`、`kill`、`port` 仍是普通搜索。Ctrl + K 打开当前结果的操作菜单。

| 输入 | 默认操作 | 其他操作 |
| --- | --- | --- |
| `fy hello`、`fy 你好` | 在框内翻译，按 Enter 复制译文 | 用 `fy ja 你好` 指定日语，或从操作菜单选择语言 |
| `kill 微信` | 请求关闭所选组的主窗口 | 按可执行文件路径分组，按内存合计降序排列 |
| `kill 1234` | 只请求关闭 PID 为 1234 的窗口 | Shift + Enter 复制 PID，Ctrl + Enter 打开文件位置 |
| `port 8080` | 复制当前行的 PID | 查看本机 TCP 监听和 UDP 占用，支持 IPv4 和 IPv6 |

## 翻译与隐私

在“偏好设置 → 插件 → 快速翻译 → 设置”中选择服务。切换服务立即生效，各自的凭据和自动翻译开关独立保存。

- **DeepSeek**　新用户默认选中此服务。填写 [DeepSeek API 密钥](https://api-docs.deepseek.com/zh-cn/)，使用 `deepseek-flash`。
- **通义千问**　填写阿里云百炼北京地域的 API 密钥，使用 [Qwen-MT 翻译模型](https://help.aliyun.com/zh/model-studio/machine-translation) `qwen-mt-flash`。
- **百度翻译**　开通[通用文本翻译 API](https://fanyi-api.baidu.com/product/11)，填写 APP ID 和密钥，点击“保存密钥”。首次使用百度默认开启自动翻译。每次原文最多 6000 个 UTF-8 字节。
- **Azure**　填写 [Azure Translator 的密钥和资源区域](https://learn.microsoft.com/azure/ai-services/translator/text-translation/reference/authentication)。全局资源可留空区域。升级时沿用原设置。

![翻译服务选择和自动翻译设置](images/translation-settings.png)

保存密钥后可点击“试译”，搜索框将填入 `fy See you tomorrow.`。自动模式默认开启，在停顿 0.5 秒时把原文发给当前服务，可能产生费用。关闭自动翻译后按 Enter 发送。收到译文后按 Enter 复制。Anzu 不记录原文和译文，也不会跳转网页或自动转发给其他服务。

凭据由 Windows DPAPI 按当前用户加密保存到 `%LOCALAPPDATA%\Anzu`。四个服务分别使用 `translator-deepseek.dpapi`、`translator-qwen.dpapi`、`translator-baidu.dpapi` 和 `translator.dpapi`（Azure）。卸载保留用户配置。需要删除凭据时，请在卸载前依次选择相应服务并点击“移除密钥”。

默认按文字特征选择中译英或译为简体中文，混合语言时建议手动指定目标。支持 `zh`、`zh-tw`、`en`、`ja`、`ko`、`fr`、`de`、`es`、`it`、`ru`、`pt`。

## 进程操作的范围

`kill` 结果按可执行文件路径分组。列表优先显示快捷方式名称，其次使用程序描述或不带扩展名的名称。原进程名和 PID 仍可搜索。遇到同名程序，按 Ctrl + K 核对 PID 和程序路径，或直接输入 PID 精确查找。

普通关闭由目标窗口处理，程序可能要求保存文件或拒绝关闭。强制结束可能丢失工作，须在操作菜单选择或按 Ctrl + Shift + Enter，核对路径、数量和 PID 后确认，默认选“否”。只想关闭单个进程时，先输入精确 PID。

只管理当前用户、当前会话内符合权限要求的普通进程。执行前复核进程身份、创建时间和路径，从端口结果发起时还会复核端口归属。不会自动提权，也不会递归结束进程树。关闭进程管理时，端口查询保留只读和复制功能。

## 安装第三方插件

从 Anzu 0.0.4 起支持两种外部插件，网站搜索和文本复制。无需编译，也无需管理员权限。

1. 打开“偏好设置 → 插件”，点击“打开插件目录”。默认位置是 `%LOCALAPPDATA%\Anzu\plugins`。
2. 解压第三方插件包，检查 `plugin.json` 中的目标网址或复制内容。将包含该文件的**整个文件夹**放入插件目录。不要把 ZIP 或单独的 JSON 直接放在根目录。
3. 点击“刷新”，核对名称、关键词和域名后打开开关。安装和刷新都不会执行插件动作。
4. 按 Alt + Space，输入关键词、空格和内容。按 Enter 复制文字或确认在浏览器中搜索。

**第一次试用**　点击“添加示例”即可在本机创建下列两个文件夹，无需联网。已有同名目录会跳过。也可以[下载模板 ZIP](https://github.com/fumanix/Anzu/releases/download/v0.0.7/Anzu-Plugin-Templates-0.0.7.zip)，将其中两个文件夹直接解压到插件目录。

```text
%LOCALAPPDATA%\Anzu\plugins\
├── github\plugin.json
└── greeting\plugin.json
```

![内置和外部插件](images/plugin-list.png)

| 示例 | 开启后输入 | 按 Enter |
| --- | --- | --- |
| [GitHub 搜索](../plugins/github/plugin.json) | `gh Anzu` | 确认后用浏览器在 github.com 搜索 Anzu |
| [问候语](../plugins/greeting/plugin.json) | `hi 小明` | 将“你好，小明！”复制到剪贴板 |

**更新与移除**　替换或编辑配置后点击“刷新”，内容改变时需要重新开启。关闭开关可暂时停用。移除时只需删除对应的插件文件夹并刷新。重新启动时也会读取插件目录。覆盖安装或卸载 Anzu 均保留个人插件目录。

## 定义外部插件

复制一个示例文件夹，换一个未占用的关键词，使用 UTF-8 保存 `plugin.json`。每个插件占用一个一级目录和一个关键词。分享时将该文件夹打包为 ZIP，解压后直接得到 `目录名/plugin.json`。

```json
{
  "schema": 1,
  "keyword": "gh",
  "name": "GitHub 搜索",
  "type": "search",
  "template": "https://github.com/search?q={query}"
}
```

| 必填字段 | 规则 |
| --- | --- |
| `schema` | 数字 `1` |
| `keyword` | 1 至 10 个小写英文字母，不占用内置的 `fy`、`kill`、`port`，不与其他外部插件重复 |
| `name` | 显示名称，最多 32 个字符 |
| `type` | `search` 用于网站搜索，`copy` 用于复制文本 |
| `template` | 最长 2048 个字符，`{query}` 表示关键词后输入的内容 |

- `search` 使用默认端口的 HTTPS 域名，`{query}` 在问号后的查询参数中出现一次。程序会编码用户输入，并在打开浏览器前显示目标域名供确认。网址可能保留在浏览器历史中。
- `copy` 可使用一次 `{query}`，如 `"template": "你好，{query}！"`。省略占位符可定义固定文本，输入关键词和空格即可使用。粘贴前请核对内容。
- 只读取以上五个字段，未知或重复字段会导致加载失败。每份配置最多 16 KiB，支持至多 64 个一级目录。不要使用目录链接。关键词冲突时保留内置命令，重复的外部命令均不加载。按页面提示修正后刷新。
- 不加载第三方 DLL，不运行 EXE、脚本或命令行。请勿将密码和密钥写入模板。

## 内置插件安装位置

内置插件随应用更新，默认安装在 `C:\Program Files\Anzu\plugins\`。自定义安装时以实际安装目录下的 `plugins` 为准。

| 文件 | 命令 | 源码 |
| --- | --- | --- |
| `Anzu.Plugins.Translation.dll` | `fy` | [翻译](../src/Anzu.Plugins.Translation) |
| `Anzu.Plugins.SystemTools.dll` | 七个常用命令、`kill`、`port` | [本机工具](../src/Anzu.Plugins.SystemTools) |

通过“偏好设置 → 命令”或“偏好设置 → 插件”启停相应功能。插件随整包更新。把其他 DLL 复制到安装目录不会自动注册插件。

## 开发说明

参考 [DeepSeek Harness](https://www.deepseek.com/harness/zh/) 的扩展思路，Anzu 采用显式注册和按需创建。翻译单独使用一个插件库，系统命令、进程和端口共用另一个插件库。基础应用搜索、文件浏览和计算仍走已有路径。运行不依赖 DeepSeek 服务。

- [ICommandPlugin](../src/Anzu.Core/Plugins/ICommandPlugin.cs) 定义查询、结果行和动作。插件只返回结果和动作，搜索框及菜单由宿主绘制。
- [PluginRegistry](../src/Anzu.Core/Plugins/PluginRegistry.cs) 负责关键词匹配、开关、取消、15 秒等待上限和结果检查。关闭或缺失的插件会显示提示，参数不会回落到普通搜索。
- [AppPlugins](../src/Anzu.App/AppPlugins.cs) 注册工厂和允许访问的网页域名。[LauncherPlugins](../src/Anzu.App/LauncherPlugins.cs) 处理结果、快捷键、剪贴板及确认。[PluginPreferences](../src/Anzu.App/PluginPreferences.cs) 由注册信息生成开关。
- [翻译](../src/Anzu.Plugins.Translation/TranslationPlugin.cs) 和 [本机工具](../src/Anzu.Plugins.SystemTools/ProcessPlugin.cs) 各自实现业务逻辑。端口插件复用进程操作及权限检查。

内置插件在宿主进程内执行，超时和取消依赖插件配合。外部插件由宿主按 [ExternalPlugin](../src/Anzu.App/ExternalPlugin.cs) 解析配置并生成动作。用户目录不参与程序集解析。

### 向源码新增内置命令

1. 实现 ICommandPlugin，响应 CancellationToken，查询只返回可选动作。高风险动作提供确认信息，首个动作须为安全默认项。
2. 在 AppPlugins 注册唯一关键词、名称、示例和工厂。新增程序集时同步更新项目引用、解决方案、构建和签名清单。
3. 补充关键词冲突、禁用、组件缺失、异常、超时、取消以及默认动作测试。网络测试使用模拟服务，进程测试只对测试程序自行创建的临时进程操作。
