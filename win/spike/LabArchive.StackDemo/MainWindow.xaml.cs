using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace LabArchive.StackDemo;

public sealed partial class MainWindow : Window
{
    private readonly FpsMeter _fps;

    public MainWindow()
    {
        InitializeComponent();
        Title = "LabArchive · 占位纸堆原型";
        AppWindow.Resize(new SizeInt32(1440, 900));

        ResetButton.Click += (_, _) => StageView.Reset();
        AddSheetButton.Click += (_, _) => StageView.AddSheet();

        _fps = new FpsMeter(FpsText);
        StageView.Loaded += (_, _) => _fps.Start();
    }

    internal StackStage Stage => StageView;
}

/// <summary>Frame counter driven by the composition clock, not by a timer.</summary>
internal sealed class FpsMeter
{
    private readonly TextBlock _target;
    private readonly Stopwatch _clock = new();
    private int _frames;
    private double _windowStart;

    public FpsMeter(TextBlock target) => _target = target;

    public void Start()
    {
        if (_clock.IsRunning) return;
        _clock.Start();
        _windowStart = 0;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        _frames++;
        double now = _clock.Elapsed.TotalSeconds;
        double span = now - _windowStart;
        if (span < 0.5) return;

        double fps = _frames / span;
        _frames = 0;
        _windowStart = now;
        _target.Text = $"{fps:0} fps";
    }
}
