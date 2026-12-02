using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace DTXMania.Game.Lib.Utilities
{
    /// <summary>
    /// Generic cache management interface for consolidating redundant cache operations
    /// </summary>
    public interface ICacheManager<TKey, TValue> : IDisposable
        where TKey : notnull
        where TValue : IDisposable
    {
        /// <summary>
        /// Add or update item in cache. Null keys and null values are
        /// intentionally tolerated and ignored by the implementation.
        /// </summary>
        void Add(TKey? key, TValue? value);

        /// <summary>
        /// Get item from cache
        /// </summary>
        bool TryGet(TKey? key, [MaybeNullWhen(false)] out TValue value);

        /// <summary>
        /// Remove item from cache
        /// </summary>
        bool Remove(TKey? key);

        /// <summary>
        /// Remove item from cache without disposing it; the caller takes
        /// ownership of the returned value. Unlike <see cref="Remove"/>, which
        /// disposes the value outright, this supports reference-counted values
        /// whose other holders must keep working after eviction.
        /// </summary>
        bool TryRemove(TKey? key, [MaybeNullWhen(false)] out TValue value);

        /// <summary>
        /// Number of cached items
        /// </summary>
        int Count { get; }

        /// <summary>
        /// Clear all cached items
        /// </summary>
        void Clear();

        /// <summary>
        /// Remove items matching pattern
        /// </summary>
        void RemoveByPattern(Func<TKey, bool>? predicate);

        /// <summary>
        /// Get cache statistics
        /// </summary>
        CacheStats GetStats();
    }

    /// <summary>
    /// Cache statistics information
    /// </summary>
    public class CacheStats
    {
        public int ItemCount { get; set; }
        public int HitCount { get; set; }
        public int MissCount { get; set; }
        public long MemoryUsage { get; set; }
    }

    /// <summary>
    /// Generic cache manager implementation
    /// Consolidates redundant cache management logic from ResourceManager, SongBarRenderer, etc.
    /// </summary>
    public class CacheManager<TKey, TValue> : ICacheManager<TKey, TValue>
        where TKey : notnull
        where TValue : IDisposable
    {
        private readonly Dictionary<TKey, TValue> _cache;
        private readonly object _lockObject = new object();
        private int _hitCount = 0;
        private int _missCount = 0;
        private bool _disposed = false;

        public CacheManager()
        {
            _cache = new Dictionary<TKey, TValue>();
        }

        public void Add(TKey? key, TValue? value)
        {
            if (key == null || value == null)
                return;

            lock (_lockObject)
            {
                if (_cache.TryGetValue(key, out var existing))
                {
                    existing.Dispose();
                }
                _cache[key] = value;
            }
        }

        public bool TryGet(TKey? key, [MaybeNullWhen(false)] out TValue value)
        {
            if (key == null)
            {
                value = default(TValue);
                return false;
            }

            lock (_lockObject)
            {
                if (_cache.TryGetValue(key, out value))
                {
                    _hitCount++;
                    return true;
                }
                else
                {
                    _missCount++;
                    return false;
                }
            }
        }

        public bool Remove(TKey? key)
        {
            if (key == null)
                return false;

            lock (_lockObject)
            {
                if (_cache.TryGetValue(key, out var value))
                {
                    value.Dispose();
                    return _cache.Remove(key);
                }
                return false;
            }
        }

        public bool TryRemove(TKey? key, [MaybeNullWhen(false)] out TValue value)
        {
            if (key == null)
            {
                value = default(TValue);
                return false;
            }

            lock (_lockObject)
            {
                return _cache.Remove(key, out value);
            }
        }

        public int Count
        {
            get
            {
                lock (_lockObject)
                {
                    return _cache.Count;
                }
            }
        }

        public void Clear()
        {
            lock (_lockObject)
            {
                foreach (var value in _cache.Values)
                {
                    value?.Dispose();
                }
                var count = _cache.Count;
                _cache.Clear();
            }
        }

        public void RemoveByPattern(Func<TKey, bool>? predicate)
        {
            if (predicate == null)
                return;

            lock (_lockObject)
            {
                var keysToRemove = new List<TKey>();
                foreach (var kvp in _cache)
                {
                    if (predicate(kvp.Key))
                    {
                        keysToRemove.Add(kvp.Key);
                    }
                }

                foreach (var key in keysToRemove)
                {
                    if (_cache.TryGetValue(key, out var value))
                    {
                        value.Dispose();
                        _cache.Remove(key);
                    }
                }

            }
        }

        public CacheStats GetStats()
        {
            lock (_lockObject)
            {
                return new CacheStats
                {
                    ItemCount = _cache.Count,
                    HitCount = _hitCount,
                    MissCount = _missCount,
                    MemoryUsage = CalculateMemoryUsage()
                };
            }
        }

        private long CalculateMemoryUsage()
        {
            // Basic memory estimation - can be overridden for specific cache types
            return _cache.Count * 1024; // Rough estimate
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                Clear();
                _disposed = true;
            }
        }
    }
}
