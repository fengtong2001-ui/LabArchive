using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;

namespace LabArchive.DeskSpike;

public sealed partial class ItemView : UserControl
{
    private static readonly Brush[] PaperStock =
    [
        Brush(236, 231, 215), Brush(221, 229, 219), Brush(235, 224, 197), Brush(229, 231, 229)
    ];
    private static readonly Brush[] FolderStock = [Brush(202, 174, 125), Brush(164, 181, 159)];
    private static readonly Brush PaperEdge = Brush(186, 184, 173);
    private static readonly Brush FolderEdge = Brush(119, 117, 87);
    private static readonly Brush MatchEdge = Brush(133, 168, 122);
    private Storyboard? _travel;
    private Storyboard? _liftAnimation;

    internal Paper? Paper { get; }
    internal Folder? Folder { get; }

    internal ItemView(Paper paper, bool compact)
    {
        InitializeComponent();
        Paper = paper;
        Width = compact ? 48 : 140;
        Height = compact ? 48 : 105;
        Placement.CenterX = Width / 2;
        Placement.CenterY = Height / 2;
        Surface.Background = PaperStock[paper.Stock];
        Surface.BorderBrush = PaperEdge;
        Category.Text = paper.Category;
        Label.Text = paper.Title;
        RefreshText();

        if (compact)
        {
            TextLayout.Margin = new Thickness(4);
            Label.FontSize = 9;
            Category.Visibility = Visibility.Collapsed;
            Preview.Visibility = Visibility.Collapsed;
        }

        Place(paper.Position, paper.Angle);
    }

    internal ItemView(Folder folder)
    {
        InitializeComponent();
        Folder = folder;
        Width = 182;
        Height = 103;
        Placement.CenterX = Width / 2;
        Placement.CenterY = Height / 2;
        Surface.Background = FolderStock[folder.Stock];
        Surface.BorderBrush = FolderEdge;
        StackEdge.Visibility = Visibility.Visible;
        Tab.Background = FolderStock[folder.Stock];
        Tab.Visibility = Visibility.Visible;
        Category.Text = folder.Code;
        Label.Text = folder.Title;
        Label.FontSize = 20;
        RefreshFolder();
        Place(folder.Position, folder.Stock == 0 ? -4 : 5);
    }

    internal void RefreshText()
    {
        if (Paper is not null)
        {
            Preview.Text = Paper.Text;
        }
    }

    internal void RefreshFolder()
    {
        if (Folder is not null)
        {
            Preview.Text = Folder.IsOpen ? "点击收起 · 6 张" : "点击展开 · 6 张";
        }
    }

    internal void SetSearch(string query)
    {
        var searching = query.Length > 0;
        var match = searching && (Paper?.Matches(query) ?? Folder!.Papers.Any(paper => paper.Matches(query)));
        Opacity = searching && Paper is not null && !match ? 0.25 : 1;
        MatchOutline.Opacity = match ? 1 : 0;
        Surface.BorderBrush = match ? MatchEdge : Paper is null ? FolderEdge : PaperEdge;
    }

    internal void Place(Point position, double angle)
    {
        Placement.TranslateX = position.X;
        Placement.TranslateY = position.Y;
        Placement.Rotation = angle;
    }

    internal void SetLifted(bool lifted)
    {
        var previousLift = Lift.Y;
        var previousShadow = LiftShadow.Opacity;
        _liftAnimation?.Stop();
        _liftAnimation = new Storyboard();
        _liftAnimation.Children.Add(Animate(Lift, "Y", previousLift, lifted ? -7 : 0, 100, 0));
        _liftAnimation.Children.Add(Animate(LiftShadow, "Opacity", previousShadow, lifted ? 1 : 0, 100, 0));
        _liftAnimation.Begin();
    }

    internal void Fan(Point destination, double angle, bool opening, int delay, Action completed)
    {
        _travel = new Storyboard();
        _travel.Children.Add(Animate(Placement, "TranslateX", Placement.TranslateX, destination.X, 230, delay));
        _travel.Children.Add(Animate(Placement, "TranslateY", Placement.TranslateY, destination.Y, 230, delay));
        _travel.Children.Add(Animate(Placement, "Rotation", Placement.Rotation, angle, 230, delay));
        Visibility = Visibility.Visible;
        IsHitTestVisible = false;
        _travel.Completed += (_, _) =>
        {
            _travel.Stop();
            _travel = null;
            Place(destination, angle);
            Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            IsHitTestVisible = opening;
            completed();
        };
        _travel.Begin();
    }

    private static DoubleAnimation Animate(DependencyObject target, string property, double from, double to, int duration, int delay)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(duration)),
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    private static SolidColorBrush Brush(byte red, byte green, byte blue) =>
        new(Color.FromArgb(255, red, green, blue));
}
