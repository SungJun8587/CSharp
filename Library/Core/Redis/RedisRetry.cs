using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Core.Util;

namespace Core.Redis;

public enum RedisRetrySafety { Never, Idempotent, Deduplicated }

/// <summary>Retries require explicit opt-in. Deduplicated requires caller-provided atomic server-side deduplication.</summary>
public static class RedisRetry
{
    public static void SendCommandWithRetry(IRedisCommandSender sender, JobQueue? jobQueue, Action<int, Action>? scheduleDelayed,
        IReadOnlyList<string> args, int maxRetry, int retryDelayMs, RedisCallback? onResult,
        RedisRetrySafety safety = RedisRetrySafety.Never, CancellationToken cancellationToken = default, int timeoutMs = 30000)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (timeoutMs <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
        if (!Enum.IsDefined(safety)) throw new ArgumentOutOfRangeException(nameof(safety));
        var snapshot = RedisHelper.SnapshotArgs(args);
        _ = RunAsync();

        async Task RunAsync()
        {
            RedisValue result;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeoutMs);
            CancellationToken ct = deadline.Token;
            try
            {
                int remaining = safety == RedisRetrySafety.Never ? 0 : Math.Max(0, maxRetry);
                int attempt = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var response = new TaskCompletionSource<RedisValue>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Send()
                    {
                        if (ct.IsCancellationRequested) { response.TrySetCanceled(ct); return; }
                        try
                        {
                            if (!sender.SendCommand(snapshot, v => response.TrySetResult(v)))
                                response.TrySetResult(RedisHelper.MakeError(RedisConst.ErrSendRejected));
                        }
                        catch (Exception ex) { response.TrySetException(ex); }
                    }
                    if (attempt == 0) Send();
                    else if (jobQueue != null)
                    {
                        if (!jobQueue.Push(Send)) response.TrySetResult(RedisHelper.MakeError(RedisConst.ErrSendRejected));
                    }
                    else Send();
                    result = await response.Task.WaitAsync(ct).ConfigureAwait(false);
                    if (remaining == 0 || !RedisHelper.IsConnectionError(result)) break;
                    --remaining;
                    ++attempt;
                    long backoffMs = retryDelayMs <= 0 ? 0 : BackoffState.ComputeDelayMs(attempt, retryDelayMs, (long)retryDelayMs * 4, 2, retryDelayMs / 4);
                    int delay = (int)Math.Min(int.MaxValue, backoffMs);
                    if (delay > 0 && scheduleDelayed != null)
                    {
                        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        scheduleDelayed(delay, () => ready.TrySetResult(true));
                        await ready.Task.WaitAsync(ct).ConfigureAwait(false);
                    }
                    else if (delay > 0) await Task.Delay(delay, ct).ConfigureAwait(false);
                    else await Task.Yield();
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                result = RedisHelper.MakeError(cancellationToken.IsCancellationRequested ? "RETRY_CANCELED" : "RETRY_TIMEOUT");
            }
            catch (Exception ex)
            {
                LogManager.Error("RedisRetry failed: {0}", ex.Message);
                result = RedisHelper.MakeError("RETRY_FAILED");
            }
            try { onResult?.Invoke(result); }
            catch (Exception ex) { LogManager.Error("RedisRetry callback failed: {0}", ex.Message); }
        }
    }
}
