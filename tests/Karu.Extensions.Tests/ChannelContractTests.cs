using System.Text.Json;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

/// <summary>The channel contract types of the SDK and their JSON (add-notifications design D8, tasks 5.1 and 5.4).</summary>
public sealed class ChannelContractTests
{
    static ChannelMessage Sample(string? email = null, string? link = "/catalogue/product/7") => new(
        "log", 12, "Catalogue.ProductAwaitsApproval", new ChannelRecipient("dev:manager.dev", "manager.dev", email),
        "Product Lamp awaits approval", "Product Lamp awaits approval", "catalogue.productAwaitsApproval", link);

    [Theory]
    [InlineData(null, "/catalogue/product/7")]
    [InlineData("manager@example.test", "/catalogue/product/7")]
    [InlineData(null, null)]
    [InlineData("manager@example.test", null)]
    public void A_message_round_trips_through_JSON_with_every_property_equal(string? email, string? link)
    {
        var message = Sample(email, link);
        var back = ChannelMessage.FromJson(JsonDocument.Parse(message.ToJson().GetRawText()).RootElement);
        Assert.Equal(message, back);
        Assert.Equal("log", back.Channel);
        Assert.Equal(12, back.NotificationId);
        Assert.Equal("Catalogue.ProductAwaitsApproval", back.Definition);
        Assert.Equal(new ChannelRecipient("dev:manager.dev", "manager.dev", email), back.Recipient);
        Assert.Equal(message.Subject, back.Subject);
        Assert.Equal(message.Body, back.Body);
        Assert.Equal("catalogue.productAwaitsApproval", back.MessageKey);
        Assert.Equal(link, back.Link);
    }

    [Fact]
    public void A_message_writes_null_email_and_link_explicitly()
    {
        Assert.Equal(
            """{"channel":"log","notificationId":12,"definition":"Catalogue.ProductAwaitsApproval","recipient":{"subject":"dev:manager.dev","displayName":"manager.dev","email":null},"subject":"Product Lamp awaits approval","body":"Product Lamp awaits approval","messageKey":"catalogue.productAwaitsApproval","link":"/catalogue/product/7"}""",
            Sample().ToJson().GetRawText());
        Assert.Equal(JsonValueKind.Null, Sample(link: null).ToJson().GetProperty("link").ValueKind);
    }

    [Fact]
    public void Text_with_unicode_and_quotes_survives_the_round_trip()
    {
        var message = Sample() with { Body = "Zażółć \"gęślą\" … <b>&</b>\nline 2", Subject = "Zażółć…" };
        var json = message.ToJson();
        Assert.Contains("…", json.GetRawText());
        Assert.Equal(message, ChannelMessage.FromJson(json));
    }

    [Fact]
    public void A_message_reads_a_missing_email_and_link_as_null()
    {
        using var doc = JsonDocument.Parse(
            """{"channel":"log","notificationId":1,"definition":"A.B","recipient":{"subject":"s","displayName":"n"},"subject":"x","body":"y","messageKey":"k"}""");
        var message = ChannelMessage.FromJson(doc.RootElement);
        Assert.Null(message.Recipient.Email);
        Assert.Null(message.Link);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"channel":"log"}""")]
    [InlineData("""{"channel":1,"notificationId":1,"definition":"A.B","recipient":{"subject":"s","displayName":"n"},"subject":"x","body":"y","messageKey":"k"}""")]
    [InlineData("""{"channel":"log","notificationId":"1","definition":"A.B","recipient":{"subject":"s","displayName":"n"},"subject":"x","body":"y","messageKey":"k"}""")]
    [InlineData("""{"channel":"log","notificationId":1,"definition":"A.B","recipient":{"subject":"s"},"subject":"x","body":"y","messageKey":"k"}""")]
    [InlineData("""{"channel":"log","notificationId":1,"definition":"A.B","recipient":{"subject":"s","displayName":"n","phone":"1"},"subject":"x","body":"y","messageKey":"k"}""")]
    [InlineData("""{"channel":"log","notificationId":1,"definition":"A.B","recipient":{"subject":"s","displayName":"n"},"subject":"x","body":"y","messageKey":"k","extra":1}""")]
    [InlineData("""{"channel":"","notificationId":1,"definition":"A.B","recipient":{"subject":"s","displayName":"n"},"subject":"x","body":"y","messageKey":"k"}""")]
    public void A_malformed_message_is_a_wire_format_error(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<WireFormatException>(() => ChannelMessage.FromJson(doc.RootElement));
    }

    [Fact]
    public void A_message_refuses_missing_parts()
    {
        var r = new ChannelRecipient("s", "n", null);
        Assert.Throws<ArgumentException>(() => new ChannelMessage("", 1, "A.B", r, "s", "b", "k", null));
        Assert.Throws<ArgumentException>(() => new ChannelMessage("c", 1, "", r, "s", "b", "k", null));
        Assert.Throws<ArgumentNullException>(() => new ChannelMessage("c", 1, "A.B", r, "s", null!, "k", null));
        Assert.Throws<ArgumentNullException>(() => new ChannelMessage("c", 1, "A.B", null!, "s", "b", "k", null));
        Assert.Throws<ArgumentException>(() => new ChannelRecipient("", "n", null));
    }

    [Fact]
    public void Results_round_trip_and_a_failed_result_needs_an_error_text()
    {
        var sent = ChannelResult.Sent();
        Assert.True(sent.IsSent);
        Assert.Null(sent.Error);
        Assert.Equal("""{"sent":true}""", sent.ToJson().GetRawText());
        var backSent = ChannelResult.FromJson(sent.ToJson());
        Assert.True(backSent.IsSent);
        Assert.Null(backSent.Error);

        var failed = ChannelResult.Failed("Mailbox full");
        Assert.False(failed.IsSent);
        Assert.Equal("""{"sent":false,"error":"Mailbox full"}""", failed.ToJson().GetRawText());
        var backFailed = ChannelResult.FromJson(JsonDocument.Parse(failed.ToJson().GetRawText()).RootElement);
        Assert.False(backFailed.IsSent);
        Assert.Equal("Mailbox full", backFailed.Error);

        Assert.Throws<ArgumentException>(() => ChannelResult.Failed(""));
        Assert.Throws<ArgumentException>(() => ChannelResult.Failed("  "));
        Assert.Throws<ArgumentException>(() => ChannelResult.Failed(null!));
    }

    [Theory]
    [InlineData("""{"sent":false}""")]
    [InlineData("""{"sent":false,"error":""}""")]
    [InlineData("""{"sent":false,"error":null}""")]
    [InlineData("""{"sent":true,"error":"x"}""")]
    [InlineData("""{"sent":"yes"}""")]
    [InlineData("""{"error":"x"}""")]
    [InlineData("""{"sent":true,"extra":1}""")]
    [InlineData("""true""")]
    public void A_malformed_result_is_a_wire_format_error(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<WireFormatException>(() => ChannelResult.FromJson(doc.RootElement));
    }

    [Fact]
    public void The_base_class_implements_the_interface()
    {
        Assert.True(typeof(INotificationChannel).IsAssignableFrom(typeof(NotificationChannel)));
        Assert.True(typeof(NotificationChannel).IsAbstract);
    }

    // 5.4: the adapter of the SDK README ("Notification channels"), kept identical to the documented one.

    [Fact]
    public async Task The_README_example_adapter_compiles_and_runs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-chan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var before = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(dir);
            INotificationChannel channel = new OutboxChannel();
            var noMail = await channel.SendAsync(Sample(), CancellationToken.None);
            Assert.False(noMail.IsSent);
            Assert.Equal("The recipient has no email address.", noMail.Error);

            var sent = await channel.SendAsync(Sample("manager@example.test"), CancellationToken.None);
            Assert.True(sent.IsSent);
            Assert.Equal($"manager@example.test\tProduct Lamp awaits approval\t/catalogue/product/7{Environment.NewLine}",
                File.ReadAllText(Path.Combine(dir, "outbox.tsv")));
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void The_README_documents_the_example_verbatim()
    {
        var readme = File.ReadAllText(Path.Combine(Fixture.Root, "..", "..", "..", "src", "Karu.Extensions.Sdk", "README.md"));
        Assert.Contains("## Notification channels", readme);
        Assert.Contains("public sealed class OutboxChannel : NotificationChannel", readme);
        Assert.Contains("outbox: { adapter: OutboxChannel }", readme);
        Assert.Contains("ChannelResult.Failed(\"The recipient has no email address.\")", readme);
    }

    public sealed class OutboxChannel : NotificationChannel
    {
        public override async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
        {
            if (message.Recipient.Email is not { } address)
                return ChannelResult.Failed("The recipient has no email address.");
            try
            {
                var line = $"{address}\t{message.Subject}\t{message.Link}{Environment.NewLine}";
                await File.AppendAllTextAsync("outbox.tsv", line, cancellationToken);
                return ChannelResult.Sent();
            }
            catch (IOException e)
            {
                return ChannelResult.Failed(e.Message);
            }
        }
    }
}
