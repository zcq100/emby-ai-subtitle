# 插件自定义接口

所有接口均要求 Emby **管理员** 身份。以下路径相对于 Emby 服务地址。

## Items

`GET /emby/AiSubtitle/Items`

查询媒体及其字幕状态。

| 参数 | 说明 |
|---|---|
| `TargetLanguage` | 目标语言，默认取插件配置 |
| `Search` | 搜索片名，可选 |
| `OnlyMissing` | 只返回缺少目标语言字幕的条目，默认 `true` |
| `IncludeIgnored` | 包含已忽略条目，默认 `false` |
| `StartIndex` / `Limit` | 分页参数，默认 `0` / `50`，`Limit` 最大 200 |

返回 `Success`、`Error`、`Items`、`TotalCount`、`Exhausted`。条目包含字幕流列表、是否已有目标字幕/AI 字幕、是否已忽略等字段。

## Translate

`POST /emby/AiSubtitle/Translate`

```json
{ "ItemId": "媒体 Guid", "TargetLanguage": "zh-CN", "SourceStreamIndex": 2 }
```

创建后台翻译任务，`SourceStreamIndex` 可省略（自动选择）。返回 `Job`。

## Jobs

`GET /emby/AiSubtitle/Jobs?StartIndex=0&Limit=20`

返回任务列表（按创建时间倒序）、`TotalCount`、`ActiveCount`，`Limit` 默认 20、最大 100。任务对象包含 `Log`、`PromptTokens`、`CompletionTokens`、`TotalTokens` 等字段。

## Cancel

`POST /emby/AiSubtitle/Cancel`

```json
{ "JobId": "任务 ID" }
```

取消排队中或运行中的任务。

## DeleteJob

`POST /emby/AiSubtitle/DeleteJob`

```json
{ "JobId": "任务 ID", "DeleteSubtitle": true }
```

删除任务记录；`DeleteSubtitle` 为 `true` 时同时删除该任务生成的 AI 字幕文件。进行中的任务需先取消。

## Compare

`POST /emby/AiSubtitle/Compare`

```json
{ "JobId": "任务 ID", "StartIndex": 0, "Limit": 200 }
```

返回源字幕与 AI 翻译字幕的对照数据，分页返回 `Cues`、`TotalCount`、`HasMore` 等字段。

## Models

`POST /emby/AiSubtitle/Models`

```json
{ "Endpoint": "https://api.openai.com/v1", "ApiKey": "sk-..." }
```

请求服务的 `/models` 接口并返回模型列表；字段为空时使用已保存配置。

## Test

`POST /emby/AiSubtitle/Test`

```json
{ "Endpoint": "https://api.openai.com/v1", "ApiKey": "sk-...", "Model": "gpt-4o-mini" }
```

发送最小请求测试端点、Key 与模型是否可用。

## Ignore

`POST /emby/AiSubtitle/Ignore`

```json
{ "Key": "item:<媒体 Id>", "Ignore": true }
```

或忽略整个剧集：

```json
{ "Key": "series:<剧集 Id 或剧名>", "Ignore": true }
```

更新持久化忽略清单，返回全部 `Keys`。

## CheckUpdate

`GET /emby/AiSubtitle/CheckUpdate`

检查 GitHub Releases 最新版本，返回 `CurrentVersion`、`LatestVersion`、`HasUpdate`、`ReleaseUrl`、`ReleaseNotes`（当前版本到最新版本之间所有正式版本的变更说明）等字段。

## Update

`POST /emby/AiSubtitle/Update`

下载最新 Release 中的插件压缩包，校验 SHA256 并替换当前插件 DLL。返回 `Success`、`Updated`、`RestartRequired`、`LatestVersion`、`Message` 等字段；更新成功后需重启 Emby Server 生效。
