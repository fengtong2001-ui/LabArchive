using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using LabArchive.Scene;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace LabArchive.StackDemo;

/// <summary>
/// Self-driving acceptance run: drives the stage through the six required states and saves a
/// screenshot of each one. Started with <c>--shots</c>.
/// </summary>
internal static class ShotRunner
{
    private const string OutputDirectory = @"E:\C_moved\Temp";

    public static async Task RunAsync(Window window)
    {
        var log = new List<string>();
        try
        {
            var stage = ((MainWindow)window).Stage;
            for (int attempt = 0; attempt < 60 && !stage.IsReady; attempt++) await Task.Delay(100);
            await Task.Delay(1200);

            log.Add($"closed: {stage.DescribeState()}");
            await CaptureAsync(window, "closed");

            await ClickAsync(stage, stage.CanvasCenterOf("stack-a"));
            log.Add($"half: {stage.DescribeState()}");
            await CaptureAsync(window, "half");

            await ClickAsync(stage, stage.CanvasCenterOf("stack-a"));
            log.Add($"open: {stage.DescribeState()}");
            await CaptureAsync(window, "open");

            string? fanId = stage.TopFanId("stack-a");
            if (fanId is null) throw new InvalidOperationException("The pile has no fanned sheet to pull out.");

            Vec2 grab = stage.CanvasCenterOf(fanId);
            Vec2 drop = grab + new Vec2(250, 130);
            stage.SimulatePress(grab);
            await Task.Delay(80);
            await DragAsync(stage, grab, drop);
            await Task.Delay(400);
            log.Add($"drag-out: {stage.DescribeState()}");
            await CaptureAsync(window, "drag-out");
            stage.SimulateRelease(drop);
            await Task.Delay(500);

            Vec2 looseStart = stage.CanvasCenterOf("sheet-3");
            Vec2 stackCenter = stage.CanvasCenterOf("stack-b");
            stage.SimulatePress(looseStart);
            await Task.Delay(80);
            await DragAsync(stage, looseStart, stackCenter);
            await Task.Delay(400);
            log.Add($"drop-highlight: {stage.DescribeState()}");
            await CaptureAsync(window, "drop-highlight");
            stage.SimulateRelease(stackCenter);
            await Task.Delay(900);
            log.Add($"after-drop: {stage.DescribeState()}");
            await CaptureAsync(window, "after-drop");

            // Extra checks beyond the six required shots: hover lift, pile drag, add sheet, reset.
            Vec2 hoverPoint = stage.CanvasCenterOf("stack-a");
            stage.SimulateMove(hoverPoint, false);
            await Task.Delay(400);
            await CaptureAsync(window, "hover");

            // Press the bare card corner: the fanned sheets would otherwise be pulled out instead.
            Vec2 stackStart = stage.CanvasCornerOf("stack-a", -0.95, -0.95);
            Vec2 stackEnd = stackStart + new Vec2(190, 110);
            stage.SimulatePress(stackStart);
            await Task.Delay(80);
            await DragAsync(stage, stackStart, stackEnd);
            await Task.Delay(300);
            log.Add($"stack-drag: {stage.DescribeState()}");
            await CaptureAsync(window, "stack-drag");
            stage.SimulateRelease(stackEnd);
            await Task.Delay(400);

            stage.SimulateMove(new Vec2(40, 400), false);
            await Task.Delay(200);
            stage.AddSheet();
            await Task.Delay(500);
            log.Add($"add-sheet: {stage.DescribeState()}");
            await CaptureAsync(window, "add-sheet");

            stage.Reset();
            await Task.Delay(500);
            log.Add($"reset: {stage.DescribeState()}");
        }
        catch (Exception error)
        {
            log.Add($"error: {error}");
        }
        finally
        {
            File.WriteAllLines(Path.Combine(OutputDirectory, "stack-proto-state.txt"), log);
            window.Close();
        }
    }

    private static async Task ClickAsync(StackStage stage, Vec2 point)
    {
        stage.SimulatePress(point);
        stage.SimulateMove(point, true);
        await Task.Delay(80);
        stage.SimulateRelease(point);
        await Task.Delay(700);
    }

    private static async Task DragAsync(StackStage stage, Vec2 from, Vec2 to)
    {
        const int steps = 10;
        for (int step = 1; step <= steps; step++)
        {
            stage.SimulateMove(Vec2.Lerp(from, to, step / (double)steps), true);
            await Task.Delay(16);
        }
    }

    private static async Task CaptureAsync(Window window, string name)
    {
        var target = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(target);

        IBuffer pixels = await bitmap.GetPixelsAsync();
        var reader = DataReader.FromBuffer(pixels);
        var bytes = new byte[pixels.Length];
        reader.ReadBytes(bytes);

        using var stream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight,
            96.0,
            96.0,
            bytes);
        await encoder.FlushAsync();

        stream.Seek(0);
        var fileReader = new DataReader(stream.GetInputStreamAt(0));
        await fileReader.LoadAsync((uint)stream.Size);
        var png = new byte[stream.Size];
        fileReader.ReadBytes(png);

        File.WriteAllBytes(Path.Combine(OutputDirectory, $"stack-proto-{name}.png"), png);
    }
}
