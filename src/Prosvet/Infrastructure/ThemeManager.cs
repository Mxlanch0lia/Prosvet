using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Prosvet.Infrastructure;

public sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly bool _forced;
    private readonly DispatcherTimer? _timer;

    public bool IsDark { get; private set; }

    public event EventHandler? Changed;

    public ThemeManager(bool? forcedDark = null)
    {
        _forced = forcedDark.HasValue;
        Apply(forcedDark ?? ReadSystemDark());

        if (_forced) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(800),
        };
        _timer.Tick += (_, _) =>
        {
            var dark = ReadSystemDark();
            if (dark != IsDark) Apply(dark);
        };
        _timer.Start();
    }

    public void Apply(bool dark)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var fileName = dark ? "dark.xaml" : "light.xaml";
        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            if (!IsThemeDictionary(dictionaries[i])) continue;
            index = i;
            break;
        }

        var current = index >= 0 ? dictionaries[index].Source?.OriginalString : null;
        if (index >= 0 && current is not null && current.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
        {
            IsDark = dark;
            return;
        }

        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative),
        };
        if (index >= 0) dictionaries[index] = dictionary;
        else dictionaries.Insert(0, dictionary);

        IsDark = dark;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => _timer?.Stop();

    private static bool IsThemeDictionary(ResourceDictionary dictionary)
    {
        var source = dictionary.Source?.OriginalString;
        return source is not null
            && (source.Contains("themes/light.xaml", StringComparison.OrdinalIgnoreCase)
                || source.Contains("themes/dark.xaml", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ReadSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            var value = key?.GetValue("AppsUseLightTheme");
            var light = value is int number ? number != 0 : true;
            return !light;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Error("Theme", e);
            return false;
        }
    }
}
