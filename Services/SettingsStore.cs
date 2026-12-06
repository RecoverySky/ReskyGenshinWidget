using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReskyGenshinWidget.Models;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// 设置保存在 %LOCALAPPDATA%\ReskyGenshinWidget\settings.json。
/// Cookie 使用 Windows DPAPI（当前用户）加密，不落明文。
/// </summary>
public sealed class SettingsStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GenshinWidget.Cookie.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _directory;
    private readonly string _filePath;

    public SettingsStore()
    {
        _directory = ResolveWritableDirectory();
        _filePath = Path.Combine(_directory, "settings.json");
        MigrateLegacyData(_directory);
    }

    public string FilePath => _filePath;

    public bool Exists => File.Exists(_filePath);

    /// <summary>
    /// 优先 %LOCALAPPDATA%；在受限/便携环境（例如沙箱、只读用户目录）下回退到程序目录 data。
    /// </summary>
    private static string ResolveWritableDirectory()
    {
        var candidates = new List<string>();
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "data"));

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            candidates.Add(Path.Combine(local, "ReskyGenshinWidget"));
        }

        candidates.Add(Path.Combine(Path.GetTempPath(), "ReskyGenshinWidget"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return candidate;
            }
            catch
            {
                // 换下一个候选目录。
            }
        }

        return AppContext.BaseDirectory;
    }

    /// <summary>
    /// 项目改名后，把旧目录里的配置和指纹复制到新目录；旧 DPAPI entropy 保持不变。
    /// </summary>
    private static void MigrateLegacyData(string targetDirectory)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var sources = new List<string>();
        if (!string.IsNullOrWhiteSpace(local))
        {
            sources.Add(Path.Combine(local, "GenshinWidget"));
        }
        sources.Add(Path.Combine(Path.GetTempPath(), "GenshinWidget"));

        foreach (var source in sources)
        {
            if (string.Equals(source, targetDirectory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var name in new[] { "settings.json", "device.json" })
            {
                var from = Path.Combine(source, name);
                var to = Path.Combine(targetDirectory, name);
                if (!File.Exists(from) || File.Exists(to))
                {
                    continue;
                }

                try
                {
                    File.Copy(from, to);
                }
                catch
                {
                    // 迁移失败不阻塞启动，用户重新登录即可。
                }
            }
        }
    }

    public async Task<WidgetSettings> LoadAsync()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new WidgetSettings();
            }

            var json = await File.ReadAllTextAsync(_filePath, Encoding.UTF8).ConfigureAwait(false);
            var settings = JsonSerializer.Deserialize<WidgetSettings>(json, JsonOptions) ?? new WidgetSettings();
            if (!HasJsonProperty(json, nameof(WidgetSettings.StartWithWindows)))
            {
                settings.StartWithWindows = true;
            }
            Sanitize(settings);
            return settings;
        }
        catch
        {
            return new WidgetSettings();
        }
    }

    public WidgetSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new WidgetSettings();
            }

            var json = File.ReadAllText(_filePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<WidgetSettings>(json, JsonOptions) ?? new WidgetSettings();
            if (!HasJsonProperty(json, nameof(WidgetSettings.StartWithWindows)))
            {
                settings.StartWithWindows = true;
            }
            Sanitize(settings);
            return settings;
        }
        catch
        {
            return new WidgetSettings();
        }
    }

    public async Task SaveAsync(WidgetSettings settings)
    {
        Sanitize(settings);
        Directory.CreateDirectory(_directory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var temp = _filePath + ".tmp";
        await File.WriteAllTextAsync(temp, json, new UTF8Encoding(false)).ConfigureAwait(false);
        File.Move(temp, _filePath, overwrite: true);
    }

    public bool TrySave(WidgetSettings settings, out string? error)
    {
        try
        {
            Sanitize(settings);
            Directory.CreateDirectory(_directory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_filePath, json, new UTF8Encoding(false));
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = $"{_filePath}：{ex.Message}";
            return false;
        }
    }

    public void Save(WidgetSettings settings) => _ = TrySave(settings, out _);

    /// <summary>把用户粘贴的 Cookie 加密。空字符串表示清除。</summary>
    public void SetCookie(WidgetSettings settings, string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            settings.CookieEncrypted = null;
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(cookie.Trim());
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        settings.CookieEncrypted = Convert.ToBase64String(protectedBytes);
    }

    /// <summary>解密 Cookie；失败返回 null（例如换了 Windows 用户或配置文件被复制）。</summary>
    public string? GetCookie(WidgetSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.CookieEncrypted))
        {
            return null;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(settings.CookieEncrypted);
            var bytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static bool HasJsonProperty(string json, string propertyName)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(propertyName, out _);
        }
        catch
        {
            return false;
        }
    }

    private static void Sanitize(WidgetSettings settings)
    {
        if (settings.RefreshMinutes is not (1 or 3 or 5 or 10 or 15))
        {
            settings.RefreshMinutes = 5;
        }

        if (string.IsNullOrWhiteSpace(settings.Server))
        {
            settings.Server = ServerCatalog.FromUid(settings.Uid) ?? "cn_gf01";
        }

        if (settings.BackdropMode is not ("liquid" or "blur"))
        {
            settings.BackdropMode = "liquid";
        }

        settings.BackdropOpacity = Math.Clamp(settings.BackdropOpacity, 0.1, 1.0);

        if (!IsValidColor(settings.GlassTint))
        {
            settings.GlassTint = "#12000000";
        }

        if (string.IsNullOrWhiteSpace(settings.DeviceId))
        {
            settings.DeviceId = DeviceIdentity.New();
        }
        else
        {
            settings.DeviceId = DeviceIdentity.Normalize(settings.DeviceId);
        }

        var order = new List<string>();
        foreach (var key in settings.ComponentOrder ?? new List<string>())
        {
            if (WidgetComponents.All.Contains(key, StringComparer.Ordinal) && !order.Contains(key, StringComparer.Ordinal))
            {
                order.Add(key);
            }
        }

        foreach (var key in WidgetComponents.All)
        {
            if (!order.Contains(key, StringComparer.Ordinal))
            {
                order.Add(key);
            }
        }

        settings.ComponentOrder = order;

        settings.HiddenComponents = (settings.HiddenComponents ?? new List<string>())
            .Where(key => WidgetComponents.All.Contains(key, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsValidColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var hex = value.Trim().TrimStart('#');
        return hex.Length is 6 or 8
            && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out _);
    }
}
