using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;

namespace SimpleTranslation
{
    internal sealed class TranslationService : IDisposable
    {
        private const int MaxWorkers = 8;

        private readonly PluginConfig _config;
        private readonly ManualLogSource _log;
        private readonly TranslationCache _cache;
        private readonly ConcurrentQueue<Request> _highQueue = new ConcurrentQueue<Request>();
        private readonly ConcurrentQueue<Request> _lowQueue = new ConcurrentQueue<Request>();
        private readonly ConcurrentQueue<TranslationResult> _results = new ConcurrentQueue<TranslationResult>();
        private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _inFlightLock = new object();
        private readonly Thread[] _workers;

        private volatile ITranslationProvider _provider;
        private volatile int _workerLimit;
        private volatile ProviderGate _providerGate;
        private volatile bool _disposed;

        public TranslationService(PluginConfig config, ManualLogSource log)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _log = log;
            _cache = new TranslationCache(config.CacheSize.Value);

            try
            {
                // The Mono/default handler limits connections per server to 2,
                // which would silently serialize several workers.
                if (System.Net.ServicePointManager.DefaultConnectionLimit < 16)
                {
                    System.Net.ServicePointManager.DefaultConnectionLimit = 16;
                }

                System.Threading.ThreadPool.GetMinThreads(out var workerThreads, out var ioThreads);
                if (workerThreads < 8)
                {
                    System.Threading.ThreadPool.SetMinThreads(8, ioThreads);
                }
            }
            catch
            {
                // best effort only
            }

            _workerLimit = ClampConcurrency(config.MaxConcurrency.Value);
            _providerGate = new ProviderGate(_workerLimit);
            _provider = ProviderFactory.Create(config, log);

            _workers = new Thread[MaxWorkers];
            for (var i = 0; i < _workers.Length; i++)
            {
                var index = i;
                var worker = new Thread(() => WorkerLoop(index))
                {
                    IsBackground = true,
                    Name = "SimpleTranslation.Translator" + index,
                };
                _workers[i] = worker;
                worker.Start();
            }
        }

        public int CacheCount
        {
            get { return _cache.Count; }
        }

        public int QueueCount
        {
            get { return _highQueue.Count + _lowQueue.Count; }
        }

        public int Concurrency
        {
            get { return _workerLimit; }
        }

        public string ProviderName
        {
            get
            {
                var provider = _provider;
                return provider == null ? "none" : provider.Name;
            }
        }

        public void ReloadProvider()
        {
            var provider = ProviderFactory.Create(_config, _log);
            _provider = provider;
            _log?.LogDebug("SimpleTranslation: provider -> " + provider.Name);
        }

        private sealed class Request
        {
            public string Text;
            public string Target;
            public bool Reverse;
            public bool LowPriority;
        }

        /// <summary>
        /// Queues a chat message. Returns false when it is already cached or the
        /// same text is already in flight, so callers can avoid showing a
        /// spinner that would never be cleared.
        /// </summary>
        public bool Enqueue(string text)
        {
            return EnqueueCore(text, null, false, false);
        }

        /// <summary>
        /// Queues a background prefetch request. Interactive requests are
        /// dequeued first, so background work never delays a selected server
        /// or chat message.
        /// </summary>
        public bool EnqueueLow(string text)
        {
            return EnqueueCore(text, null, false, true);
        }

        /// <summary>Translate the chat input box into ReverseTargetLanguage.</summary>
        public bool EnqueueReverse(string text)
        {
            var target = _config.ReverseTargetLanguage.Value;
            if (string.IsNullOrWhiteSpace(target))
            {
                target = "en-US";
            }

            return EnqueueCore(text, target.Trim(), true, false);
        }

        /// <summary>
        /// Forces a fresh request for text: drops the cached translation and
        /// queues it again. Returns false when the text is already in flight
        /// (the running request will fill the cache) or is filtered out.
        /// </summary>
        public bool Retranslate(string text)
        {
            if (_disposed || string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (LanguageFilter.IsExcluded(text) || TextFilter.ShouldSkip(text))
            {
                return false;
            }

            lock (_inFlightLock)
            {
                if (_inFlight.Contains(text))
                {
                    return false;
                }
            }

            _cache.Remove(text);
            return EnqueueCore(text, null, false, false);
        }

        public bool IsInFlight(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            lock (_inFlightLock)
            {
                return _inFlight.Contains(text);
            }
        }

        private static int ClampConcurrency(int value)
        {
            if (value < 1)
            {
                return 1;
            }

            return value > MaxWorkers ? MaxWorkers : value;
        }

        private bool EnqueueCore(string text, string target, bool reverse, bool lowPriority)
        {
            if (_disposed || string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            // Language exclusion (blacklist): never request a translation for
            // a message whose source language the player opted out of.
            if (!reverse && LanguageFilter.IsExcluded(text))
            {
                return false;
            }

            // Configurable text filter: full-message blacklist and the
            // "no letters at all" interception run before any request.
            if (!reverse && TextFilter.ShouldSkip(text))
            {
                return false;
            }

            if (!reverse && _cache.TryGet(text, out _))
            {
                return false;
            }

            lock (_inFlightLock)
            {
                var key = (reverse ? "R:" + target + ":" : string.Empty) + text;
                if (!_inFlight.Add(key))
                {
                    return false;
                }
            }

            var request = new Request
            {
                Text = text,
                Target = target,
                Reverse = reverse,
                LowPriority = lowPriority,
            };
            if (lowPriority)
            {
                _lowQueue.Enqueue(request);
            }
            else
            {
                _highQueue.Enqueue(request);
            }

            return true;
        }

        public bool TryGet(string text, out string translation)
        {
            return _cache.TryGet(text, out translation);
        }

        /// <summary>
        /// Cache lookup used when painting a translation on screen. It returns
        /// false for a text whose detected language is excluded, so a cached
        /// translation (made before the blacklist was configured) is never
        /// shown either.
        /// </summary>
        public bool TryGetVisible(string text, out string translation)
        {
            if (LanguageFilter.IsExcluded(text) || TextFilter.ShouldSkip(text))
            {
                translation = null;
                return false;
            }

            return _cache.TryGet(text, out translation);
        }

        public void Pump(Action<TranslationResult> onResult)
        {
            UpdateConcurrency();

            if (_config.ReloadRequested)
            {
                _config.ReloadRequested = false;
                try
                {
                    ReloadProvider();
                }
                catch (Exception ex)
                {
                    _log?.LogError("SimpleTranslation: reload provider failed: " + ex);
                }
            }

            while (_results.TryDequeue(out var result))
            {
                onResult?.Invoke(result);
            }
        }

        private void UpdateConcurrency()
        {
            var desired = ClampConcurrency(_config.MaxConcurrency.Value);
            if (desired == _workerLimit)
            {
                return;
            }

            _workerLimit = desired;
            // Requests already waiting on the old gate keep using it; new
            // calls (including chunk tasks) pick up the new limit.
            _providerGate = new ProviderGate(desired);
        }

        public void ClearCache()
        {
            _cache.Clear();
            lock (_inFlightLock)
            {
                _inFlight.Clear();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            try
            {
                _provider?.Dispose();
            }
            catch
            {
                // ignored
            }
        }

        private void WorkerLoop(int index)
        {
            while (!_disposed)
            {
                try
                {
                    if (index >= _workerLimit)
                    {
                        Thread.Sleep(50);
                        continue;
                    }

                    var request = TakeRequest(index);
                    if (request == null)
                    {
                        Thread.Sleep(20);
                        continue;
                    }

                    ProcessRequest(request);
                }
                catch (Exception ex)
                {
                    _log?.LogWarning("SimpleTranslation: worker error: " + ex);
                    Thread.Sleep(200);
                }
            }
        }

        private Request TakeRequest(int index)
        {
            if (_highQueue.TryDequeue(out var high))
            {
                return high;
            }

            // With more than one worker, worker 0 is reserved for interactive
            // work so background prefetch cannot delay a selected server or
            // chat message.
            if (index == 0 && _workerLimit > 1)
            {
                return null;
            }

            _lowQueue.TryDequeue(out var low);
            return low;
        }

        private void ProcessRequest(Request request)
        {
            var inFlightKey = (request.Reverse ? "R:" + request.Target + ":" : string.Empty) + request.Text;
            try
            {
                var translation = TranslateWithRetry(request);
                if (!string.IsNullOrWhiteSpace(translation))
                {
                    if (!request.Reverse)
                    {
                        _cache.Set(request.Text, translation);
                    }

                    lock (_inFlightLock)
                    {
                        _inFlight.Remove(inFlightKey);
                    }

                    _results.Enqueue(new TranslationResult(request.Text, translation, request.Reverse));
                    if (_config.LogRequests.Value)
                    {
                        _log?.LogInfo("SimpleTranslation: [" + request.Text + "] => [" + translation + "]");
                    }
                }
                else
                {
                    lock (_inFlightLock)
                    {
                        _inFlight.Remove(inFlightKey);
                    }

                    _results.Enqueue(new TranslationResult(
                        request.Text, null, request.Reverse, "empty translation"));
                }
            }
            catch (Exception ex)
            {
                var message = ex is TranslationException
                    ? ex.Message
                    : ex.GetType().Name + ": " + ex.Message;
                _log?.LogWarning("SimpleTranslation: translate failed: " + ex);
                lock (_inFlightLock)
                {
                    _inFlight.Remove(inFlightKey);
                }

                _results.Enqueue(new TranslationResult(
                    request.Text, null, request.Reverse, message));
            }

            var interval = Math.Max(0, _config.RequestIntervalMs.Value);
            if (interval > 0)
            {
                Thread.Sleep(interval);
            }
        }

        private string TranslateWithRetry(Request request)
        {
            var provider = _provider;
            if (provider == null)
            {
                throw new TranslationException("no translation provider");
            }

            var retries = Math.Max(0, _config.MaxRetries.Value);
            var timeout = Math.Max(1, _config.TimeoutSeconds.Value);
            var source = (string.IsNullOrWhiteSpace(_config.SourceLanguage.Value) ||
                          _config.SourceLanguage.Value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
                ? "auto"
                : _config.SourceLanguage.Value.Trim();
            var target = string.IsNullOrWhiteSpace(request.Target)
                ? TargetLanguage.Resolve(_config)
                : request.Target;

            // Fragment blacklist + TMP tags share one placeholder numbering
            // space, so the restore step can expand both.
            var prepared = TextFilter.Protect(request.Text, out var tokens);

            var chunkChars = provider.ChunkChars;
            if (chunkChars > 0 && prepared.Length > chunkChars)
            {
                var chunks = TextChunker.Split(prepared, chunkChars, out var separators);
                if (chunks.Count > 1)
                {
                    SimpleTranslationPlugin.DebugLog(
                        "translate: " + prepared.Length + " chars -> " + chunks.Count
                        + " chunks (" + provider.Name + ")");
                    var translatedChunks = TranslateChunks(
                        provider, chunks, source, target, timeout, retries,
                        request.LowPriority);
                    var builder = new System.Text.StringBuilder(prepared.Length + 32);
                    for (var i = 0; i < translatedChunks.Length; i++)
                    {
                        var piece = translatedChunks[i];
                        if (string.IsNullOrEmpty(piece))
                        {
                            return null;
                        }

                        builder.Append(piece);
                        if (i < separators.Count)
                        {
                            builder.Append(separators[i]);
                        }
                    }

                    return TextFilter.Restore(builder.ToString().Trim(), tokens);
                }
            }

            var translated = TranslatePrepared(
                    provider, prepared, source, target, timeout, retries,
                    request.LowPriority)
                .GetAwaiter()
                .GetResult();
            if (string.IsNullOrEmpty(translated))
            {
                return null;
            }

            return TextFilter.Restore(translated.Trim(), tokens);
        }

        private string[] TranslateChunks(
            ITranslationProvider provider,
            List<string> chunks,
            string source,
            string target,
            int timeout,
            int retries,
            bool lowPriority)
        {
            var tasks = new Task<string>[chunks.Count];
            for (var i = 0; i < chunks.Count; i++)
            {
                tasks[i] = TranslatePrepared(
                    provider, chunks[i], source, target, timeout, retries, lowPriority);
            }

            try
            {
                Task.WaitAll(tasks);
            }
            catch (AggregateException ex)
            {
                var inner = ex.Flatten().InnerExceptions;
                if (inner.Count > 0 && inner[0] is TranslationException translation)
                {
                    throw translation;
                }

                if (inner.Count > 0)
                {
                    throw new TranslationException(inner[0].Message, inner[0]);
                }

                throw;
            }

            var results = new string[tasks.Length];
            for (var i = 0; i < tasks.Length; i++)
            {
                results[i] = tasks[i].Result;
            }

            return results;
        }

        /// <summary>
        /// Async concurrency gate that serves interactive (high priority) calls
        /// before background prefetch calls. Replaced when MaxConcurrency changes.
        /// </summary>
        private sealed class ProviderGate
        {
            private readonly object _sync = new object();
            private readonly Queue<TaskCompletionSource<bool>> _high =
                new Queue<TaskCompletionSource<bool>>();
            private readonly Queue<TaskCompletionSource<bool>> _low =
                new Queue<TaskCompletionSource<bool>>();
            private int _inUse;
            private int _limit;

            public ProviderGate(int limit)
            {
                _limit = Math.Max(1, limit);
            }

            public Task WaitAsync(bool lowPriority)
            {
                lock (_sync)
                {
                    if (_inUse < _limit)
                    {
                        _inUse++;
                        return Task.CompletedTask;
                    }

                    var waiter = new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    if (lowPriority)
                    {
                        _low.Enqueue(waiter);
                    }
                    else
                    {
                        _high.Enqueue(waiter);
                    }

                    return waiter.Task;
                }
            }

            public void Release()
            {
                lock (_sync)
                {
                    if (_inUse > 0)
                    {
                        _inUse--;
                    }

                    while (_inUse < _limit)
                    {
                        var waiter = NextWaiterLocked();
                        if (waiter == null)
                        {
                            break;
                        }

                        _inUse++;
                        waiter.TrySetResult(true);
                    }
                }
            }

            private TaskCompletionSource<bool> NextWaiterLocked()
            {
                if (_high.Count > 0)
                {
                    return _high.Dequeue();
                }

                return _low.Count > 0 ? _low.Dequeue() : null;
            }
        }

        private async Task<string> TranslatePrepared(
            ITranslationProvider provider,
            string text,
            string source,
            string target,
            int timeout,
            int retries,
            bool lowPriority)
        {
            for (var attempt = 0; attempt <= retries; attempt++)
            {
                if (_disposed)
                {
                    return null;
                }

                var gate = _providerGate;
                await gate.WaitAsync(lowPriority).ConfigureAwait(false);
                string failureMessage = null;
                Exception failure = null;
                try
                {
                    if (_disposed)
                    {
                        return null;
                    }

                    using (var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(timeout)))
                    {
                        var translated = await provider
                            .TranslateAsync(text, source, target, timeoutSource.Token)
                            .ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(translated))
                        {
                            throw new TranslationException("empty translation");
                        }

                        return translated.Trim();
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                    failureMessage = ex is OperationCanceledException
                        ? "request timed out after " + timeout + "s (check network/proxy)"
                        : ex.Message;
                }
                finally
                {
                    gate.Release();
                }

                if (attempt >= retries)
                {
                    throw new TranslationException(failureMessage, failure);
                }

                _log?.LogWarning("SimpleTranslation: retry " + (attempt + 1) + "/" + retries + " after: " + failureMessage);
                await Task.Delay(250 * (attempt + 1)).ConfigureAwait(false);
            }

            return null;
        }
    }
}
