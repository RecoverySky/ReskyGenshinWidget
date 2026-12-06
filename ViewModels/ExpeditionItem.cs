using System.IO;
using ReskyGenshinWidget.Models;
using ReskyGenshinWidget.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace ReskyGenshinWidget.ViewModels;

/// <summary>一条探索派遣。接口不返回角色名，因此从头像文件名推断常用角色名。</summary>
public sealed class ExpeditionItem : ObservableObject
{
    public const int TotalExpeditionSeconds = 20 * 60 * 60;

    private static readonly Brush CompletedBrush = new SolidColorBrush(Color.FromArgb(255, 123, 224, 163));
    private static readonly Brush OngoingBrush = new SolidColorBrush(Color.FromArgb(255, 159, 216, 255));
    private static readonly Brush[] AvatarBrushes =
    {
        new SolidColorBrush(Color.FromArgb(255, 58, 92, 126)),
        new SolidColorBrush(Color.FromArgb(255, 106, 76, 120)),
        new SolidColorBrush(Color.FromArgb(255, 52, 108, 102)),
        new SolidColorBrush(Color.FromArgb(255, 120, 92, 58)),
        new SolidColorBrush(Color.FromArgb(255, 78, 82, 128)),
    };

    private static readonly Dictionary<string, string> CharacterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Keqing"] = "刻晴",
        ["Bennett"] = "班尼特",
        ["Fischl"] = "菲谢尔",
        ["Xiangling"] = "香菱",
        ["Noelle"] = "诺艾尔",
        ["Sucrose"] = "砂糖",
        ["Diluc"] = "迪卢克",
        ["Mona"] = "莫娜",
        ["Qiqi"] = "七七",
        ["Klee"] = "可莉",
        ["Venti"] = "温迪",
        ["Zhongli"] = "钟离",
        ["Tartaglia"] = "达达利亚",
        ["Ganyu"] = "甘雨",
        ["Xiao"] = "魈",
        ["HuTao"] = "胡桃",
        ["Kazuha"] = "枫原万叶",
        ["Ayaka"] = "神里绫华",
        ["Yoimiya"] = "宵宫",
        ["RaidenShogun"] = "雷电将军",
        ["Kokomi"] = "珊瑚宫心海",
        ["Itto"] = "荒泷一斗",
        ["Shenhe"] = "申鹤",
        ["YaeMiko"] = "八重神子",
        ["Yelan"] = "夜兰",
        ["Nilou"] = "妮露",
        ["Nahida"] = "纳西妲",
        ["Wanderer"] = "流浪者",
        ["Alhaitham"] = "艾尔海森",
        ["Dehya"] = "迪希雅",
        ["Baizhu"] = "白术",
        ["Kaveh"] = "卡维",
        ["Kirara"] = "绮良良",
        ["Lyney"] = "林尼",
        ["Lynette"] = "琳妮特",
        ["Freminet"] = "菲米尼",
        ["Neuvillette"] = "那维莱特",
        ["Wriothesley"] = "莱欧斯利",
        ["Furina"] = "芙宁娜",
        ["Charlotte"] = "夏洛蒂",
        ["Navia"] = "娜维娅",
        ["Chevreuse"] = "夏沃蕾",
        ["Chiori"] = "千织",
        ["Arlecchino"] = "阿蕾奇诺",
        ["Clorinde"] = "克洛琳德",
        ["Sigewinne"] = "希格雯",
        ["Sethos"] = "赛索斯",
        ["Emilie"] = "艾梅莉埃",
        ["Kachina"] = "卡齐娜",
        ["Kinich"] = "基尼奇",
        ["Mualani"] = "玛拉妮",
        ["Xilonen"] = "希诺宁",
        ["Chasca"] = "恰斯卡",
        ["Ororon"] = "欧洛伦",
        ["Mavuika"] = "玛薇卡",
        ["Citlali"] = "茜特菈莉",
        ["LanYan"] = "蓝砚",
        ["Mizuki"] = "瑞希",
        ["Iansan"] = "伊安珊",
        ["Varesa"] = "瓦蕾莎",
        ["Escoffier"] = "爱可菲",
        ["Ifa"] = "伊法",
        ["Skirk"] = "丝柯克",
    };

    private readonly long _initialRemaining;
    private long _remainingSeconds;
    private double _progress;
    private string _timeText = string.Empty;
    private string _statusText = string.Empty;
    private bool _isCompleted;

    public ExpeditionItem(Expedition expedition, int index, string? nameOverride = null)
    {
        var icon = expedition.AvatarSideIcon ?? string.Empty;
        AvatarUrl = icon;
        AvatarSource = CreateImage(icon);
        Name = string.IsNullOrWhiteSpace(nameOverride)
            ? ResolveName(icon)
            : nameOverride!;
        Initial = Name.Length > 0 ? Name[..1] : "派";
        AvatarBrush = AvatarBrushes[index % AvatarBrushes.Length];

        var finished = expedition.Status?.Contains("Finished", StringComparison.OrdinalIgnoreCase) == true;
        _initialRemaining = finished ? 0 : TimeUtil.ParseSeconds(expedition.RemainedTime);
        _remainingSeconds = _initialRemaining;
        Update();
    }

    public string Name { get; }

    public string Initial { get; }

    public string AvatarUrl { get; }

    public ImageSource? AvatarSource { get; }

    public Visibility InitialVisibility => string.IsNullOrWhiteSpace(AvatarUrl)
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Brush AvatarBrush { get; }

    public string TimeText
    {
        get => _timeText;
        private set => SetProperty(ref _timeText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        private set
        {
            if (SetProperty(ref _isCompleted, value))
            {
                OnPropertyChanged(nameof(StatusBrush));
            }
        }
    }

    public Brush StatusBrush => IsCompleted ? CompletedBrush : OngoingBrush;

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public long RemainingSeconds => _remainingSeconds;

    public void Tick(long elapsedSeconds)
    {
        _remainingSeconds = Math.Max(0, _initialRemaining - elapsedSeconds);
        Update();
    }

    private void Update()
    {
        var remaining = _remainingSeconds;
        IsCompleted = remaining <= 0;
        Progress = Math.Clamp(1d - (remaining / (double)TotalExpeditionSeconds), 0d, 1d);
        TimeText = IsCompleted ? "已完成" : TimeUtil.FormatClock(remaining);
        StatusText = IsCompleted ? "待领取" : "进行中";
    }

    private static ImageSource? CreateImage(string url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        try
        {
            return new BitmapImage(uri) { DecodePixelWidth = 72 };
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveName(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "探索派遣";
        }

        var file = Path.GetFileNameWithoutExtension(url.Split('?', '#')[0]);
        file = file.Replace("UI_AvatarIcon_Side_", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("UI_AvatarIcon_", string.Empty, StringComparison.OrdinalIgnoreCase);

        return CharacterNames.TryGetValue(file, out var name) ? name : "探索派遣";
    }
}
