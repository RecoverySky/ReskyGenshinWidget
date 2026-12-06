namespace ReskyGenshinWidget.Models;

public sealed record ServerOption(string Key, string DisplayName);

/// <summary>原神区服目录与 UID 前缀推断。</summary>
public static class ServerCatalog
{
    public static readonly IReadOnlyList<ServerOption> Options = new[]
    {
        new ServerOption("cn_gf01", "天空岛 · 国服"),
        new ServerOption("cn_qd01", "世界树 · 国服"),
        new ServerOption("os_usa", "美服"),
        new ServerOption("os_euro", "欧服"),
        new ServerOption("os_asia", "亚服"),
        new ServerOption("os_cht", "港澳台服"),
    };

    public static bool IsOverseas(string? server) =>
        !string.IsNullOrWhiteSpace(server)
        && server.StartsWith("os_", StringComparison.OrdinalIgnoreCase);

    public static string DisplayName(string? server) =>
        Options.FirstOrDefault(o => string.Equals(o.Key, server, StringComparison.OrdinalIgnoreCase))?.DisplayName
        ?? (string.IsNullOrWhiteSpace(server) ? "未知区服" : server);

    public static int IndexOf(string? server)
    {
        for (var i = 0; i < Options.Count; i++)
        {
            if (string.Equals(Options[i].Key, server, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>国服 UID 为 9 位，首位 1-4 天空岛、5 世界树；国际服首位 6-9。</summary>
    public static string? FromUid(string? uid)
    {
        uid = uid?.Trim();
        if (string.IsNullOrEmpty(uid) || uid.Length < 1)
        {
            return null;
        }

        return uid[0] switch
        {
            '1' or '2' or '3' or '4' => "cn_gf01",
            '5' => "cn_qd01",
            '6' => "os_usa",
            '7' => "os_euro",
            '8' => "os_asia",
            '9' => "os_cht",
            _ => null,
        };
    }

    public static bool IsValidUid(string? uid)
    {
        uid = uid?.Trim();
        return !string.IsNullOrEmpty(uid)
            && uid.Length is >= 8 and <= 10
            && uid.All(char.IsAsciiDigit);
    }

    public static string NormalizeUid(string? uid) => (uid ?? string.Empty).Trim();
}
