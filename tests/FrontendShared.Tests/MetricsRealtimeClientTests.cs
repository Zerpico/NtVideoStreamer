using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace FrontendShared.Tests;

public sealed class MetricsRealtimeClientTests
{
    [Fact]
    public async Task ChannelMetrics_UsesChannelsHub_AndReplaysSubscriptionsAfterReconnect()
    {
        var connection = new FakeMetricsHubConnection();
        Uri? hubUri = null;
        using var client = CreateChannelClient([connection], uri => hubUri = uri);
        var updates = new List<MetricsUpdate<ChannelsSummaryResponse>>();
        var states = new List<RealtimeConnectionState>();
        var firstUpdate = NewSignal();
        var reconnectUpdate = NewSignal();

        IDisposable subscription = await client.SubscribeSummaryAsync(
            update =>
            {
                updates.Add(update);
                if (updates.Count == 1)
                    firstUpdate.TrySetResult();
                if (updates.Count == 2)
                    reconnectUpdate.TrySetResult();
            },
            TimeSpan.FromSeconds(2),
            states.Add);
        await firstUpdate.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await connection.RaiseReconnectingAsync(new IOException("temporary disconnect"));
        await connection.RaiseReconnectedAsync();
        await reconnectUpdate.Task.WaitAsync(TimeSpan.FromSeconds(2));

        hubUri.Should().Be(new Uri("http://localhost:8080/hubs/metrics/channels"));
        updates.Should().HaveCount(2);
        connection.SummaryRequests.Should().HaveCount(2);
        connection.SummaryRequests[1].SubscriptionId.Should().Be(connection.SummaryRequests[0].SubscriptionId);
        states.Should().Contain(RealtimeConnectionState.Reconnecting);
        states.Should().Contain(RealtimeConnectionState.Connected);

        subscription.Dispose();
        await connection.Unsubscribed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await connection.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        connection.UnsubscribedIds.Should().ContainSingle()
            .Which.Should().Be(connection.SummaryRequests[0].SubscriptionId);
        connection.StopCount.Should().Be(1);
    }

    [Fact]
    public async Task SystemMetrics_UsesSystemHub_AndRetriesInitialConnectionFailure()
    {
        var failedConnection = new FakeMetricsHubConnection { StartFailuresRemaining = 1 };
        var connected = new FakeMetricsHubConnection();
        Uri? hubUri = null;
        using var client = CreateSystemClient([failedConnection, connected], uri => hubUri = uri);
        var received = NewSignal();

        IDisposable subscription = await client.SubscribeAsync(_ => received.TrySetResult(), TimeSpan.FromSeconds(2));
        await received.Task.WaitAsync(TimeSpan.FromSeconds(2));

        hubUri.Should().Be(new Uri("http://localhost:8080/hubs/metrics/system"));
        failedConnection.StartCount.Should().Be(1);
        connected.StartCount.Should().Be(1);
        connected.SystemRequests.Should().ContainSingle();

        subscription.Dispose();
    }

    [Fact]
    public async Task ChannelMetrics_DispatchesOnlyMatchingIntervals()
    {
        var connection = new FakeMetricsHubConnection();
        using var client = CreateChannelClient([connection]);
        int oneSecondUpdates = 0;
        int twoSecondUpdates = 0;
        var oneSecondReady = NewSignal();
        var twoSecondsReady = NewSignal();

        IDisposable oneSecond = await client.SubscribeSummaryAsync(
            _ =>
            {
                oneSecondUpdates++;
                oneSecondReady.TrySetResult();
            }, TimeSpan.FromSeconds(1));
        IDisposable twoSeconds = await client.SubscribeSummaryAsync(
            _ =>
            {
                twoSecondUpdates++;
                twoSecondsReady.TrySetResult();
            }, TimeSpan.FromSeconds(2));
        await Task.WhenAll(oneSecondReady.Task, twoSecondsReady.Task).WaitAsync(TimeSpan.FromSeconds(2));

        oneSecondUpdates.Should().Be(1);
        twoSecondUpdates.Should().Be(1);

        connection.EmitSummary(TimeSpan.FromSeconds(1));
        oneSecondUpdates.Should().Be(2);
        twoSecondUpdates.Should().Be(1);

        oneSecond.Dispose();
        twoSeconds.Dispose();
    }

    [Fact]
    public async Task ChannelDetailSubscription_SendsPathAndSubscriberFlag()
    {
        var connection = new FakeMetricsHubConnection();
        using var client = CreateChannelClient([connection]);
        var updateReady = new TaskCompletionSource<ChannelDetailMetricsUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);

        IDisposable subscription = await client.SubscribeDetailAsync(
            "cam/primary",
            update => updateReady.TrySetResult(update),
            includeSubscribers: true,
            interval: TimeSpan.FromSeconds(4));
        ChannelDetailMetricsUpdate update = await updateReady.Task.WaitAsync(TimeSpan.FromSeconds(2));

        connection.DetailRequests.Should().ContainSingle().Which.Should().BeEquivalentTo(new ChannelDetailSubscriptionRequest
        {
            SubscriptionId = connection.DetailRequests[0].SubscriptionId,
            ChannelPath = "cam/primary",
            IncludeSubscribers = true,
            Interval = TimeSpan.FromSeconds(4)
        });
        update.IncludeSubscribers.Should().BeTrue();
        update.Data.ChannelPath.Should().Be("cam/primary");

        subscription.Dispose();
    }

    [Fact]
    public async Task TargetedInitialSnapshots_DoNotReachOtherLocalSubscriptions()
    {
        var connection = new FakeMetricsHubConnection();
        using var client = CreateChannelClient([connection]);
        int firstCount = 0;
        int secondCount = 0;
        var bothReady = NewSignal();

        IDisposable first = await client.SubscribeSummaryAsync(
            _ =>
            {
                firstCount++;
                if (firstCount >= 1 && secondCount >= 1)
                    bothReady.TrySetResult();
            }, TimeSpan.FromSeconds(2));
        IDisposable second = await client.SubscribeSummaryAsync(
            _ =>
            {
                secondCount++;
                if (firstCount >= 1 && secondCount >= 1)
                    bothReady.TrySetResult();
            }, TimeSpan.FromSeconds(2));
        await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(2));

        firstCount.Should().Be(1);
        secondCount.Should().Be(1);
        connection.EmitSummary(TimeSpan.FromSeconds(2));
        firstCount.Should().Be(2);
        secondCount.Should().Be(2);

        first.Dispose();
        second.Dispose();
    }

    [Fact]
    public async Task SystemAndChannelClients_KeepTheirConnectionsIndependent()
    {
        var systemConnection = new FakeMetricsHubConnection();
        var channelsConnection = new FakeMetricsHubConnection();
        using var system = CreateSystemClient([systemConnection]);
        using var channels = CreateChannelClient([channelsConnection]);
        var systemUpdate = NewSignal();
        var channelsUpdate = NewSignal();

        IDisposable systemSubscription = await system.SubscribeAsync(_ => systemUpdate.TrySetResult());
        IDisposable channelsSubscription = await channels.SubscribeSummaryAsync(_ => channelsUpdate.TrySetResult());
        await Task.WhenAll(systemUpdate.Task, channelsUpdate.Task).WaitAsync(TimeSpan.FromSeconds(2));

        systemConnection.SystemRequests.Should().ContainSingle();
        systemConnection.SummaryRequests.Should().BeEmpty();
        channelsConnection.SummaryRequests.Should().ContainSingle();
        channelsConnection.SystemRequests.Should().BeEmpty();

        systemSubscription.Dispose();
        channelsSubscription.Dispose();
    }

    [Fact]
    public async Task ClosedConnection_CreatesANewConnectionAndRestoresSubscriptions()
    {
        var oldConnection = new FakeMetricsHubConnection();
        var newConnection = new FakeMetricsHubConnection();
        using var client = CreateChannelClient([oldConnection, newConnection]);
        int updateCount = 0;
        var firstUpdate = NewSignal();
        var restoredUpdate = NewSignal();

        IDisposable subscription = await client.SubscribeSummaryAsync(_ =>
        {
            if (Interlocked.Increment(ref updateCount) == 1)
                firstUpdate.TrySetResult();
            else
                restoredUpdate.TrySetResult();
        });
        await firstUpdate.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await oldConnection.RaiseClosedAsync(new IOException("connection ended"));
        await restoredUpdate.Task.WaitAsync(TimeSpan.FromSeconds(2));

        newConnection.SummaryRequests.Should().ContainSingle();
        newConnection.SummaryRequests[0].SubscriptionId.Should()
            .Be(oldConnection.SummaryRequests[0].SubscriptionId);

        subscription.Dispose();
    }

    private static MetricChannelRealtimeClient CreateChannelClient(
        IReadOnlyList<FakeMetricsHubConnection> connections,
        Action<Uri>? onUri = null)
    {
        int next = 0;
        return new MetricChannelRealtimeClient(
            new Uri("http://localhost:8080"),
            uri =>
            {
                onUri?.Invoke(uri);
                return connections[next++];
            },
            _ => TimeSpan.Zero);
    }

    private static MetricSystemRealtimeClient CreateSystemClient(
        IReadOnlyList<FakeMetricsHubConnection> connections,
        Action<Uri>? onUri = null)
    {
        int next = 0;
        return new MetricSystemRealtimeClient(
            new Uri("http://localhost:8080"),
            uri =>
            {
                onUri?.Invoke(uri);
                return connections[next++];
            },
            _ => TimeSpan.Zero);
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FakeMetricsHubConnection : IRealtimeHubConnection
    {
        private readonly Dictionary<string, Action<object>> _handlers = new(StringComparer.Ordinal);

        public HubConnectionState State { get; private set; } = HubConnectionState.Disconnected;

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public int StartFailuresRemaining { get; set; }

        public List<SystemMetricsSubscriptionRequest> SystemRequests { get; } = [];

        public List<ChannelsSummarySubscriptionRequest> SummaryRequests { get; } = [];

        public List<ChannelDetailSubscriptionRequest> DetailRequests { get; } = [];

        public List<Guid> UnsubscribedIds { get; } = [];

        public TaskCompletionSource Unsubscribed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event Func<Exception?, Task>? Reconnecting;

        public event Func<string?, Task>? Reconnected;

        public event Func<Exception?, Task>? Closed;

        public IDisposable On<T>(string methodName, Action<T> handler)
        {
            _handlers[methodName] = value => handler((T)value);
            return new DelegateDisposable(() => _handlers.Remove(methodName));
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            if (StartFailuresRemaining > 0)
            {
                StartFailuresRemaining--;
                throw new IOException("Connection unavailable");
            }

            State = HubConnectionState.Connected;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            StopCount++;
            State = HubConnectionState.Disconnected;
            Stopped.TrySetResult();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(string methodName, object? argument, CancellationToken cancellationToken)
        {
            object result = methodName switch
            {
                nameof(IMetricSystemHub.Subscribe) => SubscribeSystem((SystemMetricsSubscriptionRequest)argument!),
                nameof(IMetricChannelsHub.SubscribeSummary) => SubscribeSummary((ChannelsSummarySubscriptionRequest)argument!),
                nameof(IMetricChannelsHub.SubscribeDetail) => SubscribeDetail((ChannelDetailSubscriptionRequest)argument!),
                _ => throw new InvalidOperationException($"Unexpected hub method '{methodName}'.")
            };
            return Task.FromResult((T)result);
        }

        public Task InvokeAsync(string methodName, object? argument, CancellationToken cancellationToken)
        {
            if (methodName != nameof(IMetricSystemHub.Unsubscribe))
                throw new InvalidOperationException($"Unexpected hub method '{methodName}'.");
            UnsubscribedIds.Add((Guid)argument!);
            Unsubscribed.TrySetResult();
            return Task.CompletedTask;
        }

        public async Task RaiseReconnectingAsync(Exception? exception)
        {
            State = HubConnectionState.Reconnecting;
            if (Reconnecting is not null)
                await Reconnecting(exception);
        }

        public async Task RaiseReconnectedAsync()
        {
            State = HubConnectionState.Connected;
            if (Reconnected is not null)
                await Reconnected("new-connection");
        }

        public async Task RaiseClosedAsync(Exception? exception)
        {
            State = HubConnectionState.Disconnected;
            if (Closed is not null)
                await Closed(exception);
        }

        public void EmitSummary(TimeSpan interval, Guid? subscriptionId = null) =>
            _handlers[nameof(IMetricChannelsClient.ChannelsSummaryUpdated)]?.Invoke(
                new MetricsUpdate<ChannelsSummaryResponse>
                {
                    SubscriptionId = subscriptionId,
                    Interval = interval,
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    Data = new ChannelsSummaryResponse()
                });

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private MetricsSubscriptionAck SubscribeSystem(SystemMetricsSubscriptionRequest request)
        {
            SystemRequests.Add(request);
            _handlers[nameof(IMetricSystemClient.SystemMetricsUpdated)]?.Invoke(
                new MetricsUpdate<SystemMetricsResponse>
                {
                    SubscriptionId = request.SubscriptionId,
                    Interval = request.Interval ?? TimeSpan.FromSeconds(2),
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    Data = null!
                });
            return Ack(request.SubscriptionId, request.Interval);
        }

        private MetricsSubscriptionAck SubscribeSummary(ChannelsSummarySubscriptionRequest request)
        {
            SummaryRequests.Add(request);
            EmitSummary(request.Interval ?? TimeSpan.FromSeconds(2), request.SubscriptionId);
            return Ack(request.SubscriptionId, request.Interval);
        }

        private MetricsSubscriptionAck SubscribeDetail(ChannelDetailSubscriptionRequest request)
        {
            DetailRequests.Add(request);
            _handlers[nameof(IMetricChannelsClient.ChannelDetailUpdated)]?.Invoke(
                new ChannelDetailMetricsUpdate
                {
                    SubscriptionId = request.SubscriptionId,
                    Interval = request.Interval ?? TimeSpan.FromSeconds(2),
                    IncludeSubscribers = request.IncludeSubscribers,
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    Data = new ChannelMetricsResponse { ChannelPath = request.ChannelPath ?? string.Empty }
                });
            return Ack(request.SubscriptionId, request.Interval);
        }

        private static MetricsSubscriptionAck Ack(Guid id, TimeSpan? interval) => new()
        {
            SubscriptionId = id,
            Interval = interval ?? TimeSpan.FromSeconds(2)
        };
    }

    private sealed class DelegateDisposable(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
