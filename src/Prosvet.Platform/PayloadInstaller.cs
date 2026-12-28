using System.Text.Json;
using Prosvet.Core;

namespace Prosvet.Platform;

public sealed class PayloadInstaller : IPayloadInstaller
{
    private const string DamagedMessage =
        "Встроенные файлы программы повреждены или отсутствуют. Скачайте установщик заново и установите программу ещё раз.";

    // Antivirus programs like to remove these. Their absence makes a folder with a valid marker useless.
    private static readonly string[] ZapretFiles =
        [@"bin\winws2.exe", @"bin\WinDivert64.sys", @"bin\WinDivert.dll", @"bin\cygwin1.dll"];
    private static readonly string[] TelegramFiles = ["python.exe"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly AppPaths _paths;
    private readonly string _bundledPayload;

    public PayloadInstaller(AppPaths paths, string bundledPayload)
    {
        _paths = paths;
        _bundledPayload = bundledPayload;
    }

    public Task EnsureAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var versions = ReadVersions();
        var zapretBundle = Path.Combine(_bundledPayload, "zapret");
        var telegramBundle = Path.Combine(_bundledPayload, "telegram");
        if (!Directory.Exists(zapretBundle) || !Directory.Exists(telegramBundle))
            throw new UserFacingException(DamagedMessage);

        try
        {
            InstallIfNeeded(_paths.Zapret, zapretBundle, versions.Zapret, ZapretFiles, preserveUserLists: true, ct);
            InstallIfNeeded(_paths.Telegram, telegramBundle, versions.Telegram, TelegramFiles, preserveUserLists: false, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException(
                "Не удалось установить встроенные файлы программы. Перезапустите программу; если ошибка повторится, скачайте её заново.",
                e);
        }
        return Task.CompletedTask;
    }

    private (string Zapret, string Telegram) ReadVersions()
    {
        if (!Directory.Exists(_bundledPayload))
            throw new UserFacingException(DamagedMessage);
        var file = Path.Combine(_bundledPayload, "versions.json");
        if (!File.Exists(file))
            throw new UserFacingException(DamagedMessage);
        BundledVersions? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<BundledVersions>(File.ReadAllText(file), JsonOptions);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException(DamagedMessage, e);
        }
        if (parsed is null || !IsVersion(parsed.Zapret) || !IsVersion(parsed.Telegram))
            throw new UserFacingException(DamagedMessage);
        return (parsed.Zapret!.Trim(), parsed.Telegram!.Trim());
    }

    private static bool IsVersion(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Version.TryParse(value.Trim(), out _);

    private static void InstallIfNeeded(string target, string bundle, string bundleVersion,
        string[] requiredFiles, bool preserveUserLists,
        CancellationToken ct)
    {
        FolderSwap.Recover(target);
        var installedRaw = ReadMarker(target);
        if (Directory.Exists(target) && installedRaw is not null &&
            Version.TryParse(installedRaw, out var installed) &&
            Version.TryParse(bundleVersion, out var wanted) &&
            installed.CompareTo(wanted) >= 0 &&
            (HasAll(target, requiredFiles) || !HasAll(bundle, requiredFiles)))
        {
            return;
        }

        var staging = FolderSwap.CreateStaging(target);
        try
        {
            FileTree.CopyDirectory(bundle, staging, ct);
            File.WriteAllText(Path.Combine(staging, FolderSwap.VersionMarker), bundleVersion);
            ct.ThrowIfCancellationRequested();
            FolderSwap.Commit(target, preserveUserLists);
        }
        catch
        {
            TryDeleteStaging(staging);
            throw;
        }
    }

    private static bool HasAll(string folder, string[] files) =>
        files.All(file => File.Exists(Path.Combine(folder, file)));

    private static string? ReadMarker(string target)
    {
        var marker = Path.Combine(target, FolderSwap.VersionMarker);
        if (!File.Exists(marker)) return null;
        var text = File.ReadAllText(marker).Trim();
        return text.Length == 0 ? null : text;
    }

    private static void TryDeleteStaging(string staging)
    {
        try
        {
            FolderSwap.DeleteDirectory(staging);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover staging folder is removed by FolderSwap.Recover on the next run.
        }
    }

    private sealed record BundledVersions(string? Zapret, string? Telegram);
}
