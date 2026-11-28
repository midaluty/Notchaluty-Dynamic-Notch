using System;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Notch.Core
{
    /// <summary>
    /// Turns Windows Runtime async calls into Tasks so they can be awaited. (The compiler built into
    /// Windows doesn't pick up the usual WinRT await support, so this does it via each call's
    /// Completed callback.)
    /// </summary>
    static class WinRt
    {
        public static Task<T> AsTask<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            op.Completed = (o, status) =>
            {
                if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else if (status == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }

        public static Task AsTask(IAsyncAction op)
        {
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            op.Completed = (o, status) =>
            {
                if (status == AsyncStatus.Completed) tcs.TrySetResult(true);
                else if (status == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }
    }
}
