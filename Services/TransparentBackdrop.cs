using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Composition;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// 透明 SystemBackdrop：WinUI 3 默认的白色合成底会盖住 GlassLayer，
/// 这里用一个全透明画刷接管，让 XAML 半透明层直接和桌面合成。
/// </summary>
public sealed class TransparentBackdrop : SystemBackdrop
{
    private Compositor? _compositor;
    private CompositionColorBrush? _brush;

    protected override void OnTargetConnected(
        Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop connectedTarget,
        XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        try
        {
            _compositor ??= new Compositor();
            _brush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            connectedTarget.SystemBackdrop = _brush;
        }
        catch
        {
            // 个别系统不允许创建独立 Compositor，保留 WinUI 默认背景。
        }
    }

    protected override void OnTargetDisconnected(
        Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop connectedTarget)
    {
        try
        {
            connectedTarget.SystemBackdrop = null;
        }
        catch
        {
        }

        _brush?.Dispose();
        _brush = null;
        base.OnTargetDisconnected(connectedTarget);
    }
}
