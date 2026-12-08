using System.Text.Json.Serialization;

namespace ReskyGenshinWidget.Models;

public sealed class WidgetSettings
{
    public string? CookieEncrypted { get; set; }

    public string Uid { get; set; } = string.Empty;

    public string Server { get; set; } = "cn_gf01";

    public string Nickname { get; set; } = string.Empty;

    public int Level { get; set; }

    public int RefreshMinutes { get; set; } = 30;

    public bool AlwaysOnTop { get; set; } = true;

    /// <summary>true：像桌面图标一样贴在壁纸层；false：普通浮动窗口。</summary>
    public bool DesktopMode { get; set; } = true;

    /// <summary>liquid（液态玻璃）或 blur（高斯模糊）。</summary>
    public string BackdropMode { get; set; } = "liquid";

    /// <summary>背景层不透明度，0.1–1.0。</summary>
    public double BackdropOpacity { get; set; } = 0.9;

    /// <summary>玻璃基底颜色，格式 #AARRGGBB；默认半透明深蓝，不是黑色。</summary>
    public string GlassTint { get; set; } = "#B314243A";

    /// <summary>组件从上到下的顺序，值为 WidgetComponents 中的 key。</summary>
    public List<string> ComponentOrder { get; set; } = new(WidgetComponents.All);

    /// <summary>被用户关闭的组件 key。</summary>
    public List<string> HiddenComponents { get; set; } = new();

    /// <summary>true：登录 Windows 时自动启动挂件。</summary>
    public bool StartWithWindows { get; set; } = true;

    public int WindowX { get; set; } = int.MinValue;

    public int WindowY { get; set; } = int.MinValue;

    public string DeviceId { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(CookieEncrypted)
        && !string.IsNullOrWhiteSpace(Uid)
        && !string.IsNullOrWhiteSpace(Server);

    [JsonIgnore]
    public bool IsOverseas => ServerCatalog.IsOverseas(Server);
}
