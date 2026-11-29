using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Plays MP3 bytes (the songs of SC4Radio-Station <c>.sc4radio</c> packs) from a temp file,
/// with whatever each OS already has, like <see cref="WavPlayer"/>:
/// <list type="bullet">
/// <item><b>Windows</b>: the Media Control Interface (<c>winmm.dll</c> <c>mciSendString</c>,
/// device type <c>mpegvideo</c>), which decodes MP3 out of the box.</item>
/// <item><b>macOS</b>: <c>afplay</c>.</item>
/// <item><b>Linux</b>: <c>ffplay</c>, <c>mpg123</c>, <c>mpv</c> or <c>cvlc</c>, the first one installed.</item>
/// </list>
/// </summary>
public static class Mp3Player
{
    private const string Alias = "sc4modsuite_mp3";

    [SupportedOSPlatform("windows")]
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr callback);

    private static readonly (string Exe, string[] Args)[] LinuxPlayers =
    {
        ("ffplay", new[] { "-nodisp", "-autoexit", "-loglevel", "quiet" }),
        ("mpg123", new[] { "-q" }),
        ("mpv", new[] { "--no-video", "--really-quiet" }),
        ("cvlc", new[] { "--play-and-exit", "--quiet" }),
    };

    private static Process? _process;
    private static string? _tempFile;
    private static bool _mciOpen;

    public static bool Play(byte[] mp3Data)
    {
        Stop();

        try
        {
            _tempFile = Path.Combine(Path.GetTempPath(), $"sc4modsuite_{Guid.NewGuid():N}.mp3");
            File.WriteAllBytes(_tempFile, mp3Data);
        }
        catch
        {
            _tempFile = null;
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            if (mciSendString($"open \"{_tempFile}\" type mpegvideo alias {Alias}", null, 0, IntPtr.Zero) != 0)
            {
                Cleanup();
                return false;
            }

            _mciOpen = true;
            if (mciSendString($"play {Alias}", null, 0, IntPtr.Zero) == 0)
            {
                return true;
            }

            Stop();
            return false;
        }

        var candidates = OperatingSystem.IsMacOS()
            ? new[] { ("afplay", Array.Empty<string>()) }
            : OperatingSystem.IsLinux() ? LinuxPlayers : Array.Empty<(string, string[])>();

        foreach (var (exe, args) in candidates)
        {
            if (TryStart(exe, args, _tempFile))
            {
                return true;
            }
        }

        Cleanup();
        return false;
    }

    public static void Stop()
    {
        if (_mciOpen && OperatingSystem.IsWindows())
        {
            mciSendString($"close {Alias}", null, 0, IntPtr.Zero);
            _mciOpen = false;
        }

        try
        {
            if (_process is { HasExited: false } process)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Already exited.
        }

        _process = null;
        Cleanup();
    }

    private static bool TryStart(string exe, string[] args, string file)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in args)
            {
                info.ArgumentList.Add(arg);
            }

            info.ArgumentList.Add(file);
            _process = Process.Start(info);
            return _process is not null;
        }
        catch
        {
            return false;
        }
    }

    private static void Cleanup()
    {
        var path = _tempFile;
        _tempFile = null;
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
            // A temp file still open by a player is left for TempFileCleaner.
        }
    }
}
