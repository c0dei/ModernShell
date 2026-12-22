using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace ModernShell.Core;

/// <summary>
/// 新しい版が公開されているかの確認。GitHub の公開 API で、最新のリリースの番号を読むだけ（ダウンロードや置き換えはしない）。
/// 送るのは通常の HTTP の要求だけで、設定や利用状況は含めない。
/// </summary>
public static class UpdateCheck
{
    public const string RepositoryUrl = "https://github.com/c0dei/ModernShell";
    private const string LatestApi = "https://api.github.com/repos/c0dei/ModernShell/releases/latest";

    public enum Status { NotChecked, Checking, UpToDate, Available, Failed }

    /// <summary>公開されているリリース。</summary>
    public sealed record Release(Version Version, string Tag)
    {
        /// <summary>ダウンロード ページ。通信で受け取った URL は開かず、自分で組み立てる。</summary>
        public string Url => RepositoryUrl + "/releases/tag/" + Uri.EscapeDataString(Tag);
    }

    private static readonly object Gate = new();
    private static Task? _running;

    public static Status State { get; private set; } = Status.NotChecked;
    /// <summary>今より新しいリリース（無い・分からないときは null）。確認に失敗しても、前に見つけたものは残す。</summary>
    public static Release? Available { get; private set; }

    /// <summary><see cref="State"/> が変わった（呼ばれるスレッドは UI とは限らない）。</summary>
    public static event Action? Changed;

    public static Version CurrentVersion => Normalize(typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>確認する（確認中にもう一度頼まれたら、同じ確認を待つ）。失敗しても例外は出さない。</summary>
    public static Task CheckAsync()
    {
        lock (Gate) return _running is { IsCompleted: false } ? _running : _running = Task.Run(RunAsync);
    }

    private static async Task RunAsync()
    {
        Set(Status.Checking);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ModernShell");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            var release = ParseLatest(await http.GetStringAsync(LatestApi).ConfigureAwait(false));
            if (release == null) { Set(Status.Failed); return; }
            bool newer = release.Version > CurrentVersion;
            Available = newer ? release : null;
            Set(newer ? Status.Available : Status.UpToDate);
        }
        catch (Exception ex)
        {
            Log.Info("update check failed: " + ex.Message); // オフラインは普通に起きるので、エラーにしない
            Set(Status.Failed);
        }
    }

    private static void Set(Status state)
    {
        State = state;
        try { Changed?.Invoke(); }
        catch (Exception ex) { Log.Error("update changed", ex); }
    }

    /// <summary>GitHub の「最新のリリース」の応答を読む。番号として読めないタグは null。</summary>
    internal static Release? ParseLatest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("tag_name", out var tag) || tag.GetString() is not { } name) return null;
            return ParseVersion(name) is { } v ? new Release(v, name) : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>"v1.4.0" / "1.4" / "1.4.0-ci.5" などから番号を読む。</summary>
    internal static Version? ParseVersion(string tag)
    {
        var s = tag.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0) s = s[..cut];
        return Version.TryParse(s, out var v) ? Normalize(v) : null;
    }

    /// <summary>3 つの数字にそろえる（1.4 と 1.4.0 と 1.4.0.0 を同じに扱う）。</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
