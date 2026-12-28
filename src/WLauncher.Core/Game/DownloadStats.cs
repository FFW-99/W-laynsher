using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace WLauncher.Core.Game
{
    /// <summary>Живая статистика текущей загрузки для окна подробностей (как в Steam).</summary>
    public sealed class DownloadStats
    {
        private readonly object _lock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Queue<KeyValuePair<long, long>> _samples = new Queue<KeyValuePair<long, long>>();

        public string Stage = "";
        public string Current = "";
        public long TotalBytes;
        public long DoneBytes;
        public int TotalFiles;
        public int DoneFiles;
        public int Percent;

        public void Reset()
        {
            lock (_lock)
            {
                Stage = ""; Current = ""; TotalBytes = 0; DoneBytes = 0; TotalFiles = 0; DoneFiles = 0; Percent = 0;
                _samples.Clear();
            }
        }

        public void SetFiles(string name, int done, int total)
        {
            lock (_lock)
            {
                Current = name; DoneFiles = done; TotalFiles = total;
                if (TotalBytes <= 0 && total > 0) Percent = Math.Max(Percent, (int)(done * 100L / total));
            }
        }

        private long _lastSample = -1000;

        public void SetBytes(long done, long total)
        {
            lock (_lock)
            {
                DoneBytes = done; TotalBytes = total;
                if (total > 0) Percent = Math.Max(Percent, (int)Math.Min(100, done * 100L / total)); // прогресс не откатывается назад при повторах
                long now = _clock.ElapsedMilliseconds;
                if (now - _lastSample < 250) return; // события приходят очень часто, запоминаем не чаще 4 раз в секунду
                _lastSample = now;
                _samples.Enqueue(new KeyValuePair<long, long>(now, done));
                while (_samples.Count > 2 && now - _samples.Peek().Key > 4000) _samples.Dequeue();
            }
        }

        /// <summary>Скорость за последние ~4 секунды, байт/с.</summary>
        public double BytesPerSecond()
        {
            lock (_lock)
            {
                if (_samples.Count < 2) return 0;
                KeyValuePair<long, long>[] a = _samples.ToArray();
                long dt = a[a.Length - 1].Key - a[0].Key;
                long db = a[a.Length - 1].Value - a[0].Value;
                if (dt <= 0 || db < 0) return 0;
                return db * 1000.0 / dt;
            }
        }

        public void Snapshot(out string stage, out string current, out long done, out long total, out int doneFiles, out int totalFiles, out int percent)
        {
            lock (_lock)
            {
                stage = Stage; current = Current; done = DoneBytes; total = TotalBytes;
                doneFiles = DoneFiles; totalFiles = TotalFiles; percent = Percent;
            }
        }

        public void SetStage(string s)
        {
            lock (_lock) { Stage = s; }
        }
    }
}
