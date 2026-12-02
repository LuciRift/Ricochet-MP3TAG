using System.Diagnostics;
using Microsoft.Win32;
using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Core.Tags;

namespace Ricochet.Mp3Tag.Services;

/// <summary>
/// The Explorer context menu ("Ricochet MP3TAG" on folders and audio
/// files), written under HKCU so it needs no administrator rights.
/// </summary>
public static class ExplorerIntegration
{
    private const string Verb = "RicochetMP3TAG";

    private static IEnumerable<string> Keys()
    {
        yield return @"Software\Classes\Directory\shell\" + Verb;
        yield return @"Software\Classes\Directory\Background\shell\" + Verb;
        foreach (var ext in Formats.Extensions)
        {
            yield return $@"Software\Classes\SystemFileAssociations\.{ext}\shell\{Verb}";
        }
    }

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Directory\shell\" + Verb);
        return key is not null;
    }

    public static void Enable(string exe)
    {
        foreach (var path in Keys())
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue(string.Empty, "Open with Ricochet MP3TAG");
            key.SetValue("Icon", $"\"{exe}\",0");
            using var command = key.CreateSubKey("command");
            var target = path.Contains(@"\Background\", StringComparison.Ordinal) ? "%V" : "%1";
            command.SetValue(string.Empty, $"\"{exe}\" /fp:\"{target}\"");
        }
    }

    public static void Disable()
    {
        foreach (var path in Keys())
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                AppLog.Write("Could not remove " + path + ": " + error.Message);
            }
        }
    }
}

/// <summary>Starts other programs: the player, user tools, Explorer.</summary>
public static class Launcher
{
    public static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Write("Could not open " + path + ": " + error.Message);
        }
    }

    public static void ShowInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            AppLog.Write("Could not open Explorer: " + error.Message);
        }
    }

    /// <summary>Writes a temporary playlist and opens it, so the default
    /// player gets every selected file in order.</summary>
    public static void Play(IReadOnlyList<AudioFile> files)
    {
        if (files.Count == 0) return;
        if (files.Count == 1)
        {
            Open(files[0].Path);
            return;
        }
        var path = Path.Combine(Path.GetTempPath(), "ricochet-mp3tag-play.m3u8");
        File.WriteAllLines(path, ["#EXTM3U", .. files.Select(f => f.Path)], new System.Text.UTF8Encoding(false));
        Open(path);
    }

    /// <summary>Runs a user tool on files, once each or once for all.</summary>
    public static int RunTool(ToolDef tool, IReadOnlyList<AudioFile> files)
    {
        if (string.IsNullOrWhiteSpace(tool.Path) || files.Count == 0) return 0;
        var runs = 0;
        if (tool.ForAllFiles)
        {
            var args = string.Join(' ', files.Select(f => Script.Run(tool.Parameters, new ScriptContext(f))));
            Start(tool.Path, args);
            return 1;
        }
        foreach (var file in files)
        {
            Start(tool.Path, Script.Run(tool.Parameters, new ScriptContext(file)));
            runs++;
        }
        return runs;
    }

    private static void Start(string exe, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"Could not start {exe}: {error.Message}");
        }
    }
}
