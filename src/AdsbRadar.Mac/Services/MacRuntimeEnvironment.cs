using System.Runtime.InteropServices;

namespace AdsbRadar.Mac.Services;

/// <summary>
/// Mac 版の実行形態（.app バンドル / 直接実行）と環境情報を集約する。
/// </summary>
public static class MacRuntimeEnvironment
{
    public const string AppVersion = "0.1.0";

    private static readonly Lazy<bool> IsAppBundleLazy = new(DetectIsAppBundle);

    public static bool IsAppBundle => IsAppBundleLazy.Value;

    public static string RuntimeModeLabel => IsAppBundle ? "macOS アプリバンドル (.app)" : "直接実行 (dotnet)";

    public static string ArchitectureLabel => RuntimeInformation.ProcessArchitecture.ToString();

    public static string OsDescription => RuntimeInformation.OSDescription;

    private static bool DetectIsAppBundle()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            return baseDir.Contains(".app/Contents/MacOS", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
