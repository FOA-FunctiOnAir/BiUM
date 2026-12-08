using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Common.Services;
using BiUM.Infrastructure.Services.Caching.Redis;
using BiUM.Infrastructure.Services.Locking;
using BiUM.Specialized.Services.Locking;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;
using System.Collections.Concurrent;
using Xunit;

namespace BiUM.Tests.Locking;

public sealed class DistributedLockTests
{
    private static BiAppOptions CreateBiAppOptions(string domain) => new()
    {
        Environment = BiAppEnvironments.Production,
        Domain = domain
    };

    [Fact]
    public void BuildKeyPrefix_ShouldContainEnvironmentAndDomain()
    {
        DistributedLockBase.BuildKeyPrefix("Production", "Parameters").Should().Be("bium:lock:production:parameters:");
    }

    [Fact]
    public async Task InProcessLock_ShouldBeExclusiveUntilDisposed()
    {
        var distributedLock = new InProcessDistributedLock(CreateBiAppOptions(Guid.NewGuid().ToString("N")));

        var first = await distributedLock.TryAcquireAsync("job");

        first.Should().NotBeNull();
        (await distributedLock.TryAcquireAsync("job")).Should().BeNull();
        (await distributedLock.AcquireAsync("job", TimeSpan.Zero)).Should().BeNull();

        await first!.DisposeAsync();

        var second = await distributedLock.TryAcquireAsync("job");

        second.Should().NotBeNull();

        await second!.DisposeAsync();
    }

    [Fact]
    public async Task RunExclusiveAsync_ShouldRunWithoutLockAndThrowWhenLockIsHeld()
    {
        var executed = false;

        await ((IDistributedLock?)null).RunExclusiveAsync("startup", TimeSpan.Zero, () =>
        {
            executed = true;

            return Task.CompletedTask;
        });

        executed.Should().BeTrue();

        var distributedLock = new InProcessDistributedLock(CreateBiAppOptions(Guid.NewGuid().ToString("N")));

        await using var held = await distributedLock.TryAcquireAsync("startup");

        var act = () => distributedLock.RunExclusiveAsync("startup", TimeSpan.Zero, () => Task.CompletedTask);

        await act.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task RedisLock_ShouldBeExclusiveAndReleaseOnlyOwnToken()
    {
        var store = new ConcurrentDictionary<string, string>();
        var redisClient = CreateRedisClient(store);
        var distributedLock = CreateRedisLock(redisClient.Object);

        var first = await distributedLock.TryAcquireAsync("bolt-equalize");

        first.Should().NotBeNull();
        first!.Key.Should().Be("bium:lock:production:parameters:bolt-equalize");
        store.Should().ContainKey(first.Key);
        (await distributedLock.TryAcquireAsync("bolt-equalize")).Should().BeNull();

        await first.DisposeAsync();

        store.Should().NotContainKey("bium:lock:production:parameters:bolt-equalize");
        (await distributedLock.TryAcquireAsync("bolt-equalize")).Should().NotBeNull();
    }

    [Fact]
    public async Task RedisLock_ShouldSignalLockLostWhenRenewalFails()
    {
        var store = new ConcurrentDictionary<string, string>();
        var redisClient = CreateRedisClient(store);
        var distributedLock = CreateRedisLock(redisClient.Object);

        await using var handle = await distributedLock.TryAcquireAsync("bolt-bulk-push");

        handle.Should().NotBeNull();

        store.Clear();

        var lost = new TaskCompletionSource();

        using var registration = handle!.LockLost.Register(() => lost.TrySetResult());

        (await Task.WhenAny(lost.Task, Task.Delay(TimeSpan.FromSeconds(5)))).Should().Be(lost.Task);
    }

    [Fact]
    public async Task RedisLock_ShouldRetryAndThenThrowWhenRedisIsUnavailable()
    {
        var redisClient = new Mock<IRedisClient>();
        var attempts = 0;

        redisClient
            .Setup(c => c.AddIfNotExistsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .Callback(() => attempts++)
            .ThrowsAsync(new InvalidOperationException("redis down"));

        var distributedLock = CreateRedisLock(redisClient.Object);

        var act = () => distributedLock.TryAcquireAsync("bolt-equalize");

        await act.Should().ThrowAsync<InvalidOperationException>();
        attempts.Should().Be(RedisDistributedLock.ConnectAttempts);
    }

    [Fact]
    public async Task RedisLock_WithRedisClient_ShouldRenewAndRelease()
    {
        var store = new ConcurrentDictionary<string, string>();
        var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var database = new Mock<IDatabase>();

        database
            .Setup(d => d.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync((RedisKey key, RedisValue value, TimeSpan? _, When when, CommandFlags _) =>
            {
                if (when == When.NotExists)
                {
                    return store.TryAdd(key.ToString(), value.ToString());
                }

                store[key.ToString()] = value.ToString();

                return true;
            });

        database
            .Setup(d => d.ScriptEvaluateAsync(It.IsAny<string>(), It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync((string script, RedisKey[] keys, RedisValue[] values, CommandFlags _) =>
            {
                var key = keys[0].ToString();

                if (script == RedisScripts.ReplaceIfEqualScript)
                {
                    renewed.TrySetResult();

                    return RedisResult.Create(store.TryUpdate(key, values[0].ToString(), values[1].ToString()) || (store.TryGetValue(key, out var current) && current == values[0].ToString() && values[0] == values[1]) ? 1 : 0);
                }

                return RedisResult.Create(store.TryRemove(new KeyValuePair<string, string>(key, values[0].ToString())) ? 1 : 0);
            });

        var redisClient = new RedisClient(database.Object, new RedisOptions { Enable = true }, "Default", Mock.Of<IDateTimeService>(), NullLogger<RedisClient>.Instance);
        var distributedLock = CreateRedisLock(redisClient);

        var handle = await distributedLock.TryAcquireAsync("bolt-bulk-push");

        handle.Should().NotBeNull();

        await renewed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        handle!.LockLost.IsCancellationRequested.Should().BeFalse();
        database.Verify(d => d.ScriptEvaluateAsync(RedisScripts.ReplaceIfEqualScript, It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()), Times.AtLeastOnce);

        await handle.DisposeAsync();

        store.Should().BeEmpty();
    }

    [Fact]
    public void DatabaseLockIdentifiers_ShouldBeDeterministicAndBounded()
    {
        DatabaseDistributedLock.ToPostgreSqlLockId("parameters:bium:lock:production:parameters:bolt-equalize")
            .Should().Be(DatabaseDistributedLock.ToPostgreSqlLockId("parameters:bium:lock:production:parameters:bolt-equalize"));

        DatabaseDistributedLock.ToPostgreSqlLockId("a").Should().NotBe(DatabaseDistributedLock.ToPostgreSqlLockId("b"));

        DatabaseDistributedLock.ToSqlServerResource("short").Should().Be("short");
        DatabaseDistributedLock.ToSqlServerResource(new string('x', 300)).Length.Should().BeLessThanOrEqualTo(255);
    }

    private static RedisDistributedLock CreateRedisLock(IRedisClient redisClient)
    {
        return new RedisDistributedLock(
            () => redisClient,
            CreateBiAppOptions("Parameters"),
            NullLogger<RedisDistributedLock>.Instance,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMilliseconds(1));
    }

    private static Mock<IRedisClient> CreateRedisClient(ConcurrentDictionary<string, string> store)
    {
        var redisClient = new Mock<IRedisClient>();

        redisClient
            .Setup(c => c.AddIfNotExistsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .ReturnsAsync((string key, string value, TimeSpan _) => store.TryAdd(key, value));

        redisClient
            .Setup(c => c.ReplaceIfEqualsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string key, string value, string expected, TimeSpan? _) => store.TryUpdate(key, value, expected) || (store.TryGetValue(key, out var current) && current == value));

        redisClient
            .Setup(c => c.RemoveIfEqualsAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string key, string expected) => store.TryRemove(new KeyValuePair<string, string>(key, expected)));

        return redisClient;
    }
}