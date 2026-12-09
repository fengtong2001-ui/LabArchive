#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LabArchive.DeskSpike;

internal sealed class RecentPanel : DeskListPanel
{
    internal RecentPanel(IReadOnlyList<DemoPaper> recent, Action<DemoPaper> openPaper, Action close)
        : base("最近打开", null, 455, recent.Select(paper =>
            new DeskListRow("\uE8A5", paper.Title, paper.Id, () => openPaper(paper))), close) { }
}

internal sealed record DeskListRow(string Icon, string Title, string? Detail, Action Open);

internal class DeskListPanel : Grid, IDeskPanel
{
    internal Button CloseButton { get; }

    internal DeskListPanel(string title, string? subtitle, double width, IEnumerable<DeskListRow> rows, Action close)
    {
        Width = width;
        RequestedTheme = ElementTheme.Light;
        Background = DemoView.Brush(0xF8F9F9);
        BorderBrush = DemoView.Brush(0xD5DDE1);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(15);
        Padding = new Thickness(24);
        AutomationProperties.SetName(this, title);

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(DemoView.Label(title, 25, 0x233843, FontWeights.SemiBold));
        CloseButton = DemoView.ActionButton("关闭");
        CloseButton.Click += (_, _) => close();
        Grid.SetColumn(CloseButton, 1);
        header.Children.Add(CloseButton);

        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(header);
        if (subtitle is not null)
            body.Children.Add(DemoView.Label(subtitle, 15, 0x465E6A));
        foreach (var entry in rows)
        {
            var icon = new FontIcon { Glyph = entry.Icon, FontSize = 16, Foreground = DemoView.Brush(0x37667A) };
            var row = new Grid { ColumnSpacing = 13 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(icon);
            var name = DemoView.Label(entry.Title, 17, 0x213845);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            if (entry.Detail is not null)
            {
                var detail = DemoView.Label(entry.Detail, 14, 0x49606C);
                Grid.SetColumn(detail, 2);
                row.Children.Add(detail);
            }
            var button = DemoView.ActionButton(entry.Title);
            button.Content = row;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 52;
            AutomationProperties.SetName(button, entry.Title);
            button.Click += (_, _) => entry.Open();
            body.Children.Add(button);
        }
        Children.Add(body);
    }

    public void Open(Point origin)
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        visual.CenterPoint = new Vector3((float)origin.X, (float)origin.Y, 0);
        visual.Opacity = 0;
        visual.Scale = new Vector3(.92f, .92f, 1);
        var easing = DeskMotion.EaseOut(visual.Compositor);
        DeskMotion.Scalar(visual, "Opacity", 0, 1, DeskMotion.PaperMilliseconds, easing);
        DeskMotion.Vector(visual, "Scale", new Vector3(.92f, .92f, 1), Vector3.One, DeskMotion.PaperMilliseconds, easing);
    }

    public void Close(Action completed)
    {
        var visual = ElementCompositionPreview.GetElementVisual(this);
        var easing = DeskMotion.EaseIn(visual.Compositor);
        DeskMotion.Batch(visual.Compositor, () =>
        {
            DeskMotion.Scalar(visual, "Opacity", visual.Opacity, 0, DeskMotion.PaperMilliseconds, easing);
            DeskMotion.Vector(visual, "Scale", visual.Scale, new Vector3(.92f, .92f, 1), DeskMotion.PaperMilliseconds, easing);
        }, completed);
    }
}
