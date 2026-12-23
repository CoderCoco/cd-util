using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace CdUtil.App.Platform;

/// <summary>
/// The app's end of the pipe an assistant's helper asks over: one connection at a time, one
/// question and one answer each, on a thread of below-normal priority. Only the account that
/// runs the app may connect, and nobody over the network.
/// </summary>
// @spec ASK-013, ASK-030, ASK-032, ASK-033, ASK-034, ASK-035
public sealed class AssistantPipe : IDisposable
{
    private const int LongestQuestion = 64 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<string, string> _answer;
    private readonly Action<string> _log;
    private readonly TimeSpan _patience;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread? _thread;

    public AssistantPipe(string name, Func<string, string> answer, Action<string> log, TimeSpan? patience = null)
    {
        _answer = answer;
        _log = log;
        _patience = patience ?? TimeSpan.FromSeconds(5);

        NamedPipeServerStream pipe;
        try
        {
            pipe = Make(name);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log("Assistants cannot ask: the pipe could not be made: " + error.Message);
            return;
        }

        _thread = new Thread(() => Serve(pipe)) { IsBackground = true, Name = "Assistant", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(1));
    }

    private static NamedPipeServerStream Make(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var account = identity.User!;
        var security = new PipeSecurity();
        security.SetOwner(account);
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(account, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    private void Serve(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    pipe.WaitForConnectionAsync(_stop.Token).GetAwaiter().GetResult();
                    Converse(pipe);
                }
                catch (OperationCanceledException)
                {
                    // Closing, or a connection that took too long.
                }
                catch (IOException)
                {
                    // The other end went away.
                }
                catch (Exception error)
                {
                    _log("A question from an assistant could not be answered: " + error);
                }

                try
                {
                    if (pipe.IsConnected)
                    {
                        pipe.Disconnect();
                    }
                }
                catch (Exception error) when (error is IOException or InvalidOperationException)
                {
                    // Already disconnected.
                }
            }
        }
    }

    private void Converse(NamedPipeServerStream pipe)
    {
        if (Question(pipe) is not { } question)
        {
            return;
        }

        var reply = Utf8.GetBytes(Answer(question) + "\n");
        using var patience = Patience();
        pipe.WriteAsync(reply, patience.Token).AsTask().GetAwaiter().GetResult();

        // Disconnecting drops what has not been read, so the asker is waited for to close.
        pipe.ReadAsync(new byte[1], patience.Token).AsTask().GetAwaiter().GetResult();
    }

    // @spec ASK-014
    private string Answer(string question)
    {
        try
        {
            return _answer(question);
        }
        catch (Exception error)
        {
            _log("A question from an assistant could not be answered: " + error);
            return new JsonObject { ["text"] = "CD Util could not answer: " + error.Message, ["isError"] = true }.ToJsonString();
        }
    }

    /// <summary>The line the asker sent; null where it sent none that will do.</summary>
    private string? Question(NamedPipeServerStream pipe)
    {
        using var patience = Patience();
        var received = new MemoryStream();
        var buffer = new byte[4096];
        while (received.Length <= LongestQuestion)
        {
            var read = pipe.ReadAsync(buffer, patience.Token).AsTask().GetAwaiter().GetResult();
            if (read == 0)
            {
                return null;
            }

            var end = Array.IndexOf(buffer, (byte)'\n', 0, read);
            received.Write(buffer, 0, end < 0 ? read : end);
            if (end >= 0)
            {
                return received.Length <= LongestQuestion ? Utf8.GetString(received.ToArray()) : null;
            }
        }

        return null;
    }

    private CancellationTokenSource Patience()
    {
        var patience = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        patience.CancelAfter(_patience);
        return patience;
    }
}
