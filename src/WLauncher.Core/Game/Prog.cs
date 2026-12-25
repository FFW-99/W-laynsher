using System;

namespace WLauncher.Core.Game
{
    /// <summary>Простой IProgress, вызывающий делегат сразу в том же потоке.</summary>
    internal sealed class Prog<T> : IProgress<T>
    {
        private readonly Action<T> _action;
        public Prog(Action<T> action) { _action = action; }
        public void Report(T value) { _action(value); }
    }
}
