#nullable enable
using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace LabArchive.DeskSpike;

/// <summary>
/// A drawer pulled out of the cabinet: the tray slides down out of the drawer mouth, matches
/// the cabinet's width, and holds kraft folder tabs behind dividers.
/// </summary>
internal sealed class DrawerPanel : Grid, IDeskPanel
{
    // The open drawer mouth in the background photo, in scene units.
    internal const double MouthLeft = 179;
    internal const double MouthTop = 593;
    internal const double MouthWidth = 236;
    internal const double Reach = 330;

    private readonly Grid _tray = new();
    private float _slideY;

    internal Button CloseButton { get; } = new();

    internal DrawerPanel(Action<int> openFolder, Action close)
    {
        RequestedTheme = ElementTheme.Light;
        Width = MouthWidth;
        Height = Reach;
        AutomationProperties.SetName(this, "抽屉");
        // Anything above the mouth stays hidden, so the tray reads as coming out of the cabinet.
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, MouthWidth, Reach) };
        ElementCompositionPreview.SetIsTranslationEnabled(_tray, true);
        _tray.Children.Add(TrayBody());
        _tray.Children.Add(TrayFront());

        var body = new StackPanel { Margin = new Thickness(0, 22, 0, 0) };
        body.Children.Add(Header(close));
        for (var index = 0; index < DeskSamples.DrawerFolders.Length; index++)
        {
            var folder = index;
            body.Children.Add(FolderTab(DeskSamples.DrawerFolders[index], index, () => openFolder(folder)));
        }
        _tray.Children.Add(body);
        Children.Add(_tray);
    }

    public void Open(Point origin)
    {
        var visual = ElementCompositionPreview.GetElementVisual(_tray);
        visual.Opacity = 0;
        _slideY = -(float)Reach;
        var easing = DeskMotion.EaseOut(visual.Compositor);
        DeskMotion.Scalar(visual, "Opacity", 0, 1, DeskMotion.DrawerMilliseconds, easing);
        DeskMotion.Vector(visual, "Translation", new Vector3(0, _slideY, 0), Vector3.Zero,
            DeskMotion.DrawerMilliseconds, easing);
        _slideY = 0;
    }

    public void Close(Action completed)
    {
        var visual = ElementCompositionPreview.GetElementVisual(_tray);
        var easing = DeskMotion.EaseIn(visual.Compositor);
        DeskMotion.Batch(visual.Compositor, () =>
        {
            DeskMotion.Scalar(visual, "Opacity", visual.Opacity, 0, DeskMotion.DrawerMilliseconds, easing);
            DeskMotion.Vector(visual, "Translation", new Vector3(0, _slideY, 0), new Vector3(0, -(float)Reach, 0),
                DeskMotion.DrawerMilliseconds, easing);
        }, completed);
    }

    /// The inside of the drawer: cabinet shadow at the mouth, warm wood below.
    private static Border TrayBody() => new()
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new Point(.5, 0),
            EndPoint = new Point(.5, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(255, 34, 27, 20), Offset = 0 },
                new GradientStop { Color = Color.FromArgb(255, 88, 69, 48), Offset = .15 },
                new GradientStop { Color = Color.FromArgb(255, 120, 95, 66), Offset = .55 },
                new GradientStop { Color = Color.FromArgb(255, 100, 79, 55), Offset = 1 }
            }
        },
        IsHitTestVisible = false
    };

    /// The lip of the drawer, so the tray reads as a box rather than a floating panel.
    private static Grid TrayFront()
    {
        var front = new Grid { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Bottom, Height = 24 };
        front.Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(.5, 0),
                EndPoint = new Point(.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(255, 150, 124, 90), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(255, 84, 66, 45), Offset = 1 }
                }
            }
        });
        front.Children.Add(new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Top,
            Background = DemoView.Brush(0x1E160E, 130)
        });
        // The pull handle, echoing the cabinet's own.
        front.Children.Add(new Border
        {
            Width = 58,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = DemoView.Brush(0xD9DDE0),
            BorderBrush = DemoView.Brush(0x6E7478),
            BorderThickness = new Thickness(1)
        });
        return front;
    }

    private Grid Header(Action close)
    {
        var header = new Grid { Margin = new Thickness(14, 2, 12, 8), ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(DemoView.Label("抽屉", 19, 0xFFF1DC, FontWeights.SemiBold));

        CloseButton.Content = "关闭";
        CloseButton.FontSize = 15;
        CloseButton.MinHeight = 34;
        CloseButton.Padding = new Thickness(12, 3, 12, 5);
        CloseButton.CornerRadius = new CornerRadius(8);
        CloseButton.Background = DemoView.Brush(0xF4EBDD);
        CloseButton.Foreground = DemoView.Brush(0x2A2118);
        CloseButton.BorderBrush = DemoView.Brush(0x8C6B3E);
        CloseButton.Click += (_, _) => close();
        Grid.SetColumn(CloseButton, 1);
        header.Children.Add(CloseButton);
        return header;
    }

    /// One kraft folder seen edge-on: a tab carrying the title, the folder body below it,
    /// and a divider between this folder and the next.
    private static Grid FolderTab(string title, int index, Action open)
    {
        var kraft = index % 2 == 0 ? 0xCBA66Fu : 0xBF9863u;
        var host = new Grid { Height = 46, Margin = new Thickness(12, 0, 12, 4) };
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });

        var tab = new Border
        {
            Background = DemoView.Brush(kraft),
            CornerRadius = new CornerRadius(7, 7, 0, 0),
            Margin = new Thickness(8 + (index % 3) * 24, 0, 0, 0),
            Padding = new Thickness(11, 3, 11, 0),
            BorderBrush = DemoView.Brush(0x8A693C),
            BorderThickness = new Thickness(1, 1, 1, 0),
            IsHitTestVisible = false
        };
        tab.Child = DemoView.Label(title, 14, 0x3A2A17, FontWeights.Medium);
        host.Children.Add(tab);

        var body = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(.5, 0),
                EndPoint = new Point(.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = DemoView.Brush(kraft).Color, Offset = 0 },
                    new GradientStop { Color = DemoView.Brush(0xA47E4Bu).Color, Offset = 1 }
                }
            },
            CornerRadius = new CornerRadius(0, 0, 3, 3),
            BorderBrush = DemoView.Brush(0x8A693C),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        };
        Grid.SetRow(body, 1);
        host.Children.Add(body);

        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = DemoView.Brush(0x000000, 0),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0)
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => open();
        Grid.SetRowSpan(button, 2);
        host.Children.Add(button);
        return host;
    }
}
