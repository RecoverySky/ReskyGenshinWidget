using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReskyGenshinWidget.Models;

namespace ReskyGenshinWidget.Services;

public sealed class GenshinApiException : Exception
{
    public GenshinApiException(int retcode, string message) : base(message)
    {
        Retcode = retcode;
    }

    public int Retcode { get; }
}

/// <summary>
/// 米游社国服 / HoyoLab 国际服便笺客户端。
/// 只做 HTTP 与签名，不保存 Cookie；Cookie 由 SettingsStore 用 DPAPI 保管。
/// </summary>
/// <summary>国服 Geetest v3 初始挑战。gt/challenge 交给验证页，由用户完成拼图。</summary>
public sealed record GeetestChallenge(string Gt, string Challenge, string? Cookie = null);

/// <summary>Geetest 验证通过后的三项结果。</summary>
public sealed record GeetestResult(string Challenge, string Validate, string Seccode);

/// <summary>verifyVerification 的返回：服务端挑战令牌（可能为空）与刷新后的 Cookie。</summary>
public sealed record GeetestVerification(string? Challenge, string Cookie);

public sealed class GenshinApiClient : IDisposable
{
    private const string CnDailyNoteUrl = "https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/dailyNote";
    private const string CnVerificationUrl = "https://api-takumi-record.mihoyo.com/game_record/app/card/wapi/createVerification";
    private const string CnVerifyVerificationUrl = "https://api-takumi-record.mihoyo.com/game_record/app/card/wapi/verifyVerification";
    private const string BbsCreateVerificationUrl = "https://bbs-api.miyoushe.com/misc/api/createVerification";
    private const string BbsVerifyVerificationUrl = "https://bbs-api.miyoushe.com/misc/api/verifyVerification";
    private const string BbsSalt = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    private const string BbsAppVersion = "2.81.1";
    private const string BbsUserAgent =
        "Mozilla/5.0 (Linux; Android 13; 23127PN0CC) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/126.0.6478.133 Mobile Safari/537.36 miHoYoBBS/2.81.1";
    private const string CnRolesUrl = "https://api-takumi.mihoyo.com/binding/api/getUserGameRolesByCookie?game_biz=hk4e_cn";
    private const string CnStokenRolesUrl = "https://api-takumi.miyoushe.com/binding/api/getUserGameRolesByStoken";
    private const string OsDailyNoteUrl = "https://sg-public-api.hoyolab.com/event/game_record/genshin/api/dailyNote";
    private const string OsDailyNoteLegacyUrl = "https://bbs-api-os.hoyolab.com/game_record/genshin/api/dailyNote";
    private const string OsRolesUrl = "https://api-account-os.hoyolab.com/account/binding/api/getUserGameRolesByCookieToken";
    private const string OsRolesLegacyUrl = "https://bbs-api-os.hoyolab.com/account/binding/api/getUserGameRolesByCookie?game_biz=hk4e_global";

    // 国服便笺/角色列表使用米游社 App 2.119.0 的 X4 salt；网页端 salt 仅作便笺兜底。
    private const string CnDailyNoteSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string CnWebSalt = "DlOUwIupfU6YespEUWDJmXtutuXV6owG";
    private const string CnK2Salt = "24cf11fb14a84f0683e7cadf7c788ba2";
    private const string OsSalt = "6s25p5ox5y14umn1p61aqyyvbvvl3lrt";

    private const string CnAppVersion = "2.119.0";
    private const string OsAppVersion = "1.5.0";
    private const string CnUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 miHoYoBBS/2.119.0";
    private const string OsUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 miHoYoBBSOversea/1.5.0";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly HttpClient _http;

    public GenshinApiClient()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        };

        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
    }

    public async Task<DailyNote> GetDailyNoteAsync(
        string cookie,
        string uid,
        string server,
        string deviceId,
        CancellationToken cancellationToken = default,
        GeetestResult? verification = null)
    {
        cookie = NormalizeCookie(cookie);
        if (!LooksLikeCookie(cookie))
        {
            throw new GenshinApiException(-100, "Cookie 中缺少 ltuid 或 ltoken，请重新复制完整 Cookie");
        }

        uid = ServerCatalog.NormalizeUid(uid);
        if (!ServerCatalog.IsValidUid(uid))
        {
            throw new GenshinApiException(-1, "UID 格式不正确，原神 UID 通常为 8-10 位数字");
        }

        if (string.IsNullOrWhiteSpace(server))
        {
            server = ServerCatalog.FromUid(uid) ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(server))
        {
            throw new GenshinApiException(-1, "无法从 UID 推断区服，请手动选择区服");
        }

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            deviceId = DeviceIdentity.New();
        }
        else
        {
            deviceId = DeviceIdentity.Normalize(deviceId);
        }

        // DS2 要求 query 按键名字母序排列；URL 与签名使用同一顺序，避免服务端重排后校验失败。
        var query = $"role_id={Uri.EscapeDataString(uid)}&server={Uri.EscapeDataString(server)}";

        return ServerCatalog.IsOverseas(server)
            ? await GetOverseasNoteAsync(cookie, query, deviceId, cancellationToken).ConfigureAwait(false)
            : await GetChinaNoteAsync(cookie, query, deviceId, cancellationToken, verification).ConfigureAwait(false);
    }

    private static string BuildStokenCookie(string cookie)
    {
        var stuid = GetCookieValue(cookie, "stuid");
        if (string.IsNullOrWhiteSpace(stuid))
        {
            stuid = GetCookieValue(cookie, "ltuid_v2");
        }
        var stoken = GetCookieValue(cookie, "stoken");
        var mid = GetCookieValue(cookie, "mid");
        if (string.IsNullOrWhiteSpace(mid))
        {
            mid = GetCookieValue(cookie, "ltmid_v2");
        }
        if (string.IsNullOrWhiteSpace(stuid) || string.IsNullOrWhiteSpace(stoken) || string.IsNullOrWhiteSpace(mid))
        {
            throw new GenshinApiException(-100, "安全验证缺少 stoken 凭据，请重新扫码登录");
        }
        return $"stuid={stuid}; stoken={stoken}; mid={mid}";
    }

    /// <summary>
    /// 国服游戏记录触发 5003 风控时，先取 Geetest v3 挑战；验证结果由 WebView2 页面回传。
    /// </summary>
    public async Task<GeetestChallenge> CreateVerificationAsync(
        string cookie,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        cookie = NormalizeCookie(cookie);
        if (!LooksLikeCookie(cookie))
        {
            throw new GenshinApiException(-100, "Cookie 中缺少 ltuid 或 ltoken，请重新登录");
        }

        var stokenCookie = BuildStokenCookie(cookie);
        const string query = "is_high=true";
        var ds = CreateDs(BbsSalt, overseas: false, query);
        var url = $"{BbsCreateVerificationUrl}?{query}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Cookie", stokenCookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("User-Agent", BbsUserAgent);
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", BbsAppVersion);
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        request.Headers.TryAddWithoutValidation("x-rpc-language", "zh-cn");
        request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        request.Headers.TryAddWithoutValidation("x-rpc-device_name", "ReskyGenshinWidget");
        request.Headers.TryAddWithoutValidation("x-rpc-device_fp", DeviceFingerprintService.Fp);
        request.Headers.TryAddWithoutValidation("x-rpc-device_model", "ReskyGenshinWidget");
        request.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        request.Headers.TryAddWithoutValidation("x-rpc-app_id", "bll8iq97cem8");
        request.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "com.mihoyo.hyperion");
        request.Headers.TryAddWithoutValidation("Referer", "https://app.mihoyo.com");
        request.Headers.TryAddWithoutValidation("Origin", "https://app.mihoyo.com");
        request.Headers.TryAddWithoutValidation("DS", ds);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        var refreshedCookie = MergeSetCookie(cookie, response);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(body) || body.TrimStart().StartsWith('<'))
        {
            throw new GenshinApiException((int)response.StatusCode, "获取安全验证失败，请稍后重试");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var retcode = GetInt(root, "retcode");
        if (retcode != 0)
        {
            throw new GenshinApiException(retcode, GetString(root, "message"));
        }

        if (!root.TryGetProperty("data", out var data))
        {
            throw new GenshinApiException(-1, "安全验证没有返回挑战数据");
        }

        var gt = GetString(data, "gt");
        var challenge = GetString(data, "challenge");
        if (string.IsNullOrWhiteSpace(gt) || string.IsNullOrWhiteSpace(challenge))
        {
            throw new GenshinApiException(-1, "安全验证挑战数据不完整");
        }

        return new GeetestChallenge(gt, challenge, refreshedCookie);
    }

    /// <summary>
    /// 把 Geetest 结果提交给记录接口，换取验证通过状态。米游社的 record API 需要先走
    /// verifyVerification，再请求 dailyNote，单纯把 geetest 三个头带给 dailyNote 不会生效。
    /// </summary>
    public async Task<GeetestVerification> VerifyVerificationAsync(
        GeetestChallenge challenge,
        GeetestResult result,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        var cookie = NormalizeCookie(challenge.Cookie ?? string.Empty);
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new GenshinApiException(-100, "安全验证缺少登录凭据，请重新登录");
        }
        var stokenCookie = BuildStokenCookie(cookie);

        var seccode = result.Seccode.Contains('|', StringComparison.Ordinal)
            ? result.Seccode
            : result.Seccode + "|jordan";
        // 与 genshin.py / GenshinUID 的 verifyVerification 请求保持一致：
        // Python json.dumps 默认会在分隔符后带空格，DS 必须按实际发送的字节签名。
        // DS2 要求 JSON 键按字母序：challenge → seccode → validate。
        var payload = $"{{\"geetest_challenge\": \"{result.Challenge}\", \"geetest_seccode\": \"{seccode}\", \"geetest_validate\": \"{result.Validate}\"}}";
        var ds = CreateDs(BbsSalt, overseas: false, query: null, body: payload);

        using var request = new HttpRequestMessage(HttpMethod.Post, BbsVerifyVerificationUrl)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Cookie", stokenCookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("User-Agent", BbsUserAgent);
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", BbsAppVersion);
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        request.Headers.TryAddWithoutValidation("x-rpc-device_name", "ReskyGenshinWidget");
        request.Headers.TryAddWithoutValidation("x-rpc-device_fp", DeviceFingerprintService.Fp);
        request.Headers.TryAddWithoutValidation("x-rpc-device_model", "ReskyGenshinWidget");
        request.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        request.Headers.TryAddWithoutValidation("x-rpc-app_id", "bll8iq97cem8");
        request.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "com.mihoyo.hyperion");
        request.Headers.TryAddWithoutValidation("Referer", "https://app.mihoyo.com");
        request.Headers.TryAddWithoutValidation("Origin", "https://app.mihoyo.com");
        request.Headers.TryAddWithoutValidation("DS", ds);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        var refreshedCookie = MergeSetCookie(cookie, response);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(body) || body.TrimStart().StartsWith('<'))
        {
            throw new GenshinApiException((int)response.StatusCode, "提交安全验证失败，请稍后重试");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var retcode = GetInt(root, "retcode");
        if (retcode != 0)
        {
            throw new GenshinApiException(retcode, GetString(root, "message"));
        }

        string? verifiedChallenge = null;
        if (root.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("challenge", out var challengeElement))
        {
            verifiedChallenge = challengeElement.GetString();
        }

        return new GeetestVerification(verifiedChallenge, refreshedCookie);
    }

    /// <summary>依次尝试国服、国际服角色列表，返回绑定到该 Cookie 的原神角色。</summary>
    public async Task<IReadOnlyList<GameRole>> DetectRolesAsync(
        string cookie,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        cookie = NormalizeCookie(cookie);
        if (!LooksLikeCookie(cookie))
        {
            throw new GenshinApiException(-100, "Cookie 中缺少 ltuid 或 ltoken，请重新复制完整 Cookie");
        }

        var errors = new List<Exception>();

        try
        {
            var cnRoles = await GetRolesAsync(cookie, overseas: false, deviceId, cancellationToken).ConfigureAwait(false);
            if (cnRoles.Count > 0)
            {
                return cnRoles;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add(ex);
        }

        try
        {
            var osRoles = await GetRolesAsync(cookie, overseas: true, deviceId, cancellationToken).ConfigureAwait(false);
            if (osRoles.Count > 0)
            {
                return osRoles;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add(ex);
        }

        if (errors.Count > 0)
        {
            var authError = errors.OfType<GenshinApiException>()
                .FirstOrDefault(e => e.Retcode is -100 or 10001 or 10101 or -101);
            if (authError is not null)
            {
                throw authError;
            }

            throw new GenshinApiException(-1, "角色识别失败：" + errors[^1].Message);
        }

        return Array.Empty<GameRole>();
    }

    private async Task<DailyNote> GetChinaNoteAsync(
        string cookie,
        string query,
        string deviceId,
        CancellationToken cancellationToken,
        GeetestResult? verification)
    {
        var url = $"{CnDailyNoteUrl}?{query}";
        GenshinApiException? lastError = null;

        // App 2.119 签名把 query 纳入 X4 salt；另外保留旧签名/网页端签名作兜底。
        var attempts = new[]
        {
            new { Salt = CnDailyNoteSalt, IncludeQuery = true },
            new { Salt = CnDailyNoteSalt, IncludeQuery = false },
            new { Salt = CnWebSalt, IncludeQuery = true },
        };

        foreach (var attempt in attempts)
        {
            var ds = CreateDs(attempt.Salt, overseas: false, query: attempt.IncludeQuery ? query : null);
            try
            {
                var response = await SendAsync<DailyNoteResponse>(
                        url, cookie, overseas: false, ds, deviceId, cancellationToken, verification)
                    .ConfigureAwait(false);
                if (response.Retcode == 0 && response.Data is not null)
                {
                    return response.Data;
                }

                lastError = new GenshinApiException(response.Retcode, response.Message);
                if (response.Retcode != -1)
                {
                    break;
                }
            }
            catch (GenshinApiException ex) when (ex.Retcode == -1)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new GenshinApiException(-1, "米游社没有返回便笺数据");
    }

    private async Task<DailyNote> GetOverseasNoteAsync(
        string cookie,
        string query,
        string deviceId,
        CancellationToken cancellationToken)
    {
        var endpoints = new[] { OsDailyNoteUrl, OsDailyNoteLegacyUrl };
        GenshinApiException? lastError = null;

        foreach (var endpoint in endpoints)
        {
            var ds = CreateDs(OsSalt, overseas: true);
            try
            {
                var response = await SendAsync<DailyNoteResponse>(
                        $"{endpoint}?{query}", cookie, overseas: true, ds, deviceId, cancellationToken)
                    .ConfigureAwait(false);
                if (response.Retcode == 0 && response.Data is not null)
                {
                    return response.Data;
                }

                lastError = new GenshinApiException(response.Retcode, response.Message);
                if (response.Retcode is 10001 or -100)
                {
                    break;
                }
            }
            catch (GenshinApiException ex) when (ex.Retcode is 10001 or -100)
            {
                throw;
            }
            catch (GenshinApiException ex)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new GenshinApiException(-1, "HoyoLab 没有返回便笺数据");
    }

    private async Task<IReadOnlyList<GameRole>> GetRolesAsync(
        string cookie,
        bool overseas,
        string deviceId,
        CancellationToken cancellationToken)
    {
        if (!overseas)
        {
            // 扫码登录后优先用 stoken 查询（与 TeyvatGuide 一致）；
            // 普通 Cookie 再用 cookie_token 的旧接口兜底。
            var stokenRoles = await TryGetStokenRolesAsync(cookie, deviceId, cancellationToken)
                .ConfigureAwait(false);
            if (stokenRoles.Count > 0)
            {
                return stokenRoles;
            }

            var ds = CreateDs(CnDailyNoteSalt, overseas: false);
            var json = await SendRawAsync(CnRolesUrl, cookie, overseas: false, ds, deviceId, cancellationToken)
                .ConfigureAwait(false);
            return ParseRoles(json);
        }

        GenshinApiException? lastError = null;
        foreach (var url in new[] { OsRolesUrl, OsRolesLegacyUrl })
        {
            try
            {
                var json = await SendRawAsync(url, cookie, overseas: true, ds: null, deviceId, cancellationToken)
                    .ConfigureAwait(false);
                return ParseRoles(json);
            }
            catch (GenshinApiException ex)
            {
                lastError = ex;
                if (ex.Retcode is 10001 or -100)
                {
                    break;
                }
            }
        }

        throw lastError ?? new GenshinApiException(-1, "没有获取到角色列表");
    }

    private async Task<T> SendAsync<T>(
        string url,
        string cookie,
        bool overseas,
        string? ds,
        string deviceId,
        CancellationToken cancellationToken,
        GeetestResult? verification = null)
    {
        var json = await SendRawAsync(url, cookie, overseas, ds, deviceId, cancellationToken, verification).ConfigureAwait(false);
        try
        {
            var result = JsonSerializer.Deserialize<T>(json, JsonOptions);
            if (result is null)
            {
                throw new GenshinApiException(-1, "米游社返回了空数据");
            }

            return result;
        }
        catch (JsonException)
        {
            throw new GenshinApiException(-1, "米游社返回格式异常，请稍后重试");
        }
    }

    private async Task<string> SendRawAsync(
        string url,
        string cookie,
        bool overseas,
        string? ds,
        string deviceId,
        CancellationToken cancellationToken,
        GeetestResult? verification = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddHeaders(request, cookie, overseas, ds, deviceId, verification);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new GenshinApiException(429, "请求过于频繁，请稍后再试");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable)
            {
                throw new GenshinApiException((int)response.StatusCode, "米游社暂时拒绝了请求，可能触发了风控，请稍后再试");
            }

            throw new GenshinApiException((int)response.StatusCode, $"米游社请求失败（HTTP {(int)response.StatusCode}）");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new GenshinApiException(-1, "米游社返回了空响应");
        }

        // 有些风控页会以 200 + HTML 返回。
        if (body.TrimStart().StartsWith('<'))
        {
            throw new GenshinApiException(-1, "米游社返回了网页而不是数据，可能触发了风控，请稍后再试");
        }

        return body;
    }

    private static void AddHeaders(
        HttpRequestMessage request,
        string cookie,
        bool overseas,
        string? ds,
        string deviceId,
        GeetestResult? verification = null)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate");
        request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en-US;q=0.8,en;q=0.7");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-site");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
        request.Headers.TryAddWithoutValidation("User-Agent", overseas ? OsUserAgent : CnUserAgent);
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", overseas ? OsAppVersion : CnAppVersion);
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "5");
        request.Headers.TryAddWithoutValidation("x-rpc-language", "zh-cn");
        request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        request.Headers.TryAddWithoutValidation("x-rpc-device_name", "ReskyGenshinWidget");
        request.Headers.TryAddWithoutValidation("X-Requested-With", overseas ? "com.mihoyo.hoyolab" : "com.mihoyo.hyperion");

        if (overseas)
        {
            request.Headers.TryAddWithoutValidation("Origin", "https://www.hoyolab.com");
            request.Headers.TryAddWithoutValidation("Referer", "https://www.hoyolab.com/");
            request.Headers.TryAddWithoutValidation("x-rpc-app_id", "bll8iq97cem8");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("Origin", "https://webstatic.mihoyo.com");
            request.Headers.TryAddWithoutValidation("Referer", "https://webstatic.mihoyo.com/");
            request.Headers.TryAddWithoutValidation("x-rpc-app_id", "bll8iq97cem8");
            request.Headers.TryAddWithoutValidation("x-rpc-device_fp", DeviceFingerprintService.Fp);
            request.Headers.TryAddWithoutValidation("x-rpc-device_model", "ReskyGenshinWidget");
            request.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
            request.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
            request.Headers.TryAddWithoutValidation("x-rpc-signgame", "hk4e");
            request.Headers.TryAddWithoutValidation("x-rpc-verify_key", "bll8iq97cem8");
            request.Headers.TryAddWithoutValidation("x-rpc-page", "v7.2.2-gr-cn_#/ys/daily");
        }

        if (!string.IsNullOrWhiteSpace(ds))
        {
            request.Headers.TryAddWithoutValidation("DS", ds);
        }

        if (verification is not null)
        {
            request.Headers.TryAddWithoutValidation("x-rpc-challenge", verification.Challenge);
            if (!string.IsNullOrWhiteSpace(verification.Validate))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-validate", verification.Validate);
            }
            if (!string.IsNullOrWhiteSpace(verification.Seccode))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-seccode", verification.Seccode);
            }
            if (!overseas)
            {
                request.Headers.Remove("x-rpc-app_version");
                request.Headers.TryAddWithoutValidation("x-rpc-app_version", CnAppVersion);
                request.Headers.TryAddWithoutValidation("x-rpc-challenge_game", "2");
                request.Headers.TryAddWithoutValidation("x-rpc-page", "v4.1.5-ys_#ys");
                request.Headers.TryAddWithoutValidation("x-rpc-tool-verison", "v4.1.5-ys");
                request.Headers.TryAddWithoutValidation("x-rpc-signgame", "hk4e");
                request.Headers.TryAddWithoutValidation("x-rpc-device_model", "ReskyGenshinWidget");
                request.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
                request.Headers.TryAddWithoutValidation("x-rpc-platform", "android");
            }
        }
    }

    /// <summary>扫码登录后的 stoken 角色查询；K2 是仅签名（不含 b/q）的 App 接口。</summary>
    private async Task<IReadOnlyList<GameRole>> TryGetStokenRolesAsync(
        string cookie,
        string deviceId,
        CancellationToken cancellationToken)
    {
        var stuid = GetCookieValue(cookie, "stuid") ?? GetCookieValue(cookie, "ltuid_v2");
        var stoken = GetCookieValue(cookie, "stoken");
        var mid = GetCookieValue(cookie, "mid") ?? GetCookieValue(cookie, "ltmid_v2");
        if (string.IsNullOrWhiteSpace(stuid) ||
            string.IsNullOrWhiteSpace(stoken) ||
            string.IsNullOrWhiteSpace(mid))
        {
            return Array.Empty<GameRole>();
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, CnStokenRolesUrl);
            request.Headers.TryAddWithoutValidation("Cookie", $"stuid={stuid}; stoken={stoken}; mid={mid}");
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("User-Agent", CnUserAgent);
            request.Headers.TryAddWithoutValidation("x-rpc-app_version", CnAppVersion);
            request.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
            request.Headers.TryAddWithoutValidation("x-rpc-language", "zh-cn");
            request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
            request.Headers.TryAddWithoutValidation("x-requested-with", "com.mihoyo.hyperion");
            request.Headers.TryAddWithoutValidation("Referer", "https://webstatic.mihoyo.com");
            request.Headers.TryAddWithoutValidation("DS", CreateSignDs(CnK2Salt));

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<GameRole>();
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            return GetInt(document.RootElement, "retcode") == 0
                ? ParseRoles(json)
                : Array.Empty<GameRole>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Array.Empty<GameRole>();
        }
    }

    private static string? GetCookieValue(string cookie, string key)
    {
        foreach (var part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index > 0 && part[..index].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return part[(index + 1)..].Trim();
            }
        }

        return null;
    }

    private static string CreateSignDs(string salt)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var r = RandomAlphaNumeric(6);
        var raw = $"salt={salt}&t={t}&r={r}";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(raw));
        return $"{t},{r},{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static string CreateDs(string salt, bool overseas, string? query = null, string? body = null)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        // DS2：r 必须在 100001..200000；query 必须按键名字母序排列。
        var r = overseas ? RandomAlphaNumeric(6) : RandomNumberGenerator.GetInt32(100001, 200001).ToString();
        if (!string.IsNullOrWhiteSpace(query))
        {
            query = string.Join("&", query.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .OrderBy(part => part, StringComparer.Ordinal));
        }

        var raw = $"salt={salt}&t={t}&r={r}";
        if (body is not null)
        {
            // 有请求体时，米游社固定要求 &b=...&q=...（q 为空也要保留等号）。
            raw += $"&b={body}&q={query ?? string.Empty}";
        }
        else if (!string.IsNullOrWhiteSpace(query))
        {
            raw += $"&q={query}";
        }

        var hash = MD5.HashData(Encoding.UTF8.GetBytes(raw));
        return $"{t},{r},{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static string RandomAlphaNumeric(int length)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        var buffer = new char[length];
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }

        return new string(buffer);
    }

    private static IReadOnlyList<GameRole> ParseRoles(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var retcode = root.TryGetProperty("retcode", out var rc) && rc.TryGetInt32(out var code) ? code : -1;
        var message = root.TryGetProperty("message", out var msg) ? msg.GetString() ?? string.Empty : string.Empty;
        if (retcode != 0)
        {
            throw new GenshinApiException(retcode, message);
        }

        if (!root.TryGetProperty("data", out var data))
        {
            return Array.Empty<GameRole>();
        }

        var roles = new List<GameRole>();
        ExtractRoles(data, roles);

        return roles
            .Where(r => !string.IsNullOrWhiteSpace(r.Uid))
            .Where(r => r.IsGenshin)
            .GroupBy(r => r.Uid, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(r => r.Uid, StringComparer.Ordinal)
            .ToArray();
    }

    private static void ExtractRoles(JsonElement element, List<GameRole> roles)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    ExtractRoles(child, roles);
                }

                break;

            case JsonValueKind.Object:
                if (element.TryGetProperty("list", out var nested) && nested.ValueKind == JsonValueKind.Array)
                {
                    ExtractRoles(nested, roles);
                    return;
                }

                if (element.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.Object)
                {
                    ExtractRoles(role, roles);
                    return;
                }

                // Cookie 接口返回 uid，stoken 接口返回 game_uid，两者都要兼容。
                var uid = GetString(element, "uid");
                if (string.IsNullOrWhiteSpace(uid))
                {
                    uid = GetString(element, "game_uid");
                }

                if (!string.IsNullOrWhiteSpace(uid))
                {
                    roles.Add(new GameRole
                    {
                        Uid = uid,
                        Nickname = GetString(element, "nickname"),
                        Level = GetInt(element, "level"),
                        Region = GetString(element, "region") is { Length: > 0 } region
                            ? region
                            : GetString(element, "server"),
                        GameBiz = GetString(element, "game_biz"),
                    });
                }

                break;
        }
    }

    private static string GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            _ => string.Empty,
        };
    }

    private static int GetInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return int.TryParse(value.ToString(), out var parsed) ? parsed : 0;
    }

    /// <summary>把响应 Set-Cookie 中轮换的登录凭证合并回 Cookie。</summary>
    private static string MergeSetCookie(string cookie, HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return cookie;
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index > 0)
            {
                values[part[..index].Trim()] = part[(index + 1)..].Trim();
            }
        }

        foreach (var setCookie in setCookies)
        {
            var first = setCookie.Split(';', 2)[0];
            var index = first.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }

            var key = first[..index].Trim();
            var value = first[(index + 1)..].Trim();
            if (key.Equals("ltoken_v2", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("ltuid_v2", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("ltmid_v2", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("cookie_token_v2", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("account_id_v2", StringComparison.OrdinalIgnoreCase))
            {
                values[key] = value;
            }
        }

        return string.Join("; ", values.Select(pair => $"{pair.Key}={pair.Value}"));
    }

    /// <summary>整理 Cookie：去掉 "Cookie:" 前缀、换行，并补齐 v1/v2 别名。</summary>
    public static string NormalizeCookie(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        raw = raw.Trim();
        if (raw.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[7..].Trim();
        }

        raw = raw.Replace("\r", ";").Replace("\n", ";");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }

            var key = part[..index].Trim();
            var value = part[(index + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0)
            {
                continue;
            }

            values[key] = value;
        }

        AddAlias(values, "ltuid_v2", "ltuid", "account_id");
        AddAlias(values, "ltuid", "ltuid_v2");
        AddAlias(values, "account_id", "ltuid", "ltuid_v2");
        AddAlias(values, "ltoken_v2", "ltoken");
        AddAlias(values, "ltoken", "ltoken_v2");
        AddAlias(values, "cookie_token_v2", "cookie_token");
        AddAlias(values, "cookie_token", "cookie_token_v2");
        AddAlias(values, "ltmid_v2", "mid", "account_mid_v2");
        AddAlias(values, "mid", "ltmid_v2", "account_mid_v2");
        AddAlias(values, "account_mid_v2", "ltmid_v2", "mid");

        return string.Join("; ", values.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    public static bool LooksLikeCookie(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return false;
        }

        var keys = cookie.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)[0].Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var hasUser = keys.Contains("ltuid")
            || keys.Contains("ltuid_v2")
            || keys.Contains("account_id")
            || keys.Contains("account_id_v2");
        var hasToken = keys.Contains("ltoken")
            || keys.Contains("ltoken_v2")
            || keys.Contains("cookie_token")
            || keys.Contains("cookie_token_v2");

        return hasUser && hasToken;
    }

    private static void AddAlias(Dictionary<string, string> values, string source, params string[] targets)
    {
        if (!values.TryGetValue(source, out var value))
        {
            return;
        }

        foreach (var target in targets)
        {
            values.TryAdd(target, value);
        }
    }

    public void Dispose() => _http.Dispose();
}


