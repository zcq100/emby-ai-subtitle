# 开发与构建

## 环境要求

- .NET SDK 8（仅用于构建与测试）
- 插件目标框架为 `netstandard2.0`，编译引用 NuGet 包 `MediaBrowser.Server.Core 4.8.11` 与 `MediaBrowser.Common 4.8.11`
- 运行时 JSON 使用 .NET 自带的 `System.Text.Json`，不随插件发布额外程序集

## 构建

```bash
# 编译并生成插件发布包：src/Emby.AiSubtitle/bin/Emby.AiSubtitle.<version>.zip
dotnet build src/Emby.AiSubtitle/Emby.AiSubtitle.csproj -c Release

# 运行单元测试
dotnet test tests/Emby.AiSubtitle.Tests/Emby.AiSubtitle.Tests.csproj
```

Release 构建会自动执行 `PackagePlugin` 目标，将 `Emby.AiSubtitle.dll` 打包为 zip（包内仅包含单个 DLL）。

## 本地部署

将生成的 `Emby.AiSubtitle.dll` 复制到 Emby 的 `plugins` 目录并重启 Emby Server；插件页面资源均内嵌在 DLL 中，无需额外文件。

调试页面时可访问：

- `/web/ConfigurationPage?name=aisubtitle`：页面 HTML
- `/web/ConfigurationPage?name=aisubtitlejs`：页面 JS 控制器

## 测试

`tests/Emby.AiSubtitle.Tests/` 使用 xUnit，覆盖：

- SRT / ASS / VTT 解析、时间格式、SRT 输出
- 语言匹配与中文字幕别名识别
- 字幕文件编码识别
- OpenAI 兼容 URL 拼接、响应解析、token 用量统计
- 分批、缺失重试、上下文超限拆分、非重试错误、`Retry-After`
- 模型列表解析与 `/v1/models` 回退
- 任务历史序列化/反序列化

## 目录结构

详见 [architecture.md](architecture.md#项目结构)。
