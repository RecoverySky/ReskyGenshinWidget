namespace ReskyGenshinWidget.Services;

/// <summary>
/// 安装版和便携版共用同一套程序文件，用 exe 同级的 portable.mode 区分。
/// </summary>
public static class AppInfo
{
    public static bool IsPortable =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.mode"));
}
