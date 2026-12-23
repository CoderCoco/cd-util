using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Assistant;

/// <summary>A view Session handed over, and when. Serves ASK-010, ASK-011.</summary>
public sealed record ViewSnapshot(SessionView View, DateTimeOffset At);

/// <summary>Which log lines are wanted. Serves ASK-028.</summary>
public sealed record LogQuery(int Count, string? Containing = null, string? Disc = null);

/// <summary>What a tool call is answered with.</summary>
public sealed record AssistantAnswer(string Text, bool IsError = false);

/// <summary>The names the app and the helper must agree on.</summary>
public static class AssistantNames
{
    public const string Starting = "CD Util is starting. Ask again in a moment.";
    public const string NotRunning = "CD Util is not running.";
    public const string NoAnswer = "CD Util is running but did not answer.";

    /// <summary>The mutex the running app holds, as the app's single-instance claim names it.</summary>
    public const string AppMutex = @"Local\CdUtil.SingleInstance";

    /// <param name="account">The security identifier of the Windows account.</param>
    /// <param name="dataFolder">The app's own data folder, where it was started with one.</param>
    // @spec ASK-030, ASK-031
    public static string Pipe(string account, string? dataFolder) =>
        string.IsNullOrWhiteSpace(dataFolder)
            ? "CdUtil.Ask." + account
            : "CdUtil.Ask." + account + "." + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder)).ToUpperInvariant())), 0, 8);
}
