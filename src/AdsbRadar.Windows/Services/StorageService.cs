using System.Text;
using Windows.Storage;

namespace AdsbRadar.Windows.Services;

/// <summary>
/// アプリデータ配下へのファイル読み書き・ディレクトリ管理を行う。
/// MSIX パッケージ実行時は LocalFolder、スタンドアロン exe 実行時は %LocalAppData%\AdsbRadarDesktop を使用する。
/// </summary>
public sealed class StorageService
{
    public const string SettingsFileName = "settings.json";
    public const string ProfilesFileName = "profiles.json";
    public const string AirportsFileName = "airports_jp.json";
    public const string SecretsFileName = "secrets.dpapi";
    public const string LogFileName = "adsbradar.log";
    public const string TilesFolderName = "tiles";
    public const string BackgroundsFolderName = "backgrounds";
    public const string BackgroundIndexFileName = "index.txt";

    private static readonly object LogLock = new();

    public static StorageService Instance { get; } = new();

    public string DataDirectory { get; }
    public string TilesDirectory { get; }
    public string BackgroundsDirectory { get; }

    private StorageService()
    {
        DataDirectory = ResolveDataDirectory();
        TilesDirectory = Path.Combine(DataDirectory, TilesFolderName);
        BackgroundsDirectory = Path.Combine(DataDirectory, BackgroundsFolderName);

        try
        {
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(TilesDirectory);
            Directory.CreateDirectory(BackgroundsDirectory);
        }
        catch
        {
            // 起動直後の作成失敗は各読み書き時に再試行・通知する
        }
    }

    public string GetPath(string fileName) => Path.Combine(DataDirectory, fileName);

    public string BackgroundIndexPath => Path.Combine(BackgroundsDirectory, BackgroundIndexFileName);

    public string? ReadTextIfExists(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AppendLog($"[読込失敗] {Path.GetFileName(path)}: {ex.GetType().Name}");
            return null;
        }
    }

    public void WriteTextAtomic(string path, string content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // 一時ファイル削除失敗は無視する
            }
            throw;
        }
    }

    public void DeleteFile(string fileName)
    {
        string path = GetPath(fileName);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[削除失敗] {fileName}: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// 診断ログへ 1 行追記する。API キーなどの認証情報は絶対に渡さないこと。
    /// </summary>
    public void AppendLog(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(DataDirectory);
                string line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
                File.AppendAllText(GetPath(LogFileName), line, Encoding.UTF8);
            }
        }
        catch
        {
            // ログ記録中の二次例外は無視する
        }
    }

    public static (int FileCount, long TotalBytes) GetDirectoryStats(string directoryPath)
    {
        try
        {
            if (!Directory.Exists(directoryPath))
            {
                return (0, 0);
            }

            int count = 0;
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    total += new FileInfo(file).Length;
                    count++;
                }
                catch
                {
                    // 競合等で参照できない個別ファイルは集計から除く
                }
            }
            return (count, total);
        }
        catch
        {
            return (0, 0);
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} MB";
        return $"{mb / 1024.0:F2} GB";
    }

    private static string ResolveDataDirectory()
    {
        if (AppRuntimeEnvironment.IsPackaged)
        {
            try
            {
                return ApplicationData.Current.LocalFolder.Path;
            }
            catch
            {
                // LocalFolder 取得不可時は非パッケージ保存先へフォールバック
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "AdsbRadarDesktop");
    }
}
