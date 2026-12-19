# Emby AI Subtitle

Emby 插件：当媒体缺少当前语言（目标语言）的字幕时，可以选择调用任意 OpenAI 兼容接口进行 AI 字幕翻译，生成目标语言的外挂字幕。

只需在插件设置中配置 **服务端点 (Endpoint)** 和 **API Key**，以及模型名称与目标语言。

## 功能

- **统一入口**：控制台侧边栏只有一个“AI 字幕”菜单，页面内用标签页组织：
  - **翻译管理**：列出媒体库中缺少目标语言字幕的电影/剧集，显示每个条目已有的字幕流（语言、格式、外挂/内嵌、是否为图形字幕），可选择源字幕并点击 **AI 翻译**。
  - **翻译任务**：查看后台翻译任务进度（已翻译条数/总数）、取消任务、查看失败原因与输出路径，任务运行时自动刷新。
  - **插件设置**：配置服务端点、API Key、模型、默认目标语言、附加翻译要求、批大小、超时、自动任务等，并支持一键测试连接。
- **可选计划任务**（“AI 字幕自动翻译”）：在设置中启用后，每天凌晨自动扫描并翻译缺少目标语言字幕的媒体（每次数量可配置）。
- **OpenAI 兼容服务**：适用于 OpenAI、DeepSeek、通义千问、Gemini 兼容端点、OpenRouter、One API、本地 Ollama / vLLM 等。
- **字幕格式**：支持解析 SRT、ASS/SSA、WebVTT；统一输出标准 SRT（UTF-8，无 BOM）。
- **编码识别**：自动识别 UTF-8（含 BOM）、UTF-16、GB18030/GBK 等常见中文字幕编码。

## 工作原理

翻译完成后，插件会把结果写入视频文件同目录：

```
<视频文件名>.ai.<目标语言>.srt
例如：Movie.2020.ai.zh-CN.srt
```

- Emby 的文件名解析规则会把倒数第二个字段识别为字幕语言（`zh-CN`、`zh-TW`、`en` 等）。
- `.ai.` 标记用于与用户原始字幕区分，不会覆盖已有字幕文件。
- 写入后会尝试刷新该媒体条目，让新字幕立即可在播放器的字幕菜单中选择；如未立即出现，可手动刷新该媒体或重新扫描媒体库。

> 说明：Emby 客户端不支持第三方插件在播放时动态插入自定义菜单项，因此插件采用“预生成目标语言外挂字幕”的方式实现——生成后，在播放器的字幕菜单中选择目标语言即可。

## 支持范围与限制

- **源字幕**：支持外挂文本字幕（SRT/ASS/SSA/VTT/SMI 等），以及通过 Emby `ISubtitleEncoder` 提取的内嵌文本字幕（如 `subrip`、`ass`、`mov_text` 等）。
- **图形字幕**（PGS / VobSub / DVB 等）无法直接翻译成文本，页面会标记为“图形”且不可直接作为翻译源；需要先准备一条文本字幕。
- ASS/SSA 源字幕翻译后输出为 SRT，样式与特效不会保留。
- 翻译按批发送给模型（默认每批 40 条、字符上限 6000），模型被要求返回带相同 id 的 JSON 数组；缺失的条目会自动重试，多次失败则保留原文。

## 安装

### 从发布包安装

1. 构建发布包（见下方“构建”），得到 `Emby.AiSubtitle.dll` 和 `Newtonsoft.Json.dll`（已打包在 `Emby.AiSubtitle.1.0.0.zip` 中）。
2. 将这两个 DLL 放到 Emby 的 `plugins` 目录：
   - Linux 系统安装：`/var/lib/emby/plugins/`（以实际配置为准）
   - Docker：`/config/plugins/`
   - Windows：`%AppData%\Emby-Server\programdata\plugins\`
3. 重启 Emby Server。
4. 在 Emby 控制台侧边栏进入 **AI 字幕** 页面（内部包含“翻译管理 / 翻译任务 / 插件设置”三个标签页）。

## 配置

在 **AI 字幕 -> 插件设置** 标签页填写：

| 配置项 | 说明 | 示例 |
|---|---|---|
| 服务端点 (Endpoint) | OpenAI 兼容 API 的 Base URL，插件自动拼接 `/chat/completions`；也可直接填写完整地址 | `https://api.openai.com/v1`、`https://api.deepseek.com/v1` |
| API Key | 以 `Authorization: Bearer <key>` 发送，本地免鉴权服务可留空 | `sk-...` |
| 模型 (Model) | 模型名称 | `gpt-4o-mini`、`deepseek-chat`、`qwen-plus` |
| 默认目标语言 | 语言代码；用于默认值及判断“是否已有目标语言字幕” | `zh-CN`、`zh-TW`、`en`、`ja` |
| 附加翻译要求 | 附加在系统提示词后的风格/术语要求，可选 | `人名保留英文原文` |
| 每批字幕条数 | 单次请求最多字幕条数 | 默认 `40` |
| 每次请求字符上限 | 单次请求字幕文本字符上限 | 默认 `6000` |
| 请求超时（秒） | 单次 AI 请求超时时间 | 默认 `120` |
| 启用自动翻译计划任务 | 是否启用每日计划任务 | 默认关闭 |
| 每次任务最多翻译数量 | 自动任务单次运行最多处理的媒体数 | 默认 `3` |

点击 **测试连接** 会向配置的端点发送一个最小请求，验证端点、Key 和模型是否可用；点击 **保存** 写入插件配置。

## 使用

1. 打开控制台侧边栏 **AI 字幕**，默认在 **翻译管理** 标签页。
2. 确认目标语言（默认取设置中的默认值），可输入片名搜索，默认只显示缺少目标语言字幕的条目。
3. 在某个条目右侧选择源字幕（默认“自动选择”：优先选择非目标语言的文本字幕，优先外挂字幕，其次内嵌字幕）。
4. 点击 **AI 翻译**，切换到 **翻译任务** 标签页查看进度；可随时取消或刷新。
5. 完成后，在 Emby 播放该媒体，在字幕菜单中选择目标语言字幕（即生成的 `.ai.<语言>.srt`）。

## 插件自定义接口

所有自定义接口都要求 Emby 管理员身份：

| 方法与路径 | 用途 |
|---|---|
| `GET /emby/AiSubtitle/Items?TargetLanguage=zh-CN&Search=&OnlyMissing=true&StartIndex=0&Limit=50` | 查询媒体及其字幕状态 |
| `POST /emby/AiSubtitle/Translate` `{ ItemId, TargetLanguage, SourceStreamIndex? }` | 创建翻译任务 |
| `GET /emby/AiSubtitle/Jobs` | 查看任务列表与进度 |
| `POST /emby/AiSubtitle/Cancel` `{ JobId }` | 取消任务 |
| `POST /emby/AiSubtitle/Test` `{ Endpoint, ApiKey, Model }` | 测试 AI 服务连接 |

## 构建

需要 .NET SDK 8（仅用于构建；插件自身目标框架为 `netstandard2.0`，引用 `MediaBrowser.Server.Core 4.8.11`）。

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$HOME/.dotnet:$PATH"

# 编译并生成插件 zip（src/Emby.AiSubtitle/bin/Emby.AiSubtitle.1.0.0.zip）
dotnet build src/Emby.AiSubtitle/Emby.AiSubtitle.csproj -c Release

# 运行单元测试
dotnet test tests/Emby.AiSubtitle.Tests/Emby.AiSubtitle.Tests.csproj
```

## 项目结构

```
src/Emby.AiSubtitle/
  Plugin.cs                         插件入口、配置页注册
  Configuration/
    PluginConfiguration.cs          配置模型
    ConfigPage.html                 设置页
    TranslatePage.html              翻译管理页
  Services/
    AiSubtitleService.cs            自定义 REST 接口（管理员鉴权）
    MediaInspector.cs               媒体库查询与字幕流检查
    TranslationManager.cs           后台翻译任务管理、写入字幕、刷新条目
    ApiModels.cs                    接口请求/响应模型
  Subtitles/
    SubtitleModels.cs               字幕文档与条目模型
    SubtitleTime.cs                 时间解析/格式化
    SubtitleParser.cs               SRT / VTT / ASS 解析与 SRT 输出
    SubtitleExtractor.cs            外挂/内嵌字幕提取、输出路径生成
    SubtitleTranslator.cs           OpenAI 兼容接口调用、分批与解析重试
    TranslationOptions.cs           翻译选项
    LanguageHelper.cs               语言匹配（区分简繁中文）与文件名语言标记
    TextEncodingHelper.cs           字幕文件编码识别
  Tasks/
    AutoTranslateTask.cs            可选计划任务
tests/Emby.AiSubtitle.Tests/        单元测试（解析、语言匹配、编码、翻译器）
```
