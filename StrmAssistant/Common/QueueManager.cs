using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Logging;
using StrmAssistant.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static StrmAssistant.Options.TaskConcurrencyOptions;
using static StrmAssistant.Options.MediaInfoExtractOptions;
using static StrmAssistant.Options.Utility;

namespace StrmAssistant.Common
{
    public static class QueueManager
    {
        private static readonly ILogger Logger;
        private static DateTime _mediaInfoProcessLastRunTime = DateTime.MinValue;
        private static DateTime _episodeRefreshProcessLastRunTime = DateTime.MinValue;
        private static readonly TimeSpan ThrottleInterval = TimeSpan.FromSeconds(30);

        /// <summary>
        /// 批处理中 task 列表的剔除阈值：超过该数量就把已完成的 task 移除，
        /// 否则闭包捕获的 BaseItem 会一直活到 Task.WhenAll 返回，大批量刮削时 RSS 持续上涨。
        /// </summary>
        private const int TaskPruneThreshold = 100;

        /// <summary>
        /// 批内触发内存归还的间隔（每处理这么多条触发一次，实际是否执行由 MemoryCleaner 自身节流决定）。
        /// </summary>
        private const int MidBatchCleanupInterval = 500;

        private static readonly Random Random = new Random();
        private static readonly object ConcurrencySettingsLock = new object();
        private static readonly object MediaInfoStartLock = new object();
        private static int _currentMasterMaxConcurrentCount;
        private static int _currentTier2MaxConcurrentCount;

        public static CancellationTokenSource MediaInfoTokenSource;
        public static CancellationTokenSource EpisodeRefreshTokenSource;
        public static AdjustableSemaphore MasterSemaphore;
        public static AdjustableSemaphore Tier2Semaphore;
        public static ConcurrentQueue<BaseItem> MediaInfoExtractItemQueue = new ConcurrentQueue<BaseItem>();
        public static ConcurrentQueue<Episode> EpisodeRefreshItemQueue = new ConcurrentQueue<Episode>(); 
        public static Task MediaInfoProcessTask;
        public static Task EpisodeRefreshProcessTask;

        public static bool IsMediaInfoProcessTaskRunning { get; private set; }
        public static bool IsEpisodeRefreshProcessTaskRunning { get; private set; }

        static QueueManager()
        {
            Logger = Plugin.Instance.Logger;
            _currentMasterMaxConcurrentCount = Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.MaxConcurrentCount;
            _currentTier2MaxConcurrentCount = Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.Tier2MaxConcurrentCount;

            MasterSemaphore = new AdjustableSemaphore(_currentMasterMaxConcurrentCount);
            Tier2Semaphore = new AdjustableSemaphore(_currentTier2MaxConcurrentCount);
        }

        public static void Initialize()
        {
            StartMediaInfoProcessing(clearQueue: true);

            if (EpisodeRefreshProcessTask is null)
            {
                EpisodeRefreshItemQueue.Clear();
                EpisodeRefreshProcessTask = EpisodeRefresh_ProcessItemQueueAsync()
                    .ContinueWith(task =>
                    {
                        if (task.IsFaulted)
                        {
                            Logger.Debug(
                                $"(Trace) EpisodeRefresh_ProcessItemQueueAsync terminated unexpectedly. Exception: {task.Exception?.Flatten()}");
                        }
                        else if (task.IsCanceled)
                        {
                            Logger.Debug("(Trace) EpisodeRefresh_ProcessItemQueueAsync was canceled.");
                        }
                        else
                        {
                            Logger.Debug("(Trace) EpisodeRefresh_ProcessItemQueueAsync completed successfully.");
                        }

                        EpisodeRefreshProcessTask = null;
                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        /// <summary>按需入队后确保媒体信息队列在跑；不清空已有队列。</summary>
        public static void EnsureMediaInfoProcessing() => StartMediaInfoProcessing();

        private static void StartMediaInfoProcessing(bool clearQueue = false)
        {
            lock (MediaInfoStartLock)
            {
                if (MediaInfoProcessTask is not null) return;
                if (clearQueue) MediaInfoExtractItemQueue.Clear();

                MediaInfoProcessTask = MediaInfo_ProcessItemQueueAsync()
                    .ContinueWith(task =>
                    {
                        if (task.IsFaulted)
                        {
                            Logger.Debug(
                                $"(Trace) MediaInfo_ProcessItemQueueAsync terminated unexpectedly. Exception: {task.Exception?.Flatten()}");
                        }
                        else if (task.IsCanceled)
                        {
                            Logger.Debug("(Trace) MediaInfo_ProcessItemQueueAsync was canceled.");
                        }
                        else
                        {
                            Logger.Debug("(Trace) MediaInfo_ProcessItemQueueAsync completed successfully.");
                        }

                        MediaInfoProcessTask = null;
                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        public static void UpdateMasterSemaphore(int maxConcurrentCount)
        {
            lock (ConcurrencySettingsLock)
            {
                MasterSemaphore.Resize(maxConcurrentCount);
                _currentMasterMaxConcurrentCount = maxConcurrentCount;
            }
        }

        public static void UpdateTier2Semaphore(int maxConcurrentCount)
        {
            lock (ConcurrencySettingsLock)
            {
                Tier2Semaphore.Resize(maxConcurrentCount);
                _currentTier2MaxConcurrentCount = maxConcurrentCount;
            }
        }

        /// <summary>
        /// 追更最小等待：入库不足设定时间的条目重新入队，下个节流周期再试，
        /// 避免在初始刮削完成前就跑媒体信息提取/声纹/刷新。
        ///
        /// 粒度是**秒**。容差固定 1 秒：旧实现留 5 秒容差，在秒级设置下会把
        /// 5 秒以内的设置完全吃掉（等于设了没用）。
        /// </summary>
        private static List<T> FilterByCatchupMinWait<T>(List<T> items, Action<T> requeue) where T : BaseItem
        {
            var minWaitSeconds = Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency
                .EffectiveCatchupMinWaitSeconds;

            if (minWaitSeconds <= 0 || items.Count == 0) return items;

            var minWait = TimeSpan.FromSeconds(minWaitSeconds);
            var tolerance = TimeSpan.FromSeconds(1);
            var ready = new List<T>();

            foreach (var item in items)
            {
                if (MediaInfoPrefetch.IsOnDemand(item.InternalId))
                {
                    ready.Add(item);
                    continue;
                }

                var wait = minWait - (DateTime.UtcNow - item.DateCreated);

                if (wait > tolerance) requeue(item);
                else ready.Add(item);
            }

            if (ready.Count < items.Count)
            {
                Logger.Info(
                    $"Catchup - {items.Count - ready.Count} item(s) within min wait time ({minWaitSeconds} s), deferred");
            }

            return ready;
        }

        public static async Task MediaInfo_ProcessItemQueueAsync()
        {
            Logger.Info("MediaInfo - ProcessItemQueueAsync Started");

            MediaInfoTokenSource = new CancellationTokenSource();
            var cancellationToken = MediaInfoTokenSource.Token;

            var dequeueItems = new List<BaseItem>();
            var deferredItems = new List<BaseItem>();
            var tasks = new List<Task>();

            while (!cancellationToken.IsCancellationRequested)
            {
                var timeSinceLastRun = DateTime.UtcNow - _mediaInfoProcessLastRunTime;
                var remainingTime = ThrottleInterval - timeSinceLastRun;
                if (remainingTime > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(remainingTime, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }

                if (!MediaInfoExtractItemQueue.IsEmpty)
                {
                    var maxConcurrentCount = Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.MaxConcurrentCount;
                    var currentQueueCount = MediaInfoExtractItemQueue.Count;
                    
                    dequeueItems.Clear();
                    deferredItems.Clear();

                    while (MediaInfoExtractItemQueue.TryDequeue(out var dequeueItem))
                    {
                        var library = dequeueItem.GetTopParent();
                        var progress = library?.GetRefreshProgress();

                        if (currentQueueCount < maxConcurrentCount && progress.HasValue)
                        {
                            deferredItems.Add(dequeueItem);
                        }
                        else
                        {
                            dequeueItems.Add(dequeueItem);
                        }
                    }

                    Logger.Info("MediaInfoExtract - Clear Item Queue Started");

                    var dedupQueueItems =
                        dequeueItems.GroupBy(i => i.InternalId).Select(g => g.First()).ToList();
                    var mediaInfoItems = FilterByCatchupMinWait(
                        Plugin.LibraryApi.FetchExtractQueueItems(dedupQueueItems),
                        i => MediaInfoExtractItemQueue.Enqueue(i));

                    if (mediaInfoItems.Count > 0)
                    {
                        Logger.Info("Master Max Concurrent Count: " + maxConcurrentCount);
                        var cooldownSeconds = maxConcurrentCount == 1
                            ? Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.CooldownDurationSeconds
                            : (int?)null;
                        if (cooldownSeconds.HasValue)
                            Logger.Info("Cooldown Duration Seconds: " + cooldownSeconds.Value);
                        Logger.Info("Tier2 Max Concurrent Count: " +
                                    Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.Tier2MaxConcurrentCount);

                        IsMediaInfoProcessTaskRunning = true;

                        foreach (var item in mediaInfoItems)
                        {
                            var taskItem = item;

                            try
                            {
                                await MasterSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                            }
                            catch
                            {
                                break;
                            }

                            if (cancellationToken.IsCancellationRequested)
                            {
                                MasterSemaphore.Release();
                                Logger.Info("MediaInfoExtract - Item Cancelled: " + taskItem.Name + " - " +
                                            taskItem.Path);
                                break;
                            }

                            var task = Task.Run(async () =>
                            {
                                bool? result = null;

                                try
                                {
                                    // 取消判断必须放在 delegate 内部：
                                    // Task.Run 若带一个已取消的令牌，delegate 可能完全不执行，
                                    // 其 finally 随之消失 → 许可永久丢失（容量为 1 时后续任务全部卡住）。
                                    if (cancellationToken.IsCancellationRequested) return;
                                    if (cancellationToken.IsCancellationRequested)
                                    {
                                        Logger.Info("MediaInfoExtract - Item cancelled: " + taskItem.Name + " - " +
                                                    taskItem.Path);
                                        return;
                                    }

                                    result = await Plugin.LibraryApi
                                        .OrchestrateMediaInfoProcessAsync(taskItem, "MediaInfoExtract Catchup",
                                            cancellationToken).ConfigureAwait(false);

                                    if (result is null)
                                    {
                                        Logger.Info("MediaInfoExtract - Item skipped or non-existent: " + taskItem.Name + " - " +
                                                    taskItem.Path);
                                        MediaInfoRetryQueue.RecordFailure(taskItem.InternalId, "skipped or non-existent");
                                        return;
                                    }

                                    Logger.Info("MediaInfoExtract - Item processed: " + taskItem.Name + " - " +
                                                taskItem.Path);
                                    MediaInfoRetryQueue.RecordSuccess(taskItem.InternalId);
                                }
                                catch (OperationCanceledException)
                                {
                                    Logger.Info("MediaInfoExtract - Item cancelled: " + taskItem.Name + " - " +
                                                taskItem.Path);
                                }
                                catch (Exception e)
                                {
                                    Logger.Error("MediaInfoExtract - Item failed: " + taskItem.Name + " - " +
                                                 taskItem.Path);
                                    Logger.Error(e.Message);
                                    Logger.Debug(e.StackTrace);
                                    MediaInfoRetryQueue.RecordFailure(taskItem.InternalId, e.Message);
                                }
                                finally
                                {
                                    if (result is true && cooldownSeconds.HasValue)
                                    {
                                        try
                                        {
                                            await Task.Delay(cooldownSeconds.Value * 1000, cancellationToken)
                                                .ConfigureAwait(false);
                                        }
                                        catch
                                        {
                                            // ignored
                                        }
                                    }

                                    MasterSemaphore.Release();
                                }
                            }, CancellationToken.None);   // 不用取消令牌调度：delegate 必须执行才能释放许可
                            tasks.Add(task);

                            // 周期性剔除已完成的 task，释放闭包捕获的 BaseItem 引用，
                            // 避免大批量刮削期间整批引用堆积导致 RSS 持续上涨
                            if (tasks.Count >= TaskPruneThreshold)
                            {
                                tasks.RemoveAll(t => t.IsCompleted);
                            }

                            // 中段尝试一次内存归还（受 MemoryCleaner 自身节流约束，不会过频）
                            if (tasks.Count > 0 && tasks.Count % MidBatchCleanupInterval == 0)
                            {
                                MemoryCleaner.RequestCleanup("MediaInfoExtract Mid-Batch");
                            }
                        }

                        await Task.WhenAll(tasks).ConfigureAwait(false);
                        tasks.Clear();

                        // 显式释放本批所有元素，下一批之前不再钉住引用
                        mediaInfoItems.Clear();
                        dedupQueueItems.Clear();

                        IsMediaInfoProcessTaskRunning = false;

                        // 一批刮削完成后，触发一次内存归还
                        MemoryCleaner.RequestCleanup("MediaInfoExtract Batch");
                    }

                    Logger.Info("MediaInfoExtract - Clear Item Queue Stopped");
                }

                if (deferredItems.Count > 0)
                {
                    Logger.Info("MediaInfoExtract - Enqueue Deferred Count: " + deferredItems.Count);
                        
                    foreach (var item in deferredItems)
                    {
                        MediaInfoExtractItemQueue.Enqueue(item);
                    }
                }

                _mediaInfoProcessLastRunTime = DateTime.UtcNow;
            }

            if (MediaInfoExtractItemQueue.IsEmpty)
            {
                Logger.Info("MediaInfo - ProcessItemQueueAsync Stopped");
            }
            else
            {
                Logger.Info("MediaInfo - ProcessItemQueueAsync Cancelled");
            }
        }

        public static async Task EpisodeRefresh_ProcessItemQueueAsync()
        {
            Logger.Info("EpisodeRefresh - ProcessItemQueueAsync Started");

            EpisodeRefreshTokenSource = new CancellationTokenSource();
            var cancellationToken = EpisodeRefreshTokenSource.Token;

            var dequeueItems = new List<Episode>();
            var tasks = new List<Task>();

            while (!cancellationToken.IsCancellationRequested)
            {
                var timeSinceLastRun = DateTime.UtcNow - _episodeRefreshProcessLastRunTime;
                var remainingTime = ThrottleInterval - timeSinceLastRun;
                if (remainingTime > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(remainingTime, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }

                if (!EpisodeRefreshItemQueue.IsEmpty)
                {
                    dequeueItems.Clear();

                    while (EpisodeRefreshItemQueue.TryDequeue(out var dequeueItem))
                    {
                        dequeueItems.Add(dequeueItem);
                    }

                    Logger.Info("EpisodeRefresh - Clear Item Queue Started");


                    var itemsToRefresh = FilterByCatchupMinWait(
                        Plugin.LibraryApi.FetchEpisodeRefreshQueueItems(dequeueItems),
                        i => EpisodeRefreshItemQueue.Enqueue(i));

                    if (itemsToRefresh.Count > 0)
                    {
                        var tier2MaxConcurrentCount = Plugin.Instance.MainOptionsStore.GetOptions().TaskConcurrency.Tier2MaxConcurrentCount;
                        Logger.Info("Tier2 Max Concurrent Count: " + tier2MaxConcurrentCount);

                        IsEpisodeRefreshProcessTaskRunning = true;

                        foreach (var item in itemsToRefresh)
                        {
                            var taskItem = item;

                            try
                            {
                                await Tier2Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                            }
                            catch
                            {
                                break;
                            }

                            if (cancellationToken.IsCancellationRequested)
                            {
                                Tier2Semaphore.Release();
                                Logger.Info("EpisodeRefresh - Item Cancelled: " + taskItem.Name + " - " +
                                            taskItem.Path);
                                break;
                            }

                            var task = Task.Run(async () =>
                            {
                                try
                                {
                                    await Task.Delay(
                                            Random.Next(0,
                                                Math.Max(0, tier2MaxConcurrentCount - Tier2Semaphore.CurrentCount) *
                                                MetadataApi.RequestIntervalMs), cancellationToken)
                                        .ConfigureAwait(false);

                                    if (cancellationToken.IsCancellationRequested)
                                    {
                                        Logger.Info("EpisodeRefresh - Item cancelled: " + taskItem.Name + " - " +
                                                    taskItem.Path);
                                        return;
                                    }

                                    EnableItemExclusiveFeatures(taskItem.InternalId, ExclusiveControl.CatchAllBlock,
                                        ExclusiveControl.IgnoreExtSubChange);

                                    await Plugin.LibraryApi.RefreshEpisodeMetadata(taskItem, cancellationToken)
                                        .ConfigureAwait(false);

                                    Logger.Info("EpisodeRefresh - Item processed: " + taskItem.Name + " - " +
                                                taskItem.Path);
                                }
                                catch (OperationCanceledException)
                                {
                                    Logger.Info("EpisodeRefresh - Item cancelled: " + taskItem.Name + " - " +
                                                taskItem.Path);
                                }
                                catch (Exception e)
                                {
                                    Logger.Error("EpisodeRefresh - Item failed: " + taskItem.Name + " - " +
                                                 taskItem.Path);
                                    Logger.Error(e.Message);
                                    Logger.Debug(e.StackTrace);
                                }
                                finally
                                {
                                    Tier2Semaphore.Release();
                                    ClearItemExclusiveFeatures(taskItem.InternalId);
                                }
                            }, CancellationToken.None);
                            tasks.Add(task);

                            // 周期性剔除已完成的 task，释放它们捕获的 Episode 闭包
                            if (tasks.Count >= TaskPruneThreshold)
                            {
                                tasks.RemoveAll(t => t.IsCompleted);
                            }

                            if (tasks.Count > 0 && tasks.Count % MidBatchCleanupInterval == 0)
                            {
                                MemoryCleaner.RequestCleanup("EpisodeRefresh Mid-Batch");
                            }
                        }

                        await Task.WhenAll(tasks).ConfigureAwait(false);
                        tasks.Clear();
                        itemsToRefresh.Clear();

                        IsEpisodeRefreshProcessTaskRunning = false;

                        MemoryCleaner.RequestCleanup("EpisodeRefresh Batch");
                    }

                    Logger.Info("EpisodeRefresh - Clear Item Queue Stopped");
                }

                _episodeRefreshProcessLastRunTime = DateTime.UtcNow;
            }

            if (EpisodeRefreshItemQueue.IsEmpty)
            {
                Logger.Info("EpisodeRefresh - ProcessItemQueueAsync Stopped");
            }
            else
            {
                Logger.Info("EpisodeRefresh - ProcessItemQueueAsync Cancelled");
            }
        }

        public static async Task ShutdownAsync(TimeSpan timeout)
        {
            MediaInfoTokenSource?.Cancel();
            EpisodeRefreshTokenSource?.Cancel();

            var tasks = new[] { MediaInfoProcessTask, EpisodeRefreshProcessTask }
                .Where(t => t != null)
                .ToArray();
            if (tasks.Length > 0)
            {
                await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(timeout)).ConfigureAwait(false);
            }

            MediaInfoTokenSource?.Dispose();
            EpisodeRefreshTokenSource?.Dispose();
            MediaInfoTokenSource = null;
            EpisodeRefreshTokenSource = null;
        }

        public static void Dispose()
        {
            ShutdownAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
    }
}
