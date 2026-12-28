namespace Prosvet.Zapret;

internal static class Targets
{
    public static readonly string[] YouTube =
    [
        "https://www.youtube.com",
        "https://i.ytimg.com",
        "https://redirector.googlevideo.com",
    ];

    public static readonly string[] Discord =
    [
        "https://discord.com",
        "https://gateway.discord.gg",
        "https://cdn.discordapp.com",
        "https://updates.discord.com",
    ];

    public static readonly string[] Telegram =
    [
        "https://telegram.org",
        "https://web.telegram.org",
    ];

    public static readonly string[] Probe = [.. YouTube, .. Discord];
}
