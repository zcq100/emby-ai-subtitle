# Emby AI Subtitle

[简体中文](README.md) | English

An Emby plugin that uses OpenAI-compatible APIs to translate subtitles when media lacks subtitles in the target language, and saves the result as an external subtitle that Emby can play directly.

All you need is an **Endpoint**, **API Key**, **model**, and **target language** in the plugin settings.

## Features

- **Single management page**: one **AI Subtitle** entry in the admin sidebar with three tabs:
  - **Translate**: lists movies/episodes missing subtitles in the target language, collapses episodes by series, supports ignoring items or whole series and showing/hiding ignored entries
  - **Jobs**: background translation progress, start time, token usage, task logs, subtitle comparison, cancel/delete; job history is persisted with pagination
  - **Settings**: endpoint/API key/model (auto-loaded model list), connection test, translation parameters, scheduled task options
- **OpenAI-compatible services**: works with OpenAI, DeepSeek, Qwen, Gemini-compatible endpoints, OpenRouter, One API, local Ollama / vLLM, and any service exposing `/chat/completions`
- **Subtitle formats**: parses SRT / ASS / SSA / WebVTT and outputs UTF-8 SRT; supports external text subtitles and Emby embedded text subtitles (such as `subrip`)
- **Robust translation**: batching, automatic retry for missing entries, automatic batch splitting on context-length errors, respects `Retry-After` on 429
- **Optional scheduled task**: automatically translates media missing target-language subtitles, skipping previously failed and untranslatable items by default
- **Emby 4.10 compatible**: single-DLL plugin with no external assembly dependencies

## Installation

1. Download the latest `Emby.AiSubtitle.*.zip` from [Releases](https://git.r1a.co:5000/zcq100/emby-ai-subtitle/releases) and extract `Emby.AiSubtitle.dll`.
2. Copy `Emby.AiSubtitle.dll` into your Emby `plugins` directory:
   - Linux: `/var/lib/emby/plugins/` (adjust to your setup)
   - Docker: `/config/plugins/`
   - Windows: `%AppData%\Emby-Server\programdata\plugins\`
3. Restart Emby Server.
4. Open **AI Subtitle** in the Emby admin sidebar.

## Quick Start

1. Go to **AI Subtitle → Settings**, fill in the endpoint (e.g. `https://api.openai.com/v1` or `https://api.deepseek.com/v1`) and API Key, choose a model and default target language, click **Test Connection**, then save.
2. Switch to **Translate**, select the target language (default `zh-CN`), and query media missing subtitles.
3. Choose a source subtitle (auto-selected by default) and click **AI Translate**.
4. Check progress, logs, or subtitle comparison in **Jobs**.
5. After completion, select the target-language subtitle in the Emby player subtitle menu (`<video filename>.<provider>.<language>.srt`).

> Emby clients do not allow third-party plugins to inject dynamic playback menu items, so the plugin pre-generates an external target-language subtitle and refreshes the media item after writing it.

## Documentation

Detailed documentation is currently available in Chinese:

- [Configuration](docs/configuration.md)
- [Usage Guide](docs/usage.md)
- [REST API](docs/api.md)
- [How It Works & Limitations](docs/architecture.md)
- [Development & Build](docs/development.md)
- [Changelog](CHANGELOG.md)

## License

Licensed under the [Apache License 2.0](LICENSE).


## 2.0.0 Upgrade Note

Version 2.0.0 stores job history in SQLite. Extract the complete plugin package instead of copying only the DLL. Existing Emby.AiSubtitle.jobs.json history is migrated automatically on first startup.
