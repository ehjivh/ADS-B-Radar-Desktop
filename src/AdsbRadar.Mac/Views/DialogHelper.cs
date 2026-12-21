using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace AdsbRadar.Mac.Views;

/// <summary>
/// テーマ配色に対応したモーダルダイアログ生成ヘルパー。
/// </summary>
public static class DialogHelper
{
    public static Window CreateModalWindow(
        string title,
        double width,
        double height,
        ThemePalette palette,
        bool canResize = false)
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            CanResize = canResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = palette.BackgroundBrush,
            FontFamily = ThemePalette.DefaultFontFamily,
            RequestedThemeVariant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light,
        };
        TextElement.SetFontFeatures(window, ThemePalette.TabularFontFeatures);
        return window;
    }

    public static Button CreateStyledButton(
        string content,
        ThemePalette palette,
        bool primary = false,
        double minWidth = 96)
    {
        return new Button
        {
            Content = content,
            MinWidth = minWidth,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = primary ? palette.AccentForegroundBrush : palette.ForegroundBrush,
            Background = primary ? palette.AccentBrush : palette.SurfaceBrush,
            BorderBrush = primary ? palette.AccentBrush : palette.DividerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ThemePalette.CornerRadiusPx),
            Padding = new Thickness(12, 6),
        };
    }

    public static async Task ShowMessageAsync(
        Window? owner,
        string title,
        string message,
        ThemePalette palette,
        double width = 500,
        double height = 300)
    {
        if (owner is null) return;

        var dialog = CreateModalWindow(title, width, height, palette, canResize: true);
        var closeBtn = CreateStyledButton("閉じる", palette, primary: true);
        closeBtn.Click += (_, _) => dialog.Close();

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 14,
                Children =
                {
                    new ScrollViewer
                    {
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = new SelectableTextBlock
                        {
                            Text = message,
                            FontSize = 13.5,
                            Foreground = palette.ForegroundBrush,
                            TextWrapping = TextWrapping.Wrap,
                            LineHeight = 20,
                        },
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { closeBtn },
                    },
                },
            },
        };

        await dialog.ShowDialog(owner);
    }

    public static async Task<bool> ShowConfirmAsync(
        Window? owner,
        string title,
        string message,
        string primaryText,
        ThemePalette palette,
        double width = 460,
        double height = 220)
    {
        if (owner is null) return false;

        var dialog = CreateModalWindow(title, width, height, palette);
        var cancelBtn = CreateStyledButton("キャンセル", palette, primary: false);
        cancelBtn.Click += (_, _) => dialog.Close(false);

        var okBtn = CreateStyledButton(primaryText, palette, primary: true);
        okBtn.Click += (_, _) => dialog.Close(true);

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 14,
                Children =
                {
                    new ScrollViewer
                    {
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = new TextBlock
                        {
                            Text = message,
                            FontSize = 14,
                            Foreground = palette.ForegroundBrush,
                            TextWrapping = TextWrapping.Wrap,
                            LineHeight = 20,
                        },
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, okBtn },
                    },
                },
            },
        };

        return await dialog.ShowDialog<bool>(owner);
    }
}
