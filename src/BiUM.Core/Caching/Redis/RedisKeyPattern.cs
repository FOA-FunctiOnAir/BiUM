using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BiUM.Core.Caching.Redis;

public static class RedisKeyPattern
{
    private static readonly ConcurrentDictionary<string, Regex> RegexCache = new(StringComparer.Ordinal);

    public static string DomainPrefix(string domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);

        return $"biapp:{domain.Replace(".", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}:";
    }

    public static bool IsMatch(string key, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        return RegexCache.GetOrAdd(pattern, BuildRegex).IsMatch(key);
    }

    public static bool IsMatchAny(string key, IEnumerable<string> patterns)
    {
        return patterns.Any(pattern => IsMatch(key, pattern));
    }

    private static Regex BuildRegex(string pattern)
    {
        var builder = new StringBuilder("^");

        foreach (var c in pattern)
        {
            switch (c)
            {
                case '*':
                    builder.Append(".*");
                    break;
                case '?':
                    builder.Append('.');
                    break;
                default:
                    builder.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        builder.Append('$');

        return new Regex(builder.ToString(), RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }
}