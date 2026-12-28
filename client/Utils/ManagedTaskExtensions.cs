using System.Threading;
using System.Threading.Tasks;
using SPTushonka.Reflection.Il2Cpp;

namespace pitTeam.Utils
{
    internal readonly struct UnityThread : System.Runtime.CompilerServices.INotifyCompletion
    {
        public UnityThread GetAwaiter() => this;
        public bool IsCompleted => MainThread.IsCurrent;
        public void OnCompleted(System.Action continuation) => MainThread.Post(continuation);
        public void GetResult() => MainThread.VerifyAccess();
    }

    internal static class ManagedTaskExtensions
    {
        internal static Il2CppSystem.Threading.Tasks.Task<T> AsNative<T>(this Task<T> task)
        {
            var completion = new Il2CppSystem.Threading.Tasks.TaskCompletionSource<T>();
            CompleteAsync().HandleExceptions();
            return completion.Task;

            async Task CompleteAsync()
            {
                try
                {
                    T result = await task;
                    using var attachment = MainThread.AttachToIl2Cpp();
                    completion.TrySetResult(result);
                }
                catch (System.OperationCanceledException)
                {
                    using var attachment = MainThread.AttachToIl2Cpp();
                    completion.TrySetCanceled();
                }
                catch (System.Exception exception)
                {
                    using var attachment = MainThread.AttachToIl2Cpp();
                    completion.TrySetException(new Il2CppSystem.Exception(exception.ToString()));
                }
            }
        }

        internal static void HandleExceptions(this Task task)
        {
            _ = task.ContinueWith(
                faulted => pitFireTeam.Log.LogError(faulted.Exception),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
