using System.Runtime.InteropServices;
using CdUtil.Core.DriveAccess;

namespace CdUtil.App.Platform;

/// <summary>
/// File-system calls have no overlapped form, so each runs on a thread of its own. Cancelling
/// completes the request at once and then interrupts the thread's call with CancelSynchronousIo.
/// </summary>
public static class BlockingIo
{
    private const uint ThreadTerminate = 0x0001;

    // @spec DRIVE-056
    public static Task<DeviceResult<T>> RunAsync<T>(Func<DeviceResult<T>> work, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromResult(new DeviceResult<T>(NativeMethods.ErrorOperationAborted, default));
        }

        var done = new TaskCompletionSource<DeviceResult<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new object();
        uint threadId = 0;
        var thread = new Thread(() =>
        {
            NativeMethods.SuppressErrorDialogs();
            lock (gate)
            {
                threadId = NativeMethods.GetCurrentThreadId();
            }

            try
            {
                done.TrySetResult(work());
            }
            catch (Exception error)
            {
                done.TrySetException(error);
            }
            finally
            {
                lock (gate)
                {
                    threadId = 0;
                }
            }
        })
        { IsBackground = true, Name = "Volume I/O" };
        thread.Start();

        var registration = cancellationToken.Register(() =>
        {
            done.TrySetResult(new DeviceResult<T>(NativeMethods.ErrorOperationAborted, default));

            // On a pool thread: cancelling may not return until the drive answers.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (gate)
                {
                    if (threadId == 0)
                    {
                        return;
                    }

                    using var handle = NativeMethods.OpenThread(ThreadTerminate, false, threadId);
                    if (!handle.IsInvalid)
                    {
                        NativeMethods.CancelSynchronousIo(handle);
                    }
                }
            });
        });
        _ = done.Task.ContinueWith(_ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return done.Task;
    }
}
