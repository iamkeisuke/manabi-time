using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ManabiTime.Diagnostics;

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
internal sealed class AzureOpenAiClient(HttpClient http, AiConnection connection, LocalLog? log = null)
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(90);
    private static readonly JsonSerializerOptions RelaxedJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly LocalLog log = log ?? LocalLog.Shared;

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
        string requestId = Guid.NewGuid().ToString("N");
        string requestBody = body.ToJsonString();
        log.Write("AiRequest", new { RequestId = requestId, Body = RedactNode(body) });

        if (!AiEndpoint.TryNormalize(connection.Endpoint, out string endpoint))
        {
            LogFailure(requestId, "InvalidEndpoint");
            throw new AiException(AiFailure.NotFound, "The endpoint URL is invalid.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/openai/v1/chat/completions")
        {
            Content = new StringContent(requestBody, Encoding.UTF8, "application/json")
        };
        message.Headers.Add("api-key", connection.ApiKey);

        string text;
        try
        {
            using HttpResponseMessage response = await http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            log.Write("AiResponse", new
            {
                RequestId = requestId,
                StatusCode = (int)response.StatusCode,
                Body = Redact(text)
            });
            if (!response.IsSuccessStatusCode)
            {
                AiFailure failure = ClassifyStatus(response.StatusCode, text);
                LogFailure(requestId, failure.ToString());
                throw new AiException(failure, $"Azure OpenAI returned {(int)response.StatusCode}.");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailure(requestId, "Timeout");
            throw new AiException(AiFailure.Network, "The request timed out.");
        }
        catch (OperationCanceledException)
        {
            LogFailure(requestId, "Canceled");
            throw;
        }
        catch (HttpRequestException ex)
        {
            LogFailure(requestId, "Network");
            throw new AiException(AiFailure.Network, "Could not reach Azure OpenAI.", ex);
        }
        catch (IOException ex)
        {
            LogFailure(requestId, "ResponseRead");
            throw new AiException(AiFailure.Network, "The response could not be received.", ex);
        }

        try
        {
            JsonNode? choice = JsonNode.Parse(text)?["choices"]?[0];
            if (choice?["finish_reason"]?.GetValue<string>() == "content_filter")
            {
                LogFailure(requestId, "ContentFiltered");
                throw new AiException(AiFailure.ContentFiltered, "The response was filtered.");
            }

            string? content = choice?["message"]?["content"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(content))
            {
                LogFailure(requestId, "InvalidResponse");
                throw new AiException(AiFailure.InvalidResponse, "The response has no content.");
            }

            return content;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            LogFailure(requestId, "InvalidResponse");
            throw new AiException(AiFailure.InvalidResponse, "The response could not be read.", ex);
        }
    }

    private string Redact(string text) => string.IsNullOrEmpty(connection.ApiKey)
        ? text
        : text.Replace(connection.ApiKey, "[REDACTED]", StringComparison.Ordinal)
            .Replace(JsonSerializer.Serialize(connection.ApiKey)[1..^1], "[REDACTED]", StringComparison.Ordinal)
            .Replace(JsonSerializer.Serialize(connection.ApiKey, RelaxedJsonOptions)[1..^1], "[REDACTED]", StringComparison.Ordinal);

    private JsonNode? RedactNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            var result = new JsonObject();
            foreach ((string key, JsonNode? value) in obj)
            {
                result[key] = RedactNode(value);
            }

            return result;
        }

        if (node is JsonArray array)
        {
            return new JsonArray(array.Select(RedactNode).ToArray());
        }

        return node is JsonValue json && json.TryGetValue(out string? text)
            ? JsonValue.Create(Redact(text))
            : node?.DeepClone();
    }

    private void LogFailure(string requestId, string failure) =>
        log.Write("AiFailure", new { RequestId = requestId, Failure = failure });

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
