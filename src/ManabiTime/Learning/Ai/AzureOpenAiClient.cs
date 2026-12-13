using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ManabiTime.Learning.Ai;

// Endpoint and deployment are stored in settings.json; the API key lives in Windows Credential Manager.
internal sealed record AiConnection(string Endpoint, string Deployment, string ApiKey);

internal enum AiFailure
{
    Network,
    Unauthorized,
    NotFound,
    BadRequest,
    RateLimited,
    Server,
    ContentFiltered,
    InvalidResponse
}

internal sealed class AiException(AiFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiFailure Failure { get; } = failure;

    // Problems that will not go away by retrying later: the key or the settings must be fixed by a parent.
    public bool IsConfigurationProblem => Failure is AiFailure.Unauthorized or AiFailure.NotFound;
}

internal static class AiEndpoint
{
    public const int MaxDeploymentLength = 64;

    // Accepts https://<name>.openai.azure.com/, https://<name>.services.ai.azure.com/ and the same with /openai/v1.
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = "";
        if (!Uri.TryCreate(input?.Trim(), UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        foreach (string suffix in new[] { "/openai/v1", "/openai" })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^suffix.Length];
                break;
            }
        }

        normalized = $"{uri.Scheme}://{uri.Authority}{path}";
        return true;
    }

    public static bool IsValidDeployment(string? deployment) =>
        !string.IsNullOrWhiteSpace(deployment)
        && deployment.Length <= MaxDeploymentLength
        && deployment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

// Calls the Azure OpenAI v1 Chat Completions API with structured outputs.
internal sealed class AzureOpenAiClient(HttpClient http, AiConnection connection)
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(90);

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["model"] = connection.Deployment,
            ["messages"] = new JsonArray(Message("user", "「OK」とだけ答えてください。"))
        };
        await SendAsync(body, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> GetJsonAsync(AiQuestionRequest request, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["model"] = connection.Deployment,
            ["messages"] = new JsonArray(Message("system", request.SystemPrompt), Message("user", request.UserPrompt)),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = request.SchemaName,
                    ["strict"] = true,
                    ["schema"] = request.Schema.DeepClone()
                }
            }
        };
        return await SendAsync(body, cancellationToken).ConfigureAwait(false);
    }

    private static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };

    private async Task<string> SendAsync(JsonObject body, CancellationToken cancellationToken)
    {
        if (!AiEndpoint.TryNormalize(connection.Endpoint, out string endpoint))
        {
            throw new AiException(AiFailure.NotFound, "The endpoint URL is invalid.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/openai/v1/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        message.Headers.Add("api-key", connection.ApiKey);

        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException(AiFailure.Network, "The request timed out.");
        }
        catch (HttpRequestException ex)
        {
            throw new AiException(AiFailure.Network, "Could not reach Azure OpenAI.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new AiException(ClassifyStatus(response.StatusCode, text), $"Azure OpenAI returned {(int)response.StatusCode}.");
            }
        }

        try
        {
            JsonNode? choice = JsonNode.Parse(text)?["choices"]?[0];
            if (choice?["finish_reason"]?.GetValue<string>() == "content_filter")
            {
                throw new AiException(AiFailure.ContentFiltered, "The response was filtered.");
            }

            string? content = choice?["message"]?["content"]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(content)
                ? throw new AiException(AiFailure.InvalidResponse, "The response has no content.")
                : content;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new AiException(AiFailure.InvalidResponse, "The response could not be read.", ex);
        }
    }

    private static AiFailure ClassifyStatus(HttpStatusCode status, string body) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiFailure.Unauthorized,
        HttpStatusCode.NotFound => AiFailure.NotFound,
        HttpStatusCode.TooManyRequests => AiFailure.RateLimited,
        HttpStatusCode.BadRequest when body.Contains("content_filter", StringComparison.OrdinalIgnoreCase) => AiFailure.ContentFiltered,
        HttpStatusCode.BadRequest => AiFailure.BadRequest,
        _ when (int)status >= 500 => AiFailure.Server,
        _ => AiFailure.BadRequest
    };
}
