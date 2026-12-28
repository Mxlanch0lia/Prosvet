using System.Reflection;

namespace Prosvet.Core;

/// <summary>The one place that holds the product name.</summary>
public static class AppInfo
{
    public const string Name = "Просвет";

    /// <summary>ASCII id for folders, the scheduled task and the mutex.</summary>
    public const string Id = "Prosvet";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "0.0.0";
}
