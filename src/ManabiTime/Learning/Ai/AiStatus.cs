using System.Net.Http;

namespace ManabiTime.Learning.Ai;

internal enum AiAvailability
{
    NotConfigured,
    Checking,
    // Could not be confirmed (offline, busy, ...); AI questions are still tried and fall back to math.
    Unverified,
    Available,
    // The key or the settings are wrong; AI questions are disabled until a parent fixes them.
    Invalid
}

internal static class AiHttp
{
    // Shared for the app's lifetime; each request sets its own timeout.
    public static HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };
}

internal sealed record AiStatus(AiAvailability Availability, string Message)
{
    public static AiStatus NotConfigured { get; } =
        new(AiAvailability.NotConfigured, "接続設定（エンドポイント・デプロイ名・APIキー）が登録されていません。");

    public static AiStatus Checking { get; } = new(AiAvailability.Checking, "接続を確認しています…");

    public static AiStatus Available { get; } = new(AiAvailability.Available, "利用できます。");

    public bool CanUse => Availability is AiAvailability.Checking or AiAvailability.Unverified or AiAvailability.Available;

    public string AvailabilityLabel => Availability switch
    {
        AiAvailability.Available => "利用できます",
        AiAvailability.Checking => "確認中",
        AiAvailability.Unverified => "未確認（つながれば使います）",
        AiAvailability.Invalid => "利用できません",
        _ => "未設定"
    };

    public static AiStatus CredentialReadFailed(Exception ex) =>
        new(AiAvailability.Invalid, $"資格情報マネージャーを読み取れませんでした（{ex.Message}）。");

    public static AiStatus FromFailure(AiException ex) => ex.Failure switch
    {
        AiFailure.Unauthorized => new(AiAvailability.Invalid, "APIキーが正しくないか、権限がありません。"),
        AiFailure.NotFound => new(AiAvailability.Invalid, "エンドポイントまたはデプロイ名が見つかりません。"),
        AiFailure.BadRequest => new(AiAvailability.Invalid, "要求が受け付けられませんでした。デプロイしたモデルを確認してください。"),
        AiFailure.RateLimited => new(AiAvailability.Unverified, "混み合っているため確認できませんでした。あとでもう一度試します。"),
        AiFailure.Network => new(AiAvailability.Unverified, "接続できませんでした。あとでもう一度試します。"),
        _ => new(AiAvailability.Unverified, "一時的なエラーで確認できませんでした。あとでもう一度試します。")
    };

    public static async Task<AiStatus> CheckAsync(AiConnection? connection, HttpClient http, CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            return NotConfigured;
        }

        try
        {
            await new AzureOpenAiClient(http, connection).CheckAsync(cancellationToken).ConfigureAwait(false);
            return Available;
        }
        catch (AiException ex)
        {
            return FromFailure(ex);
        }
    }
}
