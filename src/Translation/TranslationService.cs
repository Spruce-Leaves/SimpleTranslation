using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using BepInEx.Logging;

namespace SimpleTranslation
{
    internal sealed class TranslationService : IDisposable
    {
        private readonly PluginConfig _config;
        private readonly ManualLogSource _log;
        private readonly TranslationCache _cache;
        private readonly ConcurrentQueue<Request> _queue = new ConcurrentQueue<Request>();
        private readonly ConcurrentQueue<TranslationResult> _results = new ConcurrentQueue<TranslationResult>();
        private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _inFlightLock = new object();
        private readonly Thread _worker;

        private ITranslationProvider _provider;
        private volatile bool _disposed;

        public TranslationService(PluginConfig config, ManualLogSource log)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _log = log;
            _cache = new TranslationCache(config.CacheSize.Value);

            _provider = ProviderFactory.Create(config, log);

            _worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "SimpleTranslation.Translator",
            };
            _worker.Start();
        }

        public int CacheCount
        {
            get { return _cache.Count; }
        }

        public int QueueCount
        {
            get { return _queue.Count; }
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
        }

        /// <summary>
        /// Queues a chat message. Returns false when it is already cached or the
        /// same text is already in flight, so callers can avoid showing a
        /// spinner that would never be cleared.
        /// </summary>
        public bool Enqueue(string text)
        {
            return EnqueueCore(text, null, false);
        }

        /// <summary>Translate the chat input box into ReverseTargetLanguage.</summary>
        public bool EnqueueReverse(string text)
        {
            var target = _config.ReverseTargetLanguage.Value;
            if (string.IsNullOrWhiteSpace(target))
            {
                target = "en-US";
            }

            return EnqueueCore(text, target.Trim(), true);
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
            return EnqueueCore(text, null, false);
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

        private bool EnqueueCore(string text, string target, bool reverse)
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

            _queue.Enqueue(new Request { Text = text, Target = target, Reverse = reverse });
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

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                if (!_queue.TryDequeue(out var request))
                {
                    Thread.Sleep(25);
                    continue;
                }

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
                        else
                        {
                            // Reverse results are not cached, so drop the
                            // in-flight marker to allow pressing the key again.
                            lock (_inFlightLock)
                            {
                                _inFlight.Remove(inFlightKey);
                            }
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
        }

        private string TranslateWithRetry(Request request)
        {
            var provider = _provider;
            if (provider == null)
            {
                throw new TranslationException("no translation provider");
            }

            var text = request.Text;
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
            var prepared = TextFilter.Protect(text, out var tokens);

            for (var attempt = 0; attempt <= retries; attempt++)
            {
                if (_disposed)
                {
                    return null;
                }

                using (var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(timeout)))
                {
                    try
                    {
                        var translated = provider
                            .TranslateAsync(prepared, source, target, timeoutSource.Token)
                            .GetAwaiter()
                            .GetResult();

                        if (string.IsNullOrWhiteSpace(translated))
                        {
                            throw new TranslationException("empty translation");
                        }

                        return TextFilter.Restore(translated.Trim(), tokens);
                    }
                    catch (Exception ex)
                    {
                        var message = ex is OperationCanceledException
                            ? "request timed out after " + timeout + "s (check network/proxy)"
                            : ex.Message;

                        if (attempt >= retries)
                        {
                            throw new TranslationException(message, ex);
                        }

                        _log?.LogWarning("SimpleTranslation: retry " + (attempt + 1) + "/" + retries + " after: " + message);
                        Thread.Sleep(250 * (attempt + 1));
                    }
                }
            }

            return null;
        }
    }
}
