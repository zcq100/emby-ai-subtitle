# Emby AI Subtitle

简体中文 | [English](README.en.md)

一个 Emby 插件：当媒体缺少当前语言（目标语言）的字幕时，调用 OpenAI 兼容接口进行 AI 字幕翻译，并生成可直接在 Emby 中选用的外挂字幕。

当前版本：**v2.0.7**。可从 [GitHub Releases](https://github.com/zcq100/emby-ai-subtitle/releases/latest) 下载完整插件包。

只需在插件设置中填写 **服务端点（Endpoint）**、**API Key**、**模型** 与 **目标语言** 即可使用。

## 功能

- **统一管理界面**：控制台侧边栏只有一个「AI 字幕」入口，包含三个标签页：
  - **翻译管理**：列出缺少目标语言字幕的影片/剧集，剧集自动折叠，支持忽略条目或整个剧集、显示/隐藏已忽略项
  - **翻译任务**：后台翻译任务进度、开始时间、token 用量、任务日志、字幕对比、取消与删除，历史记录持久化并支持分页
  - **插件设置**：服务配置、模型列表自动获取与下拉选择、测试连接、翻译参数、自动任务选项
- **OpenAI 兼容服务**：支持 OpenAI、DeepSeek、通义千问、Gemini 兼容端点、OpenRouter、One API、本地 Ollama / vLLM 等任意兼容 `/chat/completions` 的服务
- **字幕格式**：解析 SRT / ASS / SSA / WebVTT，统一输出 UTF-8 SRT；支持外挂文本字幕及 Emby 内嵌文本字幕（如 `subrip`）
- **健壮翻译**：分批请求、缺失条目自动重试、上下文超限自动拆分批次、限流遵守 `Retry-After`
- **任务恢复**：字幕片段写入 SQLite，暂停或失败后可恢复并跳过已完成片段，成功生成并校验字幕文件后自动清理明细
- **用量统计**：记录任务数量、字幕行数和上下行 token，支持按天或按月查看趋势
- **版本检查**：支持手动检查，并提供每日后台检查和新版本提示
- **可选计划任务**：自动翻译缺少目标语言字幕的媒体，默认跳过翻译失败与无法翻译的字幕
- **Emby 4.10 兼容**：单 DLL 发布，无外部程序集依赖

## 安装

1. 从 [GitHub Releases](https://github.com/zcq100/emby-ai-subtitle/releases/latest) 下载最新的 `Emby.AiSubtitle.*.zip`，解压得到完整插件文件。
2. 将 `Emby.AiSubtitle.dll` 放入 Emby 的 `plugins` 目录：
   - Linux：`/var/lib/emby/plugins/`（以实际配置为准）
   - Docker：`/config/plugins/`
   - Windows：`%AppData%\Emby-Server\programdata\plugins\`
3. 重启 Emby Server。
4. 在 Emby 控制台侧边栏进入 **AI 字幕**。

## 快速开始

1. 打开 **AI 字幕 → 插件设置**，填写服务端点（如 `https://api.openai.com/v1` 或 `https://api.deepseek.com/v1`）、API Key，选择模型与默认目标语言，点击 **测试连接** 后保存。
2. 切换到 **翻译管理**，选择目标语言（默认 `zh-CN`），查询缺少字幕的媒体。
3. 选择源字幕（默认自动选择）并点击 **AI 翻译**。
4. 在 **翻译任务** 中查看进度、日志或字幕对比。
5. 翻译完成后，在 Emby 播放器的字幕菜单中选择目标语言字幕（生成的 `<视频文件名>.<服务商>.<语言>.srt`）。

> Emby 客户端不支持第三方插件在播放时动态插入菜单项，因此插件通过预先生成目标语言外挂字幕的方式实现；写入后会刷新媒体条目。

## 文档

- [配置说明](docs/configuration.md)
- [使用指南](docs/usage.md)
- [接口文档](docs/api.md)
- [工作原理与限制](docs/architecture.md)
- [开发与构建](docs/development.md)
- [更新日志](CHANGELOG.md)

## 开源协议

本项目基于 [Apache License 2.0](LICENSE) 开源。


## 2.0.0 升级提示

2.0.0 使用 SQLite 保存任务历史。请解压整个插件包，不能只复制 DLL。首次启动会自动迁移旧的 Emby.AiSubtitle.jobs.json。
