using System.Collections.ObjectModel;
using ReskyGenshinWidget.Models;
using ReskyGenshinWidget.Services;
using Microsoft.UI.Xaml;

namespace ReskyGenshinWidget.ViewModels;

public sealed class WidgetViewModel : ObservableObject
{
    private DailyNote? _note;
    private DateTimeOffset _fetchedAt;
    private int _resin;
    private int _resinMax = 200;
    private double _resinPercent;
    private string _resinMaxLabel = "/ 200";
    private string _resinRecoveryText = "--:--";
    private string _resinCaptionText = "正在读取米游社数据";
    private string _resinSpeedText = "每 8 分钟恢复 1 点";
    private string _commissionsText = "--/--";
    private string _commissionSubText = "每日委托";
    private string _expeditionCountText = "--/--";
    private string _expeditionSummary = "正在同步";
    private string _weeklyText = "--/--";
    private string _homeCoinText = "--/--";
    private string _homeCoinSubText = "洞天宝钱";
    private string _transformerText = "读取中";
    private string _lastUpdatedText = "等待首次同步";
    private string _refreshHintText = "每 5 分钟自动刷新";
    private string _accountLine = "未连接米游社";
    private string _nickname = string.Empty;
    private string _uid = string.Empty;
    private string _serverName = string.Empty;
    private bool _isDemo;
    private bool _isLoading;
    private bool _hasError;
    private string _errorMessage = string.Empty;

    public ObservableCollection<ExpeditionItem> Expeditions { get; } = new();

    public int Resin
    {
        get => _resin;
        private set
        {
            if (SetProperty(ref _resin, value))
            {
                OnPropertyChanged(nameof(ResinText));
            }
        }
    }

    public string ResinText => _resin.ToString();

    public int ResinMax
    {
        get => _resinMax;
        private set => SetProperty(ref _resinMax, value);
    }

    public double ResinPercent
    {
        get => _resinPercent;
        private set => SetProperty(ref _resinPercent, value);
    }

    public string ResinMaxLabel
    {
        get => _resinMaxLabel;
        private set => SetProperty(ref _resinMaxLabel, value);
    }

    public string ResinRecoveryText
    {
        get => _resinRecoveryText;
        private set => SetProperty(ref _resinRecoveryText, value);
    }

    public string ResinCaptionText
    {
        get => _resinCaptionText;
        private set => SetProperty(ref _resinCaptionText, value);
    }

    public string ResinSpeedText
    {
        get => _resinSpeedText;
        private set => SetProperty(ref _resinSpeedText, value);
    }

    public string CommissionsText
    {
        get => _commissionsText;
        private set => SetProperty(ref _commissionsText, value);
    }

    public string CommissionSubText
    {
        get => _commissionSubText;
        private set => SetProperty(ref _commissionSubText, value);
    }

    public string ExpeditionCountText
    {
        get => _expeditionCountText;
        private set => SetProperty(ref _expeditionCountText, value);
    }

    public string ExpeditionSummary
    {
        get => _expeditionSummary;
        private set => SetProperty(ref _expeditionSummary, value);
    }

    public string WeeklyText
    {
        get => _weeklyText;
        private set => SetProperty(ref _weeklyText, value);
    }

    public string HomeCoinText
    {
        get => _homeCoinText;
        private set => SetProperty(ref _homeCoinText, value);
    }

    public string HomeCoinSubText
    {
        get => _homeCoinSubText;
        private set => SetProperty(ref _homeCoinSubText, value);
    }

    public string TransformerText
    {
        get => _transformerText;
        private set => SetProperty(ref _transformerText, value);
    }

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetProperty(ref _lastUpdatedText, value);
    }

    public string RefreshHintText
    {
        get => _refreshHintText;
        private set => SetProperty(ref _refreshHintText, value);
    }

    public string AccountLine
    {
        get => _accountLine;
        private set => SetProperty(ref _accountLine, value);
    }

    public bool IsDemo
    {
        get => _isDemo;
        private set
        {
            if (SetProperty(ref _isDemo, value))
            {
                OnPropertyChanged(nameof(DemoVisibility));
                OnPropertyChanged(nameof(DemoBannerVisibility));
            }
        }
    }

    public Visibility DemoVisibility => IsDemo ? Visibility.Visible : Visibility.Collapsed;

    public Visibility DemoBannerVisibility => IsDemo && !HasError ? Visibility.Visible : Visibility.Collapsed;

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsNotLoading));
                OnPropertyChanged(nameof(LoadingVisibility));
            }
        }
    }

    public bool IsNotLoading => !IsLoading;

    public Visibility LoadingVisibility => IsLoading ? Visibility.Visible : Visibility.Collapsed;

    public bool HasError
    {
        get => _hasError;
        private set
        {
            if (SetProperty(ref _hasError, value))
            {
                OnPropertyChanged(nameof(ErrorVisibility));
                OnPropertyChanged(nameof(DemoBannerVisibility));
            }
        }
    }

    public Visibility ErrorVisibility => HasError ? Visibility.Visible : Visibility.Collapsed;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public void SetRefreshMinutes(int minutes)
    {
        RefreshHintText = minutes switch
        {
            0 => "自动刷新已关闭",
            60 => "每 1 小时自动刷新",
            1440 => "每 1 天自动刷新",
            _ => $"每 {minutes} 分钟自动刷新",
        };
    }

    public void SetAccount(string? nickname, string? uid, string? serverName)
    {
        _nickname = nickname?.Trim() ?? string.Empty;
        _uid = uid?.Trim() ?? string.Empty;
        _serverName = string.IsNullOrWhiteSpace(serverName) ? "未知区服" : serverName.Trim();

        if (string.IsNullOrWhiteSpace(_uid))
        {
            AccountLine = "未连接米游社";
        }
        else
        {
            var name = string.IsNullOrWhiteSpace(_nickname) ? "旅行者" : _nickname;
            AccountLine = $"{name} · UID {_uid} · {_serverName}";
        }
    }

    /// <summary>配置了账号但首次请求尚未返回时的空状态。</summary>
    public void ShowLoadingState()
    {
        _note = null;
        IsDemo = false;
        Resin = 0;
        ResinMax = 200;
        ResinPercent = 0;
        ResinMaxLabel = "/ 200";
        ResinRecoveryText = "正在同步";
        ResinCaptionText = "正在读取米游社便笺";
        ResinSpeedText = "每 8 分钟恢复 1 点";
        CommissionsText = "--/--";
        CommissionSubText = "每日委托";
        ExpeditionCountText = "--/--";
        ExpeditionSummary = "正在同步";
        WeeklyText = "--/--";
        HomeCoinText = "--/--";
        HomeCoinSubText = "洞天宝钱";
        TransformerText = "读取中";
        LastUpdatedText = "等待首次同步";
        Expeditions.Clear();
    }

    public void LoadDemo()
    {
        var now = DateTimeOffset.Now;
        var note = new DailyNote
        {
            CurrentResin = 126,
            MaxResin = 200,
            ResinRecoveryTime = "35520",
            FinishedTaskNum = 2,
            TotalTaskNum = 4,
            IsExtraTaskRewardReceived = false,
            RemainResinDiscountNum = 2,
            ResinDiscountNumLimit = 3,
            CurrentExpeditionNum = 5,
            MaxExpeditionNum = 5,
            Expeditions = new List<Expedition>
            {
                new() { RemainedTime = "5412", Status = "Ongoing" },
                new() { RemainedTime = "9030", Status = "Ongoing" },
                new() { RemainedTime = "12600", Status = "Ongoing" },
                new() { RemainedTime = "15800", Status = "Ongoing" },
                new() { RemainedTime = "0", Status = "Finished" },
            },
            CurrentHomeCoin = 1830,
            MaxHomeCoin = 2400,
            HomeCoinRecoveryTime = "15240",
            Transformer = new Transformer
            {
                Obtained = true,
                RecoveryTime = new RecoveryTime { Day = 1, Hour = 2, Minute = 15 },
            },
        };

        SetAccount("旅行者", "100000001", "天空岛");
        ApplyCore(note, now, demo: true);
    }

    public void Apply(DailyNote note, DateTimeOffset fetchedAt)
    {
        SetError(null);
        ApplyCore(note, fetchedAt, demo: false);
    }

    private void ApplyCore(DailyNote note, DateTimeOffset fetchedAt, bool demo)
    {
        _note = note;
        _fetchedAt = fetchedAt;
        IsDemo = demo;
        IsLoading = false;

        ResinMax = Math.Max(1, note.MaxResin);
        Resin = Math.Clamp(note.CurrentResin, 0, ResinMax);
        ResinPercent = Resin / (double)ResinMax;
        ResinMaxLabel = $"/ {ResinMax}";

        CommissionsText = $"{note.FinishedTaskNum}/{Math.Max(note.TotalTaskNum, note.FinishedTaskNum)}";
        CommissionSubText = note.TotalTaskNum <= 0
            ? "暂无委托"
            : note.FinishedTaskNum >= note.TotalTaskNum
                ? (note.IsExtraTaskRewardReceived ? "奖励已领取" : "奖励待领取")
                : $"还差 {note.TotalTaskNum - note.FinishedTaskNum} 次";

        ExpeditionCountText = $"{note.CurrentExpeditionNum}/{Math.Max(note.MaxExpeditionNum, note.CurrentExpeditionNum)}";

        var total = Math.Max(note.ResinDiscountNumLimit, note.RemainResinDiscountNum);
        WeeklyText = $"{note.RemainResinDiscountNum}/{Math.Max(total, 1)}";

        HomeCoinText = $"{note.CurrentHomeCoin}/{Math.Max(note.MaxHomeCoin, 1)}";

        Expeditions.Clear();
        var names = demo
            ? new[] { "刻晴", "班尼特", "菲谢尔", "香菱", "诺艾尔" }
            : Array.Empty<string>();

        for (var i = 0; i < note.Expeditions.Count; i++)
        {
            var overrideName = i < names.Length ? names[i] : null;
            Expeditions.Add(new ExpeditionItem(note.Expeditions[i], i, overrideName));
        }

        Tick(DateTimeOffset.Now);
    }

    public void Tick(DateTimeOffset now)
    {
        if (_note is null)
        {
            return;
        }

        var elapsed = Math.Max(0d, (now - _fetchedAt).TotalSeconds);

        // 原粹树脂：接口给出“距离回满”的秒数，本地按 8 分钟/点推进。
        var max = Math.Max(1, ResinMax);
        var baseResin = Math.Clamp(_note.CurrentResin, 0, max);
        var recovery = TimeUtil.ParseSeconds(_note.ResinRecoveryTime);
        long resinRemaining;
        int currentResin;

        if (baseResin >= max)
        {
            currentResin = max;
            resinRemaining = 0;
        }
        else if (recovery <= 0)
        {
            currentResin = baseResin;
            resinRemaining = 0;
        }
        else
        {
            resinRemaining = Math.Max(0, recovery - (long)elapsed);
            currentResin = resinRemaining <= 0
                ? max
                : Math.Min(max - 1, baseResin + (int)(elapsed / 480d));
        }

        Resin = currentResin;
        ResinPercent = currentResin / (double)max;
        ResinMaxLabel = $"/ {max}";
        ResinRecoveryText = resinRemaining > 0
            ? TimeUtil.FormatClock(resinRemaining)
            : currentResin >= max
                ? "已回满"
                : "--:--";
        ResinCaptionText = currentResin >= max
            ? "树脂已满，记得清理"
            : $"还差 {max - currentResin} 点回满";
        ResinSpeedText = "每 8 分钟恢复 1 点";

        foreach (var expedition in Expeditions)
        {
            expedition.Tick((long)elapsed);
        }

        var completed = Expeditions.Count(e => e.IsCompleted);
        var ongoing = Expeditions.Count - completed;
        ExpeditionSummary = Expeditions.Count == 0
            ? "暂无派遣"
            : completed > 0
                ? $"{completed} 支待领取 · {ongoing} 支进行中"
                : $"{ongoing} 支进行中";

        var homeCoinMax = Math.Max(1, _note.MaxHomeCoin);
        var homeCoinBase = Math.Clamp(_note.CurrentHomeCoin, 0, homeCoinMax);
        var homeRecovery = TimeUtil.ParseSeconds(_note.HomeCoinRecoveryTime);
        var homeRemaining = Math.Max(0, homeRecovery - (long)elapsed);
        HomeCoinText = $"{homeCoinBase}/{homeCoinMax}";
        HomeCoinSubText = homeCoinBase >= homeCoinMax
            ? "已达上限"
            : homeRemaining > 0
                ? $"{TimeUtil.FormatShort(homeRemaining)}后满"
                : "即将回满";

        var transformer = _note.Transformer;
        TransformerText = FormatTransformerRemaining(transformer);

        LastUpdatedText = IsDemo ? "演示数据 · 本地倒计时" : TimeUtil.FormatRelative(_fetchedAt);
    }

    private static string FormatTransformerRemaining(Transformer? transformer)
    {
        if (transformer is null || !transformer.Obtained)
        {
            return "尚未获得";
        }

        var recovery = transformer.RecoveryTime;
        if (recovery is null)
        {
            return "读取中";
        }

        var totalMinutes = Math.Max(0, recovery.Day * 1440 + recovery.Hour * 60 + recovery.Minute);
        if (totalMinutes == 0)
        {
            return recovery.Second > 0 ? "不到1分钟" : "已就绪";
        }

        var days = totalMinutes / 1440;
        var hours = totalMinutes % 1440 / 60;
        var minutes = totalMinutes % 60;

        var parts = new List<string>(3);
        if (days > 0)
        {
            parts.Add($"{days}天");
        }
        if (hours > 0)
        {
            parts.Add($"{hours}小时");
        }
        if (minutes > 0)
        {
            parts.Add($"{minutes}分钟");
        }

        return string.Concat(parts);
    }

    public void SetError(string? message)
    {
        ErrorMessage = message ?? string.Empty;
        HasError = !string.IsNullOrWhiteSpace(message);
        if (HasError)
        {
            LastUpdatedText = "上次同步失败";
        }
    }
}
