using System.Runtime.InteropServices;
using CdUtil.Core.DriveAccess;
using Microsoft.Win32.SafeHandles;

namespace CdUtil.App.Platform;

/// <summary>
/// DeviceIoControl on a handle opened for overlapped I/O. The buffers belong to the request
/// until the driver completes it, so a request that is abandoned while still outstanding stays
/// safe, and the handle stays open underneath it even after it has been disposed.
/// </summary>
internal static class OverlappedIo
{
    // @spec DRIVE-056
    public static Task<DeviceResult<byte[]>> DeviceIoControlAsync(
        SafeFileHandle device, uint code, byte[] input, int outputSize, CancellationToken cancellationToken)
        // On a pool thread because a driver may block inside the call itself.
        => Task.Run(() => SendAsync(device, code, input, outputSize, cancellationToken));

    private static async Task<DeviceResult<byte[]>> SendAsync(
        SafeFileHandle device, uint code, byte[] input, int outputSize, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new DeviceResult<byte[]>(NativeMethods.ErrorOperationAborted, null);
        }

        var held = false;
        var cancelGate = new object();
        var finished = false;
        nint inputMemory = 0, outputMemory = 0, overlapped = 0;
        using var completed = new ManualResetEvent(false);
        try
        {
            device.DangerousAddRef(ref held);
            inputMemory = Marshal.AllocHGlobal(Math.Max(1, input.Length));
            Marshal.Copy(input, 0, inputMemory, input.Length);
            outputMemory = Marshal.AllocHGlobal(Math.Max(1, outputSize));
            overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            Marshal.StructureToPtr(
                new NativeOverlapped { EventHandle = completed.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);

            var request = overlapped;
            var error = 0;
            var returned = 0;
            if (!NativeMethods.DeviceIoControl(device, code, input.Length == 0 ? 0 : inputMemory, input.Length, outputSize == 0 ? 0 : outputMemory, outputSize, out returned, request))
            {
                error = Marshal.GetLastWin32Error();
            }

            if (error == NativeMethods.ErrorIoPending)
            {
                // Registered after the call, so a token already cancelled cancels at once.
                // The cancel is made on a pool thread: with some drives it does not return until the drive
                // answers, and the caller cancelling may be the thread the window runs on.
                using (cancellationToken.Register(() => ThreadPool.QueueUserWorkItem(_ =>
                {
                    lock (cancelGate)
                    {
                        if (!finished)
                        {
                            Cancel(device, request);
                        }
                    }
                })))
                {
                    await WaitAsync(completed).ConfigureAwait(false);
                }

                error = NativeMethods.GetOverlappedResult(device, request, out returned, false) ? 0 : Marshal.GetLastWin32Error();
            }

            // A drive may finish a command it was told to abandon; a cancelled request still fails.
            if (error == 0 && cancellationToken.IsCancellationRequested)
            {
                error = NativeMethods.ErrorOperationAborted;
            }

            if (error != 0)
            {
                return new DeviceResult<byte[]>(error, null);
            }

            var output = new byte[Math.Clamp(returned, 0, outputSize)];
            Marshal.Copy(outputMemory, output, 0, output.Length);
            return new DeviceResult<byte[]>(0, output);
        }
        catch (ObjectDisposedException)
        {
            return new DeviceResult<byte[]>(NativeMethods.ErrorInvalidHandle, null);
        }
        finally
        {
            // No cancel may use the request once its memory is freed.
            lock (cancelGate)
            {
                finished = true;
            }

            Marshal.FreeHGlobal(inputMemory);
            Marshal.FreeHGlobal(outputMemory);
            Marshal.FreeHGlobal(overlapped);
            if (held)
            {
                device.DangerousRelease();
            }
        }
    }

    /// <summary>Cancels one outstanding request on the handle, or all of them when zero.</summary>
    public static void Cancel(SafeFileHandle device, nint overlapped)
    {
        try
        {
            NativeMethods.CancelIoEx(device, overlapped);
        }
        catch (ObjectDisposedException)
        {
            // Closed, so nothing is outstanding.
        }
    }

    private static async Task WaitAsync(WaitHandle handle)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => done.TrySetResult(), null, Timeout.Infinite, true);
        try
        {
            await done.Task.ConfigureAwait(false);
        }
        finally
        {
            registration.Unregister(null);
        }
    }
}
