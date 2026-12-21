using System.Text;
using AdsbRadar.Core.Http;

namespace AdsbRadar.Core.Tests;

/// <summary>
/// 外部テストフレームワーク非依存の最小自己テストハーネス。
/// </summary>
internal sealed class TestRunner
{
    public int Passed { get; private set; }
    public int Failed { get; private set; }

    public void Run(string name, Action body)
    {
        try
        {
            body();
            Passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            Failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    public async Task RunAsync(string name, Func<Task> body)
    {
        try
        {
            await body().ConfigureAwait(false);
            Passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            Failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    public static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void AssertNear(double actual, double expected, double tolerance, string label)
    {
        if (double.IsNaN(actual) || double.IsInfinity(actual) || Math.Abs(actual - expected) > tolerance)
        {
            throw new InvalidOperationException($"{label}: expected {expected} ± {tolerance}, actual {actual}");
        }
    }

    public static void AssertEqual<T>(T actual, T expected, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidOperationException($"{label}: expected '{expected}', actual '{actual}'");
        }
    }
}

/// <summary>
/// テスト用のモック HTTP トランスポート。実通信は一切行わない。
/// </summary>
internal sealed class MockHttpTransport : IHttpTransport
{
    private readonly Func<HttpTransportRequest, CancellationToken, Task<HttpTransportResponse>> _handler;

    public List<HttpTransportRequest> Requests { get; } = [];

    public MockHttpTransport(Func<HttpTransportRequest, CancellationToken, Task<HttpTransportResponse>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public MockHttpTransport(Func<HttpTransportRequest, HttpTransportResponse> syncHandler)
        : this((req, _) => Task.FromResult(syncHandler(req)))
    {
    }

    public Task<HttpTransportResponse> GetAsync(
        HttpTransportRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return _handler(request, cancellationToken);
    }

    public static HttpTransportResponse JsonResponse(
        string json,
        int statusCode = 200,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        return new HttpTransportResponse(
            statusCode,
            Encoding.UTF8.GetBytes(json),
            headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Content-Type"] = "application/json",
            });
    }

    public static HttpTransportResponse BytesResponse(
        byte[] body,
        int statusCode = 200,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        return new HttpTransportResponse(
            statusCode,
            body,
            headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }
}
