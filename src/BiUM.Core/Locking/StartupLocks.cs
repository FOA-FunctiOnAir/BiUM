using System;

namespace BiUM.Core.Locking;

public static class StartupLocks
{
    public const string Database = "startup-database";

    public const string Seed = "startup-seed";

    public const string Bolt = "startup-bolt";

    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);
}