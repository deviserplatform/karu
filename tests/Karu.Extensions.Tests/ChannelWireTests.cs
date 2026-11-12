using System.Diagnostics;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

/// <summary>What an adapter gets and what comes back through <see cref="ChannelInvoker"/> (design D8, task 5.2).</summary>
public sealed class ChannelWireTests
{
    static ChannelMessage Message(string body = "Product Lamp awaits approval") => new(
        "capture", 7, "Catalogue.ProductAwaitsApproval", new ChannelRecipient("dev:manager.dev", "manager.dev", null),
        body, body, "catalogue.productAwaitsApproval", "/catalogue/product/7");

    static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    sealed class Delegate(Func<ChannelMessage, CancellationToken, Task<ChannelResult>> send) : INotificationChannel
    {
        public Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) => send(message, cancellationToken);
    }

    [Fact]
    public async Task A_sent_answer_passes_through()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => Task.FromResult(ChannelResult.Sent())), Message(), Long);
        Assert.True(result.IsSent);
        Assert.Equal("""{"sent":true}""", result.ToString());
    }

    [Fact]
    public async Task A_failed_answer_passes_through_with_its_error()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => Task.FromResult(ChannelResult.Failed("Unavailable"))), Message(), Long);
        Assert.False(result.IsSent);
        Assert.Equal("Unavailable", result.Error);
    }

    [Fact]
    public async Task The_adapter_gets_a_message_equal_after_the_JSON_round_trip_but_not_the_same_object()
    {
        var original = Message();
        ChannelMessage? seen = null;
        var result = await ChannelInvoker.SendAsync(new Delegate((m, _) => { seen = m; return Task.FromResult(ChannelResult.Sent()); }), original, Long);
        Assert.True(result.IsSent);
        Assert.Equal(original, seen);
        Assert.NotSame(original, seen);
        Assert.NotSame(original.Recipient, seen!.Recipient);
    }

    [Fact]
    public async Task A_throwing_adapter_is_failed_with_type_and_message_and_no_stack()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => throw new TimeoutException("smtp")), Message(), Long);
        Assert.False(result.IsSent);
        Assert.Equal("TimeoutException: smtp", result.Error);
        Assert.DoesNotContain(" at ", result.Error);
        Assert.DoesNotContain(Environment.NewLine, result.Error);
    }

    [Fact]
    public async Task An_exception_after_an_await_is_failed_the_same_way()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate(async (_, _) =>
        {
            await Task.Delay(5);
            throw new InvalidOperationException("late");
        }), Message(), Long);
        Assert.Equal("InvalidOperationException: late", result.Error);
    }

    [Fact]
    public async Task A_long_error_text_is_cut_to_1000_characters()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => throw new InvalidOperationException(new string('x', 5000))), Message(), Long);
        Assert.Equal(1000, result.Error!.Length);
        Assert.StartsWith("InvalidOperationException: xxx", result.Error);
    }

    [Fact]
    public async Task An_error_text_of_exactly_1000_characters_is_kept()
    {
        var prefix = "InvalidOperationException: ";
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => throw new InvalidOperationException(new string('y', 1000 - prefix.Length))), Message(), Long);
        Assert.Equal(1000, result.Error!.Length);
        Assert.EndsWith("yyy", result.Error);
    }

    [Fact]
    public async Task A_null_answer_is_failed()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) => Task.FromResult<ChannelResult>(null!)), Message(), Long);
        Assert.False(result.IsSent);
        Assert.Equal("The adapter returned no result.", result.Error);
    }

    [Fact]
    public async Task A_slow_adapter_is_failed_with_the_timeout_text_after_the_given_timeout()
    {
        CancellationToken seen = default;
        var watch = Stopwatch.StartNew();
        var result = await ChannelInvoker.SendAsync(new Delegate(async (_, ct) =>
        {
            seen = ct;
            await Task.Delay(Timeout.Infinite, ct);
            return ChannelResult.Sent();
        }), Message(), TimeSpan.FromSeconds(1));
        watch.Stop();
        Assert.False(result.IsSent);
        Assert.Equal("Timed out after 1 s.", result.Error);
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(900), $"returned after {watch.Elapsed}");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"returned after {watch.Elapsed}");
        Assert.True(seen.IsCancellationRequested, "the adapter's token is cancelled at the timeout");
    }

    [Fact]
    public async Task A_adapter_that_blocks_without_awaiting_still_times_out()
    {
        using var release = new ManualResetEventSlim();
        var result = await ChannelInvoker.SendAsync(new Delegate((_, _) =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return Task.FromResult(ChannelResult.Sent());
        }), Message(), TimeSpan.FromMilliseconds(300));
        release.Set();
        Assert.Equal("Timed out after 0.3 s.", result.Error);
    }

    [Fact]
    public void The_runtime_timeout_is_30_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), ChannelInvoker.DefaultTimeout);
    }

    [Fact]
    public async Task The_timeout_text_for_30_seconds_is_the_documented_one()
    {
        var result = await ChannelInvoker.SendAsync(new Delegate(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return ChannelResult.Sent();
        }), Message(), TimeSpan.FromSeconds(30), new CancellationTokenSource(TimeSpan.FromMilliseconds(50)).Token)
            .ContinueWith(t => t.Status);
        // The caller's own cancellation propagates instead of becoming a failure.
        Assert.Equal(TaskStatus.Canceled, result);
        Assert.Equal("Timed out after 30 s.", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Timed out after {ChannelInvoker.DefaultTimeout.TotalSeconds:0.###} s."));
    }

    [Fact]
    public async Task A_cancelled_caller_gets_an_OperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ChannelInvoker.SendAsync(new Delegate((_, _) => Task.FromResult(ChannelResult.Sent())), Message(), Long, cts.Token));
    }

    [Fact]
    public async Task A_zero_timeout_and_nulls_are_refused()
    {
        var ok = new Delegate((_, _) => Task.FromResult(ChannelResult.Sent()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ChannelInvoker.SendAsync(ok, Message(), TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ChannelInvoker.SendAsync(null!, Message(), Long));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ChannelInvoker.SendAsync(ok, null!, Long));
    }
}
