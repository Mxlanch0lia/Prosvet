using System.Windows;

namespace Prosvet.Infrastructure;

public interface IClipboard
{
    void SetText(string text);
}

public sealed class WpfClipboard : IClipboard
{
    public void SetText(string text) => Clipboard.SetText(text);
}
