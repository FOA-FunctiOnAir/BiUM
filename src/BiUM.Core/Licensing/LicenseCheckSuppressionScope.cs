using System;
using System.Threading;

namespace BiUM.Core.Licensing;

public static class LicenseCheckSuppressionScope
{
    private static readonly AsyncLocal<int> Depth = new();

    public static bool IsSuppressed => Depth.Value > 0;

    public static IDisposable Begin()
    {
        Depth.Value++;

        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (Depth.Value > 0)
            {
                Depth.Value--;
            }
        }
    }
}