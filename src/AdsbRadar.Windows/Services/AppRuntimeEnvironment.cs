using System.Runtime.InteropServices;
using Windows.ApplicationModel;

namespace AdsbRadar.Windows.Services;

/// <summary>
/// 実行形態（MSIX パッケージ / スタンドアロン exe）と環境情報を集約する。
/// </summary>
public static class AppRuntimeEnvironment
{
    // packaging/build-unpackaged.ps1 および build-installer.ps1 が正規表現でこの定数を参照する
    public const string AppVersion = "0.1.0";

    private static readonly Lazy<bool> IsPackagedLazy = new(DetectIsPackaged);

    public static bool IsPackaged => IsPackagedLazy.Value;

    public static string RuntimeModeLabel => IsPackaged ? "MSIX パッケージ" : "スタンドアロン (exe)";

    public static string ArchitectureLabel => RuntimeInformation.ProcessArchitecture.ToString();

    public static string OsDescription => RuntimeInformation.OSDescription;

    private static bool DetectIsPackaged()
    {
        try
        {
            _ = Package.Current.Id;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
