# 工作原理与限制

## 工作流程

1. **发现媒体**：通过 Emby `ILibraryManager.QueryItems` 查询影片/剧集，检查媒体源的字幕流，判断是否缺少目标语言字幕。
2. **选择源字幕**：用户指定或自动选择（跳过强制字幕（Forced）和图形字幕，优先非目标语言，再优先英语，条件相同时优先外挂字幕）。
3. **提取字幕**：
   - 外挂字幕：直接读取文件并按 BOM / 严格 UTF-8 / GB18030 顺序解码
   - 内嵌字幕：调用 Emby `ISubtitleEncoder.GetSubtitles(..., "srt", ...)` 提取为 SRT（兼容 4.10 返回文件路径的行为）
4. **解析**：支持 SRT、ASS/SSA、WebVTT，转换为统一字幕条目（保留时间轴）。
5. **分批翻译**：向 OpenAI 兼容的 `/chat/completions` 发送 JSON 数组 `[{"id":1,"text":"..."}]`，要求返回相同 id 的 JSON 数组；按条数与字符上限分批，缺失条目重试，上下文超限时对半拆分批次。
6. **写入字幕**：输出为 UTF-8 SRT，文件名为 `<视频文件名>.<服务商>.<目标语言>.srt`，写入视频同目录。
7. **刷新条目**：尝试刷新 Emby 媒体条目，使新字幕出现在播放器字幕菜单中。
8. **记录日志与统计**：任务记录开始时间、状态、字幕条数、token 用量、步骤日志，持久化到插件配置目录。

## 数据与持久化

插件配置目录（通常为 `/config/plugins/configurations/` 或对应系统路径）：

| 文件 | 内容 |
|---|---|
| `Emby.AiSubtitle.xml` | 插件配置 |
| `Emby.AiSubtitle.jobs.db（自动迁移旧 JSON）` | 翻译任务历史（默认最多保留 500 条，可配置） |
| `Emby.AiSubtitle.ignored.json` | 忽略清单（`item:` / `series:` 键） |

服务重启时，仍处于排队/运行中的任务会被标记为失败并记录“服务重启，任务已中断”。

## 支持的字幕格式

| 格式 | 解析 | 输出 |
|---|---|---|
| SRT / SubRip | 支持 | SRT |
| ASS / SSA | 支持（去除样式标签，保留文字与时间轴） | SRT |
| WebVTT | 支持（去除标签与 cue 设置） | SRT |

- 字幕文件编码自动识别：UTF-8（含 BOM）、UTF-16 LE/BE、GB18030/GBK
- 图形字幕（PGS、VobSub、DVB 等）无法直接转换为文本，不会被选作翻译源

## 兼容性说明

- 插件目标框架 `netstandard2.0`，编译引用 `MediaBrowser.Server.Core 4.8.11`，运行兼容 Emby 4.10
- 仅使用 .NET 运行时自带的 `System.Text.Json`，发布包只包含单个 `Emby.AiSubtitle.dll`
- Emby 4.10 插件页面采用「HTML 模板 + JS 控制器」模式（`PluginPageInfo` 注册 HTML 与 JS 资源）

## 项目结构

```
src/Emby.AiSubtitle/
  Plugin.cs                         插件入口、页面/图标注册
  thumb.png                         插件图标
  Configuration/
    PluginConfiguration.cs          配置模型
    MainPage.html                   管理页面模板（翻译管理 / 翻译任务 / 插件设置）
    MainPage.js                     页面控制器
  Services/
    AiSubtitleService.cs            自定义 REST 接口（管理员鉴权）
    MediaInspector.cs               媒体库查询、字幕流检查与中文过滤
    TranslationManager.cs           后台任务、日志、持久化、对比、删除
    IgnoreList.cs                   忽略清单持久化
    ApiModels.cs                    接口请求/响应模型
  Subtitles/
    SubtitleModels.cs               字幕文档与条目模型
    SubtitleTime.cs                 时间解析/格式化
    SubtitleParser.cs               SRT / VTT / ASS 解析与 SRT 输出
    SubtitleExtractor.cs            外挂/内嵌字幕提取、输出路径生成
    SubtitleTranslator.cs           OpenAI 兼容调用、分批、重试、token 统计
    TranslationOptions.cs           翻译选项与异常类型
    LanguageHelper.cs               语言匹配（区分简繁中文）与中文字幕别名识别
    TextEncodingHelper.cs           字幕文件编码识别
  Tasks/
    AutoTranslateTask.cs            可选计划任务
tests/Emby.AiSubtitle.Tests/        单元测试
docs/                               文档
```
