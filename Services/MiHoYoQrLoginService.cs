using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// 米游社国服扫码登录：创建二维码 → 轮询状态 → stoken 换 ltoken_v2 / cookie_token_v2。
/// 协议参考 BTMuli/TeyvatGuide（MIT）。
/// </summary>
public sealed class MiHoYoQrLoginService : IDisposable
{
    private const string PassportBase = "https://passport-api.mihoyo.com";
    private const string QrSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string ExchangeSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    private const string AppId = "bll8iq97cem8";
    private const string AppVersion = "2.119.0";

    private readonly HttpClient _http;
    private readonly string _deviceId;
    private readonly string _deviceName;
    private readonly string _deviceModel;
    private readonly string _deviceFp;

    public MiHoYoQrLoginService(string deviceId)
    {
        _deviceId = string.IsNullOrWhiteSpace(deviceId)
            ? DeviceIdentity.New()
            : DeviceIdentity.Normalize(deviceId);
        // 创建与轮询必须使用同一设备指纹，否则 passport 会以 -3503 拒绝。
        _deviceName = "Xiaomi 14";
        _deviceModel = "23127PN0CC";
        _deviceFp = DeviceFingerprintService.Fp;

        _http = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            UseCookies = false
        })
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
    }

    public void Dispose() => _http.Dispose();

    public async Task<QrLoginSession> CreateAsync(CancellationToken ct = default)
    {
        const string body = "{}";
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{PassportBase}/account/ma-cn-passport/app/createQRLogin");
        AddQrHeaders(request, body, QrSalt);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        var root = await SendJsonAsync(request, ct);
        EnsureSuccess(root, "创建扫码登录二维码失败");

        var data = root.RootElement.GetProperty("data");
        var url = data.TryGetProperty("url", out var u) ? u.GetString() : null;
        var ticket = data.TryGetProperty("ticket", out var t) ? t.GetString() : null;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(ticket))
        {
            throw new GenshinApiException(-100, "米游社没有返回有效的二维码");
        }

        return new QrLoginSession(url, ticket);
    }

    public async Task<QrLoginPollResult> PollAsync(string ticket, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return QrLoginPollResult.Failed("二维码票据为空，请刷新后重试");
        }

        var body = JsonSerializer.Serialize(new { ticket });
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{PassportBase}/account/ma-cn-passport/app/queryQRLoginStatus");
        AddQrHeaders(request, body, QrSalt);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        var root = await SendJsonAsync(request, ct);
        var retcode = GetInt(root.RootElement, "retcode");
        if (retcode == -106)
        {
            return QrLoginPollResult.Expired();
        }

        EnsureSuccess(root, "查询扫码状态失败");
        if (!root.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Object)
        {
            return QrLoginPollResult.Failed("米游社没有返回扫码状态");
        }

        var status = data.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
        switch (status)
        {
            case "Init":
            case "Created":
                return QrLoginPollResult.Waiting(false);

            case "Scanned":
                return QrLoginPollResult.Waiting(true);

            case "Confirmed":
                break;

            default:
                return QrLoginPollResult.Failed($"未知扫码状态：{status}");
        }

        var stoken = ReadConfirmedToken(data);
        if (string.IsNullOrWhiteSpace(stoken))
        {
            return QrLoginPollResult.Failed("已确认登录，但没有拿到米游社令牌，请重新扫码");
        }

        var aid = ReadLong(data, "user_info", "aid");
        var mid = ReadString(data, "user_info", "mid");
        if (aid <= 0)
        {
            return QrLoginPollResult.Failed("登录信息缺少账号 ID，请重新扫码");
        }

        var ltoken = await ExchangeAsync(stoken, mid, 2, ct);
        var cookieToken = await ExchangeAsync(stoken, mid, 4, ct);

        var cookie = BuildCookie(aid, mid, stoken, ltoken, cookieToken);
        var nickname = ReadString(data, "user_info", "nickname");
        return QrLoginPollResult.Success(cookie, nickname, aid);
    }

    private async Task<string> ExchangeAsync(string stoken, string? mid, int dstTokenType, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>
        {
            ["dst_token_type"] = dstTokenType,
            ["src_token"] = new Dictionary<string, object?>
            {
                ["token"] = stoken,
                ["token_type"] = 1
            },
            ["mid"] = mid ?? ""
        };
        var body = JsonSerializer.Serialize(payload);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{PassportBase}/account/ma-cn-session/app/exchange");
        AddExchangeHeaders(request, body);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        var root = await SendJsonAsync(request, ct);
        EnsureSuccess(root, dstTokenType == 2 ? "换取 ltoken 失败" : "换取 cookie_token 失败");

        if (!root.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("token", out var token) ||
            !token.TryGetProperty("token", out var value) ||
            string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new GenshinApiException(-100, "米游社没有返回登录令牌");
        }

        return value.GetString()!;
    }

    private static string BuildCookie(long aid, string? mid, string stoken, string ltoken, string cookieToken)
    {
        var parts = new List<string>
        {
            $"account_id_v2={aid}",
            $"cookie_token_v2={cookieToken}",
            $"ltoken_v2={ltoken}",
            $"ltuid_v2={aid}"
        };

        if (!string.IsNullOrWhiteSpace(mid))
        {
            parts.Add($"mid={mid}");
        }

        parts.Add($"stoken={stoken}");
        parts.Add($"stuid={aid}");
        return string.Join("; ", parts);
    }

    private void AddQrHeaders(HttpRequestMessage request, string body, string salt)
    {
        AddHeader(request, "User-Agent", $"Mozilla/5.0 miHoYoBBS/{AppVersion} Capture/2.2.0");
        AddHeader(request, "Accept", "*/*");
        AddHeader(request, "Accept-Language", "zh-cn");
        AddHeader(request, "x-rpc-client_type", "3");
        AddHeader(request, "x-rpc-app_version", AppVersion);
        AddHeader(request, "x-rpc-sdk_version", AppVersion);
        AddHeader(request, "x-rpc-account_version", AppVersion);
        AddHeader(request, "x-rpc-app_id", AppId);
        AddHeader(request, "x-rpc-game_biz", "bbs_cn");
        AddHeader(request, "x-rpc-device_id", _deviceId);
        AddHeader(request, "x-rpc-device_fp", _deviceFp);
        AddHeader(request, "x-rpc-device_name", _deviceName);
        AddHeader(request, "x-rpc-device_model", _deviceModel);
        AddHeader(request, "DS", CreateDs(body, salt));
    }

    private void AddExchangeHeaders(HttpRequestMessage request, string body)
    {
        AddHeader(request, "User-Agent", $"Mozilla/5.0 miHoYoBBS/{AppVersion} Capture/2.2.0");
        AddHeader(request, "Accept", "*/*");
        AddHeader(request, "Accept-Language", "zh-cn");
        AddHeader(request, "x-rpc-client_type", "2");
        AddHeader(request, "x-rpc-app_version", AppVersion);
        AddHeader(request, "x-rpc-sdk_version", "2.44.0");
        AddHeader(request, "x-rpc-account_version", "2.44.0");
        AddHeader(request, "x-rpc-app_id", AppId);
        AddHeader(request, "x-rpc-game_biz", "bbs_cn");
        AddHeader(request, "x-rpc-lifecycle_id", Guid.NewGuid().ToString());
        AddHeader(request, "x-rpc-sys_version", "12");
        AddHeader(request, "x-rpc-device_id", _deviceId);
        AddHeader(request, "x-rpc-device_fp", _deviceFp);
        AddHeader(request, "x-rpc-device_name", _deviceName);
        AddHeader(request, "x-rpc-device_model", _deviceModel);
        AddHeader(request, "DS", CreateDs(body, ExchangeSalt));
    }

    private static void AddHeader(HttpRequestMessage request, string name, string value)
        => request.Headers.TryAddWithoutValidation(name, value);

    private static string CreateDs(string body, string salt)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var r = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var raw = $"salt={salt}&t={t}&r={r}&b={body}&q=";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(raw));
        return $"{t},{r},{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private async Task<JsonDocument> SendJsonAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var text = await response.Content.ReadAsStringAsync(ct);

            if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith('<'))
            {
                throw new GenshinApiException(
                    (int)response.StatusCode,
                    response.StatusCode == HttpStatusCode.TooManyRequests
                        ? "米游社请求过于频繁，请稍后再试"
                        : "米游社返回了网页而不是数据，可能触发了风控，请稍后再试");
            }

            if (!response.IsSuccessStatusCode && !text.TrimStart().StartsWith('{'))
            {
                throw new GenshinApiException((int)response.StatusCode, $"米游社请求失败：HTTP {(int)response.StatusCode}");
            }

            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                throw new GenshinApiException(-100, "无法解析米游社返回的数据");
            }
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GenshinApiException(-100, "连接米游社超时，请检查网络");
        }
        catch (HttpRequestException ex)
        {
            throw new GenshinApiException(-100, $"网络连接失败：{ex.Message}");
        }
    }

    private static void EnsureSuccess(JsonDocument root, string fallback)
    {
        var retcode = GetInt(root.RootElement, "retcode");
        if (retcode == 0)
        {
            return;
        }

        var message = root.RootElement.TryGetProperty("message", out var m) ? m.GetString() : null;
        var friendly = retcode switch
        {
            -3503 => "当前网络或设备环境被米游社风控，请稍后重试",
            -106 => "二维码已过期",
            -100 => "Cookie 或登录状态失效",
            10001 => "请先登录米游社",
            _ => string.IsNullOrWhiteSpace(message) ? fallback : message
        };
        throw new GenshinApiException(retcode, $"{fallback}：{friendly}（{retcode}）");
    }

    private static int GetInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var number) => number,
            _ => 0
        };
    }

    private static long ReadLong(JsonElement data, string parent, string name)
    {
        if (!data.TryGetProperty(parent, out var obj) || obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(name, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var number) => number,
            _ => 0
        };
    }

    private static string? ReadString(JsonElement data, string parent, string name)
    {
        if (!data.TryGetProperty(parent, out var obj) || obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static string? ReadConfirmedToken(JsonElement data)
    {
        if (!data.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in tokens.EnumerateArray())
        {
            if (item.TryGetProperty("token", out var token) &&
                !string.IsNullOrWhiteSpace(token.GetString()))
            {
                return token.GetString();
            }
        }

        return null;
    }
}

public sealed record QrLoginSession(string Url, string Ticket);

public enum QrLoginState
{
    Waiting,
    Scanned,
    Success,
    Expired,
    Failed
}

public sealed record QrLoginPollResult(
    QrLoginState State,
    bool Scanned,
    string? Cookie,
    string? Nickname,
    long Aid,
    string Message)
{
    public static QrLoginPollResult Waiting(bool scanned)
        => new(QrLoginState.Waiting, scanned, null, null, 0, scanned ? "已扫码，请在手机上确认登录" : "等待扫码…");

    public static QrLoginPollResult Expired()
        => new(QrLoginState.Expired, false, null, null, 0, "二维码已过期，正在刷新…");

    public static QrLoginPollResult Failed(string message)
        => new(QrLoginState.Failed, false, null, null, 0, message);

    public static QrLoginPollResult Success(string cookie, string? nickname, long aid)
        => new(QrLoginState.Success, false, cookie, nickname, aid, "登录成功，正在读取游戏角色…");
}

