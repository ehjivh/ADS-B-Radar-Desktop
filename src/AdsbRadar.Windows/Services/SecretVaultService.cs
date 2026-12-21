using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AdsbRadar.Core.AirLabs;

namespace AdsbRadar.Windows.Services;

/// <summary>
/// AirLabs API キーを DPAPI（CurrentUser スコープ）で暗号化してローカル保存する。
/// 平文キーは表示・ログ・エクスポートに含めない。
/// </summary>
public sealed class SecretVaultService
{
    private const string AirLabsKeyEntry = "airlabs_api_key";

    private static readonly object DpapiLock = new();
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("AdsbRadar.Windows.SecretVault.v1");

    public static SecretVaultService Instance { get; } = new();

    private SecretVaultService() { }

    public bool HasAirLabsApiKey()
    {
        string? value = Retrieve(AirLabsKeyEntry);
        return !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>
    /// AirLabs API 呼び出しの内部処理専用。UI 表示やログ出力に使わないこと。
    /// </summary>
    public string? GetAirLabsApiKey()
    {
        string? value = Retrieve(AirLabsKeyEntry);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public bool SaveAirLabsApiKey(string? rawKey)
    {
        string? normalized = AirLabsLogic.ParseKeyFileContent(rawKey);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            DeleteAirLabsApiKey();
            return true;
        }
        return Store(AirLabsKeyEntry, normalized);
    }

    public void DeleteAirLabsApiKey()
    {
        lock (DpapiLock)
        {
            string path = StorageService.Instance.GetPath(StorageService.SecretsFileName);
            if (!File.Exists(path)) return;

            var map = LoadDpapiMap();
            if (map.Remove(AirLabsKeyEntry))
            {
                SaveDpapiMap(map);
            }
        }
    }

    private static string? Retrieve(string entryKey)
    {
        lock (DpapiLock)
        {
            var map = LoadDpapiMap();
            return map.TryGetValue(entryKey, out string? value) ? value : null;
        }
    }

    private static bool Store(string entryKey, string secret)
    {
        lock (DpapiLock)
        {
            var map = LoadDpapiMap();
            map[entryKey] = secret;
            return SaveDpapiMap(map);
        }
    }

    private static Dictionary<string, string> LoadDpapiMap()
    {
        string path = StorageService.Instance.GetPath(StorageService.SecretsFileName);
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[]? plainBytes = null;
        try
        {
            byte[] encryptedBytes = File.ReadAllBytes(path);
            if (encryptedBytes.Length == 0)
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            plainBytes = ProtectedData.Unprotect(encryptedBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(plainBytes);
            return parsed is not null
                ? new Dictionary<string, string>(parsed, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            StorageService.Instance.AppendLog($"[認証情報読込エラー] DPAPI復号に失敗しました（{ex.GetType().Name}）");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    private static bool SaveDpapiMap(Dictionary<string, string> map)
    {
        string path = StorageService.Instance.GetPath(StorageService.SecretsFileName);
        if (map.Count == 0)
        {
            StorageService.Instance.DeleteFile(StorageService.SecretsFileName);
            return true;
        }

        byte[]? plainBytes = null;
        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(StorageService.Instance.DataDirectory);
            plainBytes = JsonSerializer.SerializeToUtf8Bytes(map);
            byte[] encryptedBytes = ProtectedData.Protect(plainBytes, DpapiEntropy, DataProtectionScope.CurrentUser);

            tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, encryptedBytes);
            File.Move(tempPath, path, overwrite: true);
            tempPath = null;
            return true;
        }
        catch (Exception ex)
        {
            StorageService.Instance.AppendLog($"[認証情報保存エラー] DPAPI暗号化保存に失敗しました（{ex.GetType().Name}）");
            return false;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
            if (tempPath is not null)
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
            }
        }
    }
}
