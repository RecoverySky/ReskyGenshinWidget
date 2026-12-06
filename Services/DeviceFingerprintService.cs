using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// 米游社设备指纹：优先从 public-data-api 获取服务器签发的 device_fp，
/// 获取失败时使用 10 位数字兜底，保证 x-rpc-device_fp 不会为空或全 0。
/// </summary>
public static class DeviceFingerprintService
{
    private const string Endpoint = "https://public-data-api.mihoyo.com/device-fp/api/getFp";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly object Gate = new();
    private static DeviceProfile? _profile;

    public static string Fp
    {
        get
        {
            EnsureLoaded();
            return _profile!.Fp;
        }
    }

    public static string DeviceId
    {
        get
        {
            EnsureLoaded();
            return _profile!.Id;
        }
    }

    public static async Task InitializeAsync(string? preferredDeviceId = null)
    {
        EnsureLoaded();

        var preferred = string.IsNullOrWhiteSpace(preferredDeviceId)
            ? null
            : DeviceIdentity.Normalize(preferredDeviceId);

        if (preferred is not null && !DeviceIdentity.Same(_profile!.Id, preferred))
        {
            // 设备号由登录会话决定；指纹必须用同一个 device_id 生成，不能各生成一个。
            var profile = new DeviceProfile
            {
                Id = preferred,
                Fp = CreateFallbackFp(),
                Oaid = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                SeedId = Guid.NewGuid().ToString(),
                SeedTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            };
            lock (Gate)
            {
                _profile = profile;
                Save(profile);
            }
        }
        else if (preferred is not null && !string.Equals(_profile!.Id, preferred, StringComparison.Ordinal))
        {
            // 兼容旧版 32 位无连字符设备号：只改格式，保留已注册的 device_fp。
            lock (Gate)
            {
                _profile!.Id = preferred;
                Save(_profile);
            }
        }

        if (IsServerFp(_profile!.Fp))
        {
            return;
        }

        try
        {
            var profile = _profile;
            var payload = new Dictionary<string, object>
            {
                ["device_id"] = profile.Id,
                ["seed_id"] = profile.SeedId,
                ["seed_time"] = profile.SeedTime,
                ["platform"] = "2",
                ["device_fp"] = profile.Fp,
                ["appName"] = "bbs_cn",
                ["ext_fields"] = JsonSerializer.Serialize(BuildExtFields(profile.Oaid)),
            };

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(Endpoint, content).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(body))
            {
                return;
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (!root.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object ||
                GetInt(data, "code") != 200)
            {
                return;
            }

            var fp = GetString(data, "device_fp");
            if (!string.IsNullOrWhiteSpace(fp))
            {
                lock (Gate)
                {
                    _profile.Fp = fp.Trim();
                    Save(_profile);
                }
            }
        }
        catch
        {
            // 网络或风控失败时保留本地兜底指纹，不阻塞启动。
        }
    }

    private static void EnsureLoaded()
    {
        if (_profile is not null)
        {
            return;
        }

        lock (Gate)
        {
            if (_profile is not null)
            {
                return;
            }

            try
            {
                var path = DeviceFile;
                if (File.Exists(path))
                {
                    var loaded = JsonSerializer.Deserialize<DeviceProfile>(File.ReadAllText(path));
                    if (loaded is not null && !string.IsNullOrWhiteSpace(loaded.Id))
                    {
                        Normalize(loaded);
                        _profile = loaded;
                        return;
                    }
                }
            }
            catch
            {
                // 缓存损坏时重建。
            }

            var created = new DeviceProfile
            {
                Id = DeviceIdentity.New(),
                Fp = CreateFallbackFp(),
                Oaid = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                SeedId = Guid.NewGuid().ToString(),
                SeedTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            };
            _profile = created;
            Save(created);
        }
    }

    private static string DeviceFile
    {
        get
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "device.json");
        }
    }

    private static void Normalize(DeviceProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Fp))
        {
            profile.Fp = CreateFallbackFp();
        }
        if (string.IsNullOrWhiteSpace(profile.Oaid))
        {
            profile.Oaid = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }
        if (string.IsNullOrWhiteSpace(profile.SeedId))
        {
            profile.SeedId = Guid.NewGuid().ToString();
        }
        if (string.IsNullOrWhiteSpace(profile.SeedTime))
        {
            profile.SeedTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        }
    }

    private static bool IsServerFp(string fp) =>
        fp.Length is >= 12 and <= 16 && fp.All(Uri.IsHexDigit);

    private static string CreateFallbackFp()
    {
        Span<byte> bytes = stackalloc byte[1];
        RandomNumberGenerator.Fill(bytes);
        var first = (char)('1' + bytes[0] % 9);
        return first + RandomNumberGenerator.GetInt32(100000000, 1000000000).ToString();
    }

    private static Dictionary<string, object> BuildExtFields(string oaid) => new()
    {
        ["oaid"] = oaid,
        ["vaid"] = "",
        ["aaid"] = "",
        ["androidId"] = "",
        ["serialNumber"] = "",
        ["board"] = "taro",
        ["brand"] = "Xiaomi",
        ["hardware"] = "qcom",
        ["cpuType"] = "arm64-v8a",
        ["deviceType"] = "phone",
        ["display"] = "23127PN0CC",
        ["hostname"] = "localhost",
        ["manufacturer"] = "Xiaomi",
        ["productName"] = "23127PN0CC",
        ["model"] = "23127PN0CC",
        ["deviceInfo"] = "23127PN0CC",
        ["sdkVersion"] = "34",
        ["osVersion"] = "14",
        ["devId"] = "unknown",
        ["buildTags"] = "release-keys",
        ["buildType"] = "user",
        ["buildUser"] = "android-build",
        ["buildTime"] = "1700000000000",
        ["screenSize"] = "1080x2400",
        ["networkType"] = "WIFI",
        ["vendor"] = "Xiaomi",
        ["romCapacity"] = "512",
        ["romRemain"] = "256",
        ["ramCapacity"] = "12",
        ["ramRemain"] = "6",
        ["appMemory"] = "512",
        ["accelerometer"] = "true",
        ["magnetometer"] = "true",
        ["gyroscope"] = "true",
        ["isRoot"] = "false",
        ["debugStatus"] = "false",
        ["proxyStatus"] = "false",
        ["emulatorStatus"] = "false",
        ["isTablet"] = "false",
        ["simState"] = "5",
        ["ui_mode"] = "1",
        ["sdCapacity"] = "0",
        ["sdRemain"] = "0",
        ["hasKeyboard"] = "false",
        ["isMockLocation"] = "false",
        ["ringMode"] = "2",
        ["isAirMode"] = "false",
        ["batteryStatus"] = "100",
        ["chargeStatus"] = "3",
        ["deviceName"] = "23127PN0CC",
        ["appInstallTimeDiff"] = "86400000",
        ["appUpdateTimeDiff"] = "86400000",
        ["packageName"] = "com.miHoYo.GenshinImpact",
        ["packageVersion"] = "5.0.0",
    };

    private static void Save(DeviceProfile profile)
    {
        try
        {
            File.WriteAllText(
                DeviceFile,
                JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 缓存失败不影响请求。
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var result) ? result : 0;

    private sealed class DeviceProfile
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("fp")] public string Fp { get; set; } = "";
        [JsonPropertyName("oaid")] public string Oaid { get; set; } = "";
        [JsonPropertyName("seed_id")] public string SeedId { get; set; } = "";
        [JsonPropertyName("seed_time")] public string SeedTime { get; set; } = "";
    }
}
