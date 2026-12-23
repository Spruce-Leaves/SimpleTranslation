using System;
using System.Collections.Generic;

namespace SimpleTranslation
{
    internal sealed class TranslationCache
    {
        private readonly int _capacity;
        private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly LinkedList<string> _order = new LinkedList<string>();
        private readonly object _sync = new object();

        public TranslationCache(int capacity)
        {
            _capacity = Math.Max(16, capacity);
        }

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _map.Count;
                }
            }
        }

        public bool TryGet(string key, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            lock (_sync)
            {
                if (_map.TryGetValue(key, out value))
                {
                    Touch(key);
                    return true;
                }
            }

            // Exact keys only. A prefix lookup used to return the translation
            // of any longer cached message that started with this text, so a
            // short chat line like "ok" displayed the translation of an older
            // "ok server closing thanks for coming" message.
            value = null;
            return false;
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key) || value == null)
            {
                return;
            }

            lock (_sync)
            {
                if (_map.ContainsKey(key))
                {
                    _map[key] = value;
                    Touch(key);
                    return;
                }

                _map[key] = value;
                _order.AddFirst(key);

                while (_map.Count > _capacity)
                {
                    var last = _order.Last;
                    if (last == null)
                    {
                        break;
                    }

                    _order.RemoveLast();
                    _map.Remove(last.Value);
                }
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _map.Clear();
                _order.Clear();
            }
        }

        public void Remove(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            lock (_sync)
            {
                if (_map.Remove(key))
                {
                    _order.Remove(key);
                }
            }
        }

        private void Touch(string key)
        {
            _order.Remove(key);
            _order.AddFirst(key);
        }
    }
}
