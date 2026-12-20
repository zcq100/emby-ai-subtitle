using System.Collections.Generic;
using MediaBrowser.Model.Services;

namespace Emby.AiSubtitle.Services
{
    [Route("/emby/AiSubtitle/Version", "GET")]
    public class GetVersionRequest : IReturn<VersionResponse> { }
    public class VersionResponse { public bool Success { get; set; } public string CurrentVersion { get; set; } public string LatestVersion { get; set; } public bool HasUpdate { get; set; } public string ReleaseNotes { get; set; } }
    [Route("/emby/AiSubtitle/Usage", "GET")]
    public class GetUsageRequest : IReturn<UsageResponse> { }
    public class UsagePoint { public string Period { get; set; } public long Tokens { get; set; } public long Tasks { get; set; } }
    public class UsageResponse { public bool Success { get; set; } public long TaskCount { get; set; } public long SubtitleLineCount { get; set; } public long PromptTokens { get; set; } public long CompletionTokens { get; set; } public long TotalTokens { get; set; } public List<UsagePoint> Daily { get; set; } = new List<UsagePoint>(); public List<UsagePoint> Monthly { get; set; } = new List<UsagePoint>(); }
    [Route("/emby/AiSubtitle/Items", "GET")]
    public class GetItemsRequest : IReturn<ItemsResponse>
    {
        public string TargetLanguage { get; set; }
        public string Search { get; set; }
        public bool? OnlyMissing { get; set; }
        public int? StartIndex { get; set; }
        public int? Limit { get; set; }
        public bool? IncludeIgnored { get; set; }
    }

    public class ItemsResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<MediaItemInfo> Items { get; set; } = new List<MediaItemInfo>();
        public int TotalCount { get; set; }
        public bool Exhausted { get; set; }
    }

    [Route("/emby/AiSubtitle/Translate", "POST")]
    public class TranslateRequest : IReturn<TranslateResponse>
    {
        public string ItemId { get; set; }
        public string TargetLanguage { get; set; }
        public int? SourceStreamIndex { get; set; }
    }

    public class TranslateResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public TranslationJob Job { get; set; }
    }

    [Route("/emby/AiSubtitle/Jobs", "GET")]
    public class GetJobsRequest : IReturn<JobsResponse>
    {
        public int? StartIndex { get; set; }
        public int? Limit { get; set; }
    }

    public class JobsResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<TranslationJob> Jobs { get; set; } = new List<TranslationJob>();
        public int TotalCount { get; set; }
        public int ActiveCount { get; set; }
        public int StartIndex { get; set; }
        public int Limit { get; set; }
    }

    [Route("/emby/AiSubtitle/Cancel", "POST")]
    public class CancelJobRequest : IReturn<CancelJobResponse>
    {
        public string JobId { get; set; }
    }

    public class CancelJobResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
    }

    [Route("/emby/AiSubtitle/Resume", "POST")]
    public class ResumeJobRequest : IReturn<TranslateResponse>
    {
        public string JobId { get; set; }
    }

    [Route("/emby/AiSubtitle/Test", "POST")]
    public class TestRequest : IReturn<TestResponse>
    {
        public string Endpoint { get; set; }
        public string ApiKey { get; set; }
        public string Model { get; set; }
    }

    public class TestResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string Message { get; set; }
    }

    [Route("/emby/AiSubtitle/Models", "POST")]
    public class ModelsRequest : IReturn<ModelsResponse>
    {
        public string Endpoint { get; set; }
        public string ApiKey { get; set; }
    }

    public class ModelsResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<string> Models { get; set; } = new List<string>();
    }

    [Route("/emby/AiSubtitle/DeleteJob", "POST")]
    public class DeleteJobRequest : IReturn<DeleteJobResponse>
    {
        public string JobId { get; set; }
        public bool DeleteSubtitle { get; set; }
    }

    public class DeleteJobResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public bool SubtitleDeleted { get; set; }
    }

    [Route("/emby/AiSubtitle/CleanJobs", "POST")]
    public class CleanJobsRequest : IReturn<CleanJobsResponse> { public string Status { get; set; } }
    public class CleanJobsResponse { public bool Success { get; set; } public int Count { get; set; } public string Error { get; set; } }

    [Route("/emby/AiSubtitle/Compare", "POST")]
    public class CompareRequest : IReturn<CompareResponse>
    {
        public string JobId { get; set; }
        public int? StartIndex { get; set; }
        public int? Limit { get; set; }
        public string Filter { get; set; }
    }

    public class CompareCueInfo
    {
        public string Timing { get; set; }
        public string Source { get; set; }
        public string Translation { get; set; }
    }

    public class CompareResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string ItemName { get; set; }
        public string TargetLanguage { get; set; }
        public string SourceLanguage { get; set; }
        public string Note { get; set; }
        public int TotalCount { get; set; }
        public int StartIndex { get; set; }
        public int Limit { get; set; }
        public bool HasMore { get; set; }
        public int CompletedCount { get; set; }
        public int IncompleteCount { get; set; }
        public List<CompareCueInfo> Cues { get; set; } = new List<CompareCueInfo>();
    }

    [Route("/emby/AiSubtitle/Ignore", "POST")]
    public class IgnoreRequest : IReturn<IgnoreResponse>
    {
        public string Key { get; set; }
        public bool Ignore { get; set; }
    }

    public class IgnoreResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public List<string> Keys { get; set; } = new List<string>();
    }

    [Route("/emby/AiSubtitle/CheckUpdate", "GET")]
    public class CheckUpdateRequest : IReturn<CheckUpdateResponse>
    {
    }

    public class CheckUpdateResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public bool HasUpdate { get; set; }
        public string ReleaseUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string PublishedAt { get; set; }
    }

    [Route("/emby/AiSubtitle/Update", "POST")]
    public class InstallUpdateRequest : IReturn<UpdateInstallResponse>
    {
    }

    public class UpdateInstallResponse
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public bool Updated { get; set; }
        public bool RestartRequired { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string Message { get; set; }
    }
}
