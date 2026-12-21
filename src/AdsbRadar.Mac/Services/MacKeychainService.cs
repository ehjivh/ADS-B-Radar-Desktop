using System.Diagnostics;
using AdsbRadar.Core.AirLabs;

namespace AdsbRadar.Mac.Services;

/// <summary>
/// macOS キーチェーン（/usr/bin/security の generic password）経由で AirLabs API キーを保存・取得・確認・削除する。
/// シェルは経由せず ProcessStartInfo.ArgumentList を直接使用する。
/// 平文キーは表示・ログ・バックアップに含めない。
/// </summary>
public sealed class MacKeychainService
{
    public const string ServiceName = "com.github.ehjivh.adsbradar";
    public const string AirLabsKeyAccount = "airlabs_api_key";

    private const string SecurityExecutable = "/usr/bin/security";
    private const int ExitItemNotFound = 44;
    private const int CommandTimeoutMs = 10_000;

    public static MacKeychainService Instance { get; } = new();

    public bool IsSupported => OperatingSystem.IsMacOS() && File.Exists(SecurityExecutable);

    private MacKeychainService() { }

    public bool HasAirLabsApiKey() => HasGenericPassword(AirLabsKeyAccount);

    /// <summary>
    /// AirLabs API 呼び出しの内部処理専用。UI 表示やログ出力に使わないこと。
    /// </summary>
    public string? GetAirLabsApiKey() => GetGenericPassword(AirLabsKeyAccount);

    public bool SaveAirLabsApiKey(string? rawKey)
    {
        string? normalized = AirLabsLogic.ParseKeyFileContent(rawKey);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return DeleteAirLabsApiKey();
        }
        return SaveGenericPassword(AirLabsKeyAccount, normalized);
    }

    public bool DeleteAirLabsApiKey() => DeleteGenericPassword(AirLabsKeyAccount);

    private bool SaveGenericPassword(string account, string secret)
    {
        var result = RunSecurity("add-generic-password", "-U", "-s", ServiceName, "-a", account, "-w", secret);
        return result.Success && result.ExitCode == 0;
    }

    private string? GetGenericPassword(string account)
    {
        var result = RunSecurity("find-generic-password", "-s", ServiceName, "-a", account, "-w");
        if (!result.Success || result.ExitCode != 0)
        {
            return null;
        }
        string trimmed = result.StdOut.TrimEnd('\r', '\n');
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private bool HasGenericPassword(string account)
    {
        var result = RunSecurity("find-generic-password", "-s", ServiceName, "-a", account);
        return result.Success && result.ExitCode == 0;
    }

    private bool DeleteGenericPassword(string account)
    {
        var result = RunSecurity("delete-generic-password", "-s", ServiceName, "-a", account);
        return result.Success && (result.ExitCode == 0 || result.ExitCode == ExitItemNotFound);
    }

    private readonly record struct SecurityCommandResult(bool Success, int ExitCode, string StdOut);

    private SecurityCommandResult RunSecurity(params string[] args)
    {
        if (!IsSupported)
        {
            return new SecurityCommandResult(false, -1, string.Empty);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = SecurityExecutable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return new SecurityCommandResult(false, -1, string.Empty);
            }

            Task<string> outTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(CommandTimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 終了処理失敗は無視する
                }
                return new SecurityCommandResult(false, -1, string.Empty);
            }

            string stdOut = outTask.GetAwaiter().GetResult();
            _ = errTask.GetAwaiter().GetResult();
            return new SecurityCommandResult(true, process.ExitCode, stdOut);
        }
        catch
        {
            // 認証情報を含む可能性があるため詳細例外メッセージは出力しない
            return new SecurityCommandResult(false, -1, string.Empty);
        }
    }
}
