# Ray 第三方声明

[Flow Launcher](https://github.com/Flow-Launcher/Flow.Launcher) 和 Wox 的 MIT 声明及许可全文见 Hosting-LICENSE.txt。版本和上游提交见包根目录 release.json。宿主采用 Flow Launcher 的单实例源码及 Ray 定制的原生 WPF 入口，保留上游许可。打包应用从 Windows AppsFolder 读取。tlbimp-Microsoft.Search.Interop 1.0.0 的 MIT 声明与版权来自该版本 NuGet 元数据。

应用拼音读音表由 ToolGood.Words.Pinyin 3.1.0.3 生成，采用 MIT 许可，原始版权与全文随包提供。

依赖清单见同目录 sbom-*.cdx.json，按发布目录的 Ray.deps.json 枚举，并通过 project.assets.json 与本地 NuGet 缓存核对。按组件和版本归档可取得的许可、版权及通知文件。SDK 运行时包沿用依赖清单中的 runtimepack 前缀。应用依赖系统级 x64 .NET 10 Desktop Runtime。缺少时可通过向导从微软下载，运行时不包含在应用包内。

审计包仅供本机核查，禁止安装或分发。release.json 中的 issues 列出缺项。文件存在不等于已取得全部再发布权限。发布负责人须核对许可适用性、再分发条件、嵌入资源、图标、字体、原生库和第三方通知并完成签核。
