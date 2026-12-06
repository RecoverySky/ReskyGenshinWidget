using System.Text.Json.Serialization;

namespace ReskyGenshinWidget.Models;

/// <summary>角色列表接口返回的角色信息。</summary>
public sealed class GameRole
{
    public string Uid { get; set; } = string.Empty;

    public string Nickname { get; set; } = string.Empty;

    public int Level { get; set; }

    public string Region { get; set; } = string.Empty;

    public string GameBiz { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsGenshin =>
        !string.IsNullOrWhiteSpace(GameBiz)
            ? GameBiz.StartsWith("hk4e", StringComparison.OrdinalIgnoreCase)
            : Region.StartsWith("cn_", StringComparison.OrdinalIgnoreCase)
              || Region.StartsWith("os_", StringComparison.OrdinalIgnoreCase);
}
