using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WslContainersDesktop_App.Windows;

/// <summary>Aligns native caption theming with the title content's semantic foreground.</summary>
internal sealed class WindowCaptionTheme : IDisposable
{
    private readonly AppWindowTitleBar _titleBar;
    private readonly TitleBar _content;
    private readonly long _foregroundToken;
    private SolidColorBrush? _foreground;
    private long _colorToken;

    internal WindowCaptionTheme(AppWindowTitleBar titleBar, TitleBar content)
    {
        _titleBar = titleBar;
        _content = content;
        _content.ActualThemeChanged += ActualThemeChanged;
        _content.Loaded += Loaded;
        _foregroundToken = _content.RegisterPropertyChangedCallback(Control.ForegroundProperty, ForegroundChanged);
        ObserveForeground();
        Apply();
    }

    private void Loaded(object sender, RoutedEventArgs args) { ObserveForeground(); Apply(); }
    private void ActualThemeChanged(FrameworkElement sender, object args) => Apply();
    private void ForegroundChanged(DependencyObject sender, DependencyProperty property) { ObserveForeground(); Apply(); }
    private void ColorChanged(DependencyObject sender, DependencyProperty property) => Apply();

    private void ObserveForeground()
    {
        if (_foreground is not null) _foreground.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, _colorToken);
        _foreground = _content.Foreground as SolidColorBrush;
        if (_foreground is not null)
            _colorToken = _foreground.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, ColorChanged);
    }

    private void Apply()
    {
        _titleBar.PreferredTheme = _content.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        // The system inactive accent can be too pale on a light Mica surface.
        if (_foreground is not null) _titleBar.ButtonInactiveForegroundColor = _foreground.Color;
    }

    /// <summary>Stops changing native chrome after its UI owner is released.</summary>
    public void Dispose()
    {
        _content.ActualThemeChanged -= ActualThemeChanged;
        _content.Loaded -= Loaded;
        _content.UnregisterPropertyChangedCallback(Control.ForegroundProperty, _foregroundToken);
        if (_foreground is not null) _foreground.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, _colorToken);
    }
}
