using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;

namespace DTXMania.Game.Lib.Offline;

internal static class OfflineMediaProcess
{
    public static ProcessStartInfo ReaderStartInfo(string executable, IEnumerable<string> arguments) =>
        new(executable, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

    public static Process Start(ProcessStartInfo startInfo, string tool, string? noProcessMessage = null)
    {
        var message = $"Unable to start {tool} '{startInfo.FileName}'";
        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"{message}: {ex.Message}", ex);
        }

        return process ?? throw new InvalidOperationException(noProcessMessage ?? $"{message}.");
    }

    public static void TryKill(Process? process)
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // A failed tree kill can aggregate errors from descendants. Keep the original failure.
        }
    }

    public static string ErrorTail(string stderr)
    {
        const int maximumLength = 2_000;
        var trimmed = stderr.Trim();
        return trimmed.Length <= maximumLength ? trimmed : trimmed[^maximumLength..];
    }
}
