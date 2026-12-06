namespace ReskyGenshinWidget.Models;

/// <summary>挂件里可独立开关、排序的显示组件。</summary>
public static class WidgetComponents
{
    public const string Resin = "resin";
    public const string Commissions = "commissions";
    public const string Weekly = "weekly";
    public const string Expeditions = "expeditions";
    public const string HomeCoin = "home";
    public const string Transformer = "transformer";

    public static readonly string[] All =
    {
        Resin, Commissions, Weekly, Expeditions, HomeCoin, Transformer,
    };

    public static string DisplayName(string key) => key switch
    {
        Resin => "原粹树脂",
        Commissions => "每日委托",
        Weekly => "周本减免",
        Expeditions => "探索派遣",
        HomeCoin => "洞天宝钱",
        Transformer => "参量质变仪",
        _ => key,
    };

    public static string Icon(string key) => key switch
    {
        Resin => "\uE945",
        Commissions => "\uE8F1",
        Weekly => "\uE8D4",
        Expeditions => "\uE707",
        HomeCoin => "\uE80F",
        Transformer => "\uE945",
        _ => "\uE946",
    };
}
