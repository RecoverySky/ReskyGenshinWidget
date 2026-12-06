using System;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// x-rpc-device_id 的本地标识。
/// 米游社客户端会把它持久化为带连字符的小写 UUID；服务端只要求稳定，
/// 不校验它是否真的由 Android ID 派生，因此 Windows 端使用随机 UUID v4。
/// </summary>
public static class DeviceIdentity
{
    public static string New() => Guid.NewGuid().ToString("D");

    /// <summary>
    /// 统一为 8-4-4-4-12 小写格式。兼容旧版 32 位无连字符数据，
    /// 同一个 UUID 只改变显示格式，不会生成新的设备号。
    /// </summary>
    public static string Normalize(string? value)
    {
        return Guid.TryParse(value, out var id) ? id.ToString("D") : New();
    }

    public static bool Same(string? left, string? right)
    {
        return Guid.TryParse(left, out var a)
            && Guid.TryParse(right, out var b)
            && a == b;
    }
}
