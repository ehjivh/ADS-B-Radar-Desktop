using AdsbRadar.Core.Http;

namespace AdsbRadar.Windows.Services;

/// <summary>
/// Core の <see cref="SystemHttpTransport"/> をラップし、個別タイムアウト時に発生する
/// OperationCanceledException を TimeoutException へ変換する。
/// これにより呼び出し元の明示キャンセルとタイムアウトを正しく区別できる。
/// </summary>
public sealed class SafeHttpTransport : IHttpTransport, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly SystemHttpTransport _inner;
    private bool _disposed;

    public SafeHttpTransport()
    {
        _httpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"AdsbRadarDesktop/{AppRuntimeEnvironment.AppVersion} (personal, non-commercial)");
        _inner = new SystemHttpTransport(_httpClient);
    }

    public async Task<HttpTransportResponse> GetAsync(
        HttpTransportRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _inner.GetAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("通信がタイムアウトしました。", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _inner.Dispose();
        _httpClient.Dispose();
    }
}
