using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Prosvet.Infrastructure;

public static class Screenshot
{
    public static void Save(Window window, string file)
    {
        if (window.Content is not FrameworkElement content) return;
        content.UpdateLayout();

        var width = Math.Max(1, (int)Math.Round(content.ActualWidth * 2));
        var height = Math.Max(1, (int)Math.Round(content.ActualHeight * 2));
        var bitmap = new RenderTargetBitmap(width, height, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var fullPath = Path.GetFullPath(file);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using var stream = File.Create(fullPath);
        encoder.Save(stream);
    }
}
