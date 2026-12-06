using System.Text.Json.Serialization;

namespace ReskyGenshinWidget.Models;

/// <summary>米游社 / HoyoLab 便笺接口的外层返回。</summary>
public sealed class DailyNoteResponse
{
    [JsonPropertyName("retcode")]
    public int Retcode { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public DailyNote? Data { get; set; }
}

/// <summary>原神实时便笺数据。字段名与米游社接口保持一致。</summary>
public sealed class DailyNote
{
    [JsonPropertyName("current_resin")]
    public int CurrentResin { get; set; }

    [JsonPropertyName("max_resin")]
    public int MaxResin { get; set; }

    /// <summary>距离树脂回满的秒数，接口以字符串返回。</summary>
    [JsonPropertyName("resin_recovery_time")]
    public string ResinRecoveryTime { get; set; } = "0";

    [JsonPropertyName("finished_task_num")]
    public int FinishedTaskNum { get; set; }

    [JsonPropertyName("total_task_num")]
    public int TotalTaskNum { get; set; }

    [JsonPropertyName("is_extra_task_reward_received")]
    public bool IsExtraTaskRewardReceived { get; set; }

    [JsonPropertyName("remain_resin_discount_num")]
    public int RemainResinDiscountNum { get; set; }

    [JsonPropertyName("resin_discount_num_limit")]
    public int ResinDiscountNumLimit { get; set; }

    [JsonPropertyName("current_expedition_num")]
    public int CurrentExpeditionNum { get; set; }

    [JsonPropertyName("max_expedition_num")]
    public int MaxExpeditionNum { get; set; }

    [JsonPropertyName("expeditions")]
    public List<Expedition> Expeditions { get; set; } = new();

    [JsonPropertyName("current_home_coin")]
    public int CurrentHomeCoin { get; set; }

    [JsonPropertyName("max_home_coin")]
    public int MaxHomeCoin { get; set; }

    [JsonPropertyName("home_coin_recovery_time")]
    public string HomeCoinRecoveryTime { get; set; } = "0";

    [JsonPropertyName("transformer")]
    public Transformer? Transformer { get; set; }
}

public sealed class Expedition
{
    [JsonPropertyName("avatar_side_icon")]
    public string AvatarSideIcon { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    /// <summary>剩余秒数，接口以字符串返回；已完成的派遣为 "0"。</summary>
    [JsonPropertyName("remained_time")]
    public string RemainedTime { get; set; } = "0";
}

public sealed class Transformer
{
    [JsonPropertyName("obtained")]
    public bool Obtained { get; set; }

    [JsonPropertyName("recovery_time")]
    public RecoveryTime? RecoveryTime { get; set; }
}

public sealed class RecoveryTime
{
    [JsonPropertyName("Day")]
    public int Day { get; set; }

    [JsonPropertyName("Hour")]
    public int Hour { get; set; }

    [JsonPropertyName("Minute")]
    public int Minute { get; set; }

    [JsonPropertyName("Second")]
    public int Second { get; set; }

    [JsonIgnore]
    public long TotalSeconds => ((long)Day * 86400) + (Hour * 3600L) + (Minute * 60L) + Second;
}
