using System.Net.Http.Headers;
using System.Text;

namespace AdsbRadar.Core.Http;

/// <summary>
/// 外部通信の要求情報。API キーなどの認証情報は URL やログへ残さないこと。
/// </summary>
public sealed record HttpTransportRequest(
    string Url,
    IReadOnlyDictionary<string, string>? Headers = null,
    TimeSpan? Timeout = null);

/// <summary>
/// 外部通信の応答情報。
/// </summary>
public sealed record HttpTransportResponse(
    int StatusCode,
    byte[] Body,
    IReadOnlyDictionary<string, string> Headers)
{
    public bool IsSuccess => StatusCode >= 200 && StatusCode < 300;

    public string BodyAsUtf8() => Encoding.UTF8.GetString(Body);

    public string? GetHeader(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        foreach (var kv in Headers)
        {
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return kv.Value;
            }
        }

        return null;
    }
}

/// <summary>
/// テスト時にモックへ差し替えられる HTTP 取得インターフェース。
/// </summary>
public interface IHttpTransport
{
    Task<HttpTransportResponse> GetAsync(
        HttpTransportRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 標準の <see cref="HttpClient"/> を使う HTTP 取得実装。
/// </summary>
public sealed class SystemHttpTransport : IHttpTransport, IDisposable
{
    public const string DefaultUserAgent = "AdsbRadarDesktop/0.1 (personal, non-commercial)";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;

    public SystemHttpTransport(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
            _ownsClient = true;
        }
    }

    public async Task<HttpTransportResponse> GetAsync(
        HttpTransportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var message = new HttpRequestMessage(HttpMethod.Get, request.Url);
        if (request.Headers is not null)
        {
            foreach (var kv in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
        }

        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0 &&
            !message.Headers.Contains("User-Agent"))
        {
            message.Headers.UserAgent.Add(new ProductInfoHeaderValue("AdsbRadarDesktop", "0.1"));
        }

        CancellationTokenSource? timeoutCts = null;
        CancellationTokenSource? linkedCts = null;
        try
        {
            var token = cancellationToken;
            if (request.Timeout.HasValue && request.Timeout.Value > TimeSpan.Zero)
            {
                timeoutCts = new CancellationTokenSource(request.Timeout.Value);
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
                token = linkedCts.Token;
            }

            using var response = await _httpClient.SendAsync(
                message,
                HttpCompletionOption.ResponseContentRead,
                token).ConfigureAwait(false);

            var body = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var h in response.Headers)
            {
                headers[h.Key] = string.Join(", ", h.Value);
            }

            foreach (var h in response.Content.Headers)
            {
                headers[h.Key] = string.Join(", ", h.Value);
            }

            return new HttpTransportResponse((int)response.StatusCode, body, headers);
        }
        finally
        {
            linkedCts?.Dispose();
            timeoutCts?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
