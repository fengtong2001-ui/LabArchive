#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace LabArchive.DeskSpike;

/// <summary>
/// The desk under a light: everything outside the pools is dimmed and desaturated by one
/// pre-rendered veil, and each pool gets a warm glow on top. The veil is a half-resolution
/// bitmap rebuilt only when the pools move, never per frame.
/// </summary>
internal sealed class DeskLight : Grid
{
    private const double MaskScale = 0.5;
    private const float Feather = 0.55f;
    private const int VeilStrength = 190;

    private readonly Image _veil = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Canvas _glows = new() { IsHitTestVisible = false };
    private readonly List<Ellipse> _pool = [];
    private readonly int _width = (int)(DemoView.SceneWidth * MaskScale);
    private readonly int _height = (int)(DemoView.SceneHeight * MaskScale);
    private readonly float[] _light = new float[(int)(DemoView.SceneWidth * MaskScale) * (int)(DemoView.SceneHeight * MaskScale)];
    private SoftwareBitmapSource? _source;
    private byte[]? _base;
    private bool _lit;
    private bool _ready;

    internal DeskLight()
    {
        Width = DemoView.SceneWidth;
        Height = DemoView.SceneHeight;
        IsHitTestVisible = false;
        Children.Add(_veil);
        Children.Add(_glows);
        // The layers start fully off through composition, so the element opacity stays at 1.
        Loaded += (_, _) =>
        {
            ElementCompositionPreview.GetElementVisual(_veil).Opacity = 0;
            ElementCompositionPreview.GetElementVisual(_glows).Opacity = 0;
        };
        _ = PrepareAsync();
    }

    /// Empty pool list turns the light off; any pool turns it on around those regions.
    internal void Aim(IReadOnlyList<Rect> pools)
    {
        if (!_ready) return;
        if (pools.Count == 0)
        {
            if (_lit) Fade(0);
            _lit = false;
            return;
        }

        Render(pools);
        LayoutGlows(pools);
        if (!_lit) Fade(1);
        _lit = true;
    }

    private async Task PrepareAsync()
    {
        try
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "lab-desk-bg.png");
            using var file = System.IO.File.OpenRead(path);
            var decoder = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform { ScaledWidth = (uint)_width, ScaledHeight = (uint)_height },
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            var photo = pixels.DetachPixelData();

            // One pass: pull the colour out and darken, so the veil never needs the photo again.
            var tone = new byte[photo.Length];
            for (var index = 0; index < photo.Length; index += 4)
            {
                var luma = photo[index + 2] * 0.299f + photo[index + 1] * 0.587f + photo[index] * 0.114f;
                tone[index] = Tone(photo[index], luma);
                tone[index + 1] = Tone(photo[index + 1], luma);
                tone[index + 2] = Tone(photo[index + 2], luma);
                tone[index + 3] = 255;
            }

            _base = tone;
            _source = new SoftwareBitmapSource();
            _veil.Source = _source;
            _ready = true;
        }
        catch (Exception)
        {
            // No photo to dim: the desk simply stays as it is.
            _ready = false;
        }
    }

    private static byte Tone(byte channel, float luma) =>
        (byte)Math.Clamp((luma * 0.78f + channel * 0.22f) * 0.52f, 0, 255);

    private async void Render(IReadOnlyList<Rect> pools)
    {
        if (_base is null || _source is null) return;
        Array.Clear(_light);
        var scaleX = (float)(_width / DemoView.SceneWidth);
        var scaleY = (float)(_height / DemoView.SceneHeight);

        foreach (var pool in pools)
        {
            var centreX = (float)(pool.X + pool.Width / 2) * scaleX;
            var centreY = (float)(pool.Y + pool.Height / 2) * scaleY;
            var radiusX = MathF.Max(1, (float)(pool.Width / 2) * scaleX);
            var radiusY = MathF.Max(1, (float)(pool.Height / 2) * scaleY);
            var outer = 1 + Feather;
            var left = (int)MathF.Max(0, MathF.Floor(centreX - radiusX * outer));
            var right = (int)MathF.Min(_width - 1, MathF.Ceiling(centreX + radiusX * outer));
            var top = (int)MathF.Max(0, MathF.Floor(centreY - radiusY * outer));
            var bottom = (int)MathF.Min(_height - 1, MathF.Ceiling(centreY + radiusY * outer));

            for (var y = top; y <= bottom; y++)
            {
                var dy = (y + 0.5f - centreY) / radiusY;
                for (var x = left; x <= right; x++)
                {
                    var dx = (x + 0.5f - centreX) / radiusX;
                    var distance = MathF.Sqrt(dx * dx + dy * dy);
                    if (distance >= outer) continue;
                    var t = distance <= 1 ? 0 : (distance - 1) / Feather;
                    var lit = 1 - t * t * (3 - 2 * t);
                    var index = y * _width + x;
                    if (lit > _light[index]) _light[index] = lit;
                }
            }
        }

        var buffer = new byte[_base.Length];
        for (var pixel = 0; pixel < _light.Length; pixel++)
        {
            var index = pixel * 4;
            var alpha = (int)(VeilStrength * (1 - _light[pixel]));
            buffer[index] = (byte)(_base[index] * alpha / 255);
            buffer[index + 1] = (byte)(_base[index + 1] * alpha / 255);
            buffer[index + 2] = (byte)(_base[index + 2] * alpha / 255);
            buffer[index + 3] = (byte)alpha;
        }

        var bitmap = SoftwareBitmap.CreateCopyFromBuffer(buffer.AsBuffer(), BitmapPixelFormat.Bgra8, _width, _height,
            BitmapAlphaMode.Premultiplied);
        await _source.SetBitmapAsync(bitmap);
        bitmap.Dispose();
    }

    private void LayoutGlows(IReadOnlyList<Rect> pools)
    {
        while (_pool.Count < pools.Count)
        {
            var glow = new Ellipse { IsHitTestVisible = false };
            glow.Fill = new RadialGradientBrush
            {
                GradientOrigin = new Point(.5, .45),
                Center = new Point(.5, .5),
                RadiusX = .5,
                RadiusY = .5,
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(58, 255, 240, 205), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(34, 255, 226, 170), Offset = .55 },
                    new GradientStop { Color = Color.FromArgb(0, 255, 214, 150), Offset = 1 }
                }
            };
            _pool.Add(glow);
            _glows.Children.Add(glow);
        }

        for (var index = 0; index < _pool.Count; index++)
        {
            var glow = _pool[index];
            if (index >= pools.Count)
            {
                glow.Visibility = Visibility.Collapsed;
                continue;
            }

            var pool = pools[index];
            glow.Visibility = Visibility.Visible;
            glow.Width = pool.Width * (1 + Feather);
            glow.Height = pool.Height * (1 + Feather);
            Canvas.SetLeft(glow, pool.X - pool.Width * Feather / 2);
            Canvas.SetTop(glow, pool.Y - pool.Height * Feather / 2);
        }
    }

    private void Fade(float target)
    {
        var veil = ElementCompositionPreview.GetElementVisual(_veil);
        var glows = ElementCompositionPreview.GetElementVisual(_glows);
        var easing = DeskMotion.EaseOut(veil.Compositor);
        DeskMotion.Scalar(veil, "Opacity", veil.Opacity, target, DeskMotion.FadeMilliseconds, easing);
        DeskMotion.Scalar(glows, "Opacity", glows.Opacity, target, DeskMotion.FadeMilliseconds, easing);
    }
}
