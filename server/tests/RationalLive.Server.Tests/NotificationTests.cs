using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RationalLive.Server.Tests;

public sealed class NotificationTests : IDisposable
{
    private readonly TestServer _server = new();
    public void Dispose() => _server.Dispose();

    private static async Task<List<CustomerApi.MessageDto>> Messages(HttpClient phone, string query = "") =>
        (await phone.GetFromJsonAsync<List<CustomerApi.MessageDto>>("/api/messages" + query))!;

    [Fact]
    public async Task A_notification_reaches_every_phone_of_the_customer_and_nobody_else()
    {
        await _server.AddCustomer("acme");
        await _server.AddCustomer("other");
        var phone = await _server.Phone("acme", "a1");
        await _server.Phone("acme", "a2");
        var other = await _server.Phone("other", "o1");

        var sent = await _server.Send(new { usernames = new[] { "ACME", "ghost" }, title = "Γειά", body = "Η παραγγελία σας" });
        Assert.Equal((1, 2, false), (sent.Recipients, sent.Phones, sent.Duplicate));
        Assert.Equal(["ghost"], sent.UnknownUsernames);

        await _server.Dispatch();
        Assert.Equal(["ExponentPushToken[a1]", "ExponentPushToken[a2]"],
            _server.Expo.Sent.Select(m => m.GetProperty("to").GetString()));
        var message = Assert.Single(await Messages(phone));
        Assert.Equal(("Γειά", "Η παραγγελία σας", false), (message.Title, message.Body, message.Read));
        Assert.Equal(message.Id, _server.Expo.Sent[0].GetProperty("data").GetProperty("messageId").GetInt32());

        Assert.Empty(await Messages(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/messages/{message.Id}")).StatusCode);
        await other.PostAsync($"/api/messages/{message.Id}/read", null);
        Assert.False((await Messages(phone))[0].Read);
        await phone.PostAsync($"/api/messages/{message.Id}/read", null);
        Assert.True((await Messages(phone))[0].Read);
    }

    [Fact]
    public async Task Sent_time_is_marked_as_utc()
    {
        await _server.AddCustomer("acme");
        await _server.Send(new { all = true, title = "t", body = "b" });
        var json = await (await _server.Phone("acme")).GetFromJsonAsync<JsonElement>("/api/messages");
        Assert.Equal("2027-01-04T09:00:00Z", json[0].GetProperty("sentUtc").GetString());
    }

    [Fact]
    public async Task Sending_to_all_skips_blocked_customers()
    {
        await _server.AddCustomer("a");
        await _server.AddCustomer("b");
        await _server.AddCustomer("c");
        await _server.Admin().PutAsJsonAsync("/api/admin/customers/c", new { isActive = false });
        Assert.Equal(2, (await _server.Send(new { all = true, title = "t", body = "b" })).Recipients);
    }

    [Theory]
    [InlineData("""{"title":"t","body":"b"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"all":true,"usernames":["a"],"title":"t","body":"b"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"all":true,"title":"","body":"b"}""", HttpStatusCode.BadRequest)]
    [InlineData("""{"usernames":["ghost"],"title":"t","body":"b"}""", HttpStatusCode.NotFound)]
    public async Task Bad_requests_are_refused(string json, HttpStatusCode expected)
    {
        var response = await _server.Admin().PostAsync("/api/admin/notifications",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Repeating_a_reference_sends_only_once()
    {
        await _server.AddCustomer("acme");
        await _server.Phone("acme", "a1");
        var request = new { all = true, title = "t", body = "b", reference = "order-17" };
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _server.Send(request)));
        Assert.Single(results, r => !r.Duplicate);
        Assert.Single(results.Select(r => r.Id).Distinct());
        await _server.Dispatch();
        Assert.Single(_server.Expo.Sent);
    }

    [Fact]
    public async Task Older_messages_are_paged()
    {
        await _server.AddCustomer("acme");
        for (var i = 0; i < 55; i++) await _server.Send(new { all = true, title = $"{i}", body = "b" });
        var phone = await _server.Phone("acme");
        var first = await Messages(phone);
        Assert.Equal((50, "54"), (first.Count, first[0].Title));
        Assert.Equal(["4", "3", "2", "1", "0"], (await Messages(phone, $"?before={first[^1].Id}")).Select(m => m.Title));
    }

    [Fact]
    public async Task Pushes_are_retried_when_expo_is_down()
    {
        await _server.AddCustomer("acme");
        await _server.Phone("acme", "a1");
        var id = (await _server.Send(new { all = true, title = "t", body = "b" })).Id;
        _server.Expo.SendStatus = HttpStatusCode.ServiceUnavailable;
        await _server.Dispatch();
        Assert.Equal(1, await _server.Pushes(id, "queued"));

        _server.Expo.SendStatus = HttpStatusCode.OK;
        _server.Clock.Now += TimeSpan.FromMinutes(1);
        await _server.Dispatch();
        Assert.Equal(1, await _server.Pushes(id, "accepted"));
        Assert.Single(_server.Expo.Sent);
    }

    [Fact]
    public async Task Large_sends_are_split_into_batches()
    {
        await _server.AddCustomer("acme");
        for (var i = 0; i < 105; i++) await _server.Phone("acme", $"t{i}");
        await _server.Send(new { all = true, title = "t", body = "b" });
        await _server.Dispatch();
        Assert.Equal(105, _server.Expo.Sent.Select(m => m.GetProperty("to").GetString()).Distinct().Count());
    }

    [Fact]
    public async Task Receipts_decide_the_outcome_and_dead_phones_are_dropped()
    {
        await _server.AddCustomer("acme");
        await _server.Phone("acme", "good");
        await _server.Phone("acme", "removed");
        await _server.Phone("acme", "gone");
        _server.Expo.SendError = t => t.Contains("gone") ? "DeviceNotRegistered" : null;
        var id = (await _server.Send(new { all = true, title = "t", body = "b" })).Id;
        await _server.Dispatch();
        Assert.Equal((2, 1), (await _server.Pushes(id, "accepted"), await _server.Pushes(id, "failed")));

        _server.Expo.Receipts["ticket-1"] = new { status = "ok" };
        _server.Expo.Receipts["ticket-2"] = new { status = "error", message = "x", details = new { error = "DeviceNotRegistered" } };
        _server.Clock.Now += TimeSpan.FromMinutes(16);
        await _server.Dispatch();
        Assert.Equal((1, 2), (await _server.Pushes(id, "sent"), await _server.Pushes(id, "failed")));
        Assert.Equal(1, (await _server.Send(new { all = true, title = "t2", body = "b" })).Phones);
    }

    [Fact]
    public async Task A_phone_that_changes_customer_gets_only_the_new_ones_pushes()
    {
        await _server.AddCustomer("first");
        await _server.AddCustomer("second");
        await _server.Phone("first", "shared");
        await _server.Phone("second", "shared");
        Assert.Equal(0, (await _server.Send(new { usernames = new[] { "first" }, title = "t", body = "b" })).Phones);
        Assert.Equal(1, (await _server.Send(new { usernames = new[] { "second" }, title = "t", body = "b" })).Phones);
    }

    [Fact]
    public async Task Logging_out_cancels_waiting_pushes()
    {
        await _server.AddCustomer("acme");
        var phone = await _server.Phone("acme", "a1");
        await _server.Send(new { all = true, title = "t", body = "b" });
        await phone.PostAsync("/api/logout", null);
        await _server.Dispatch();
        Assert.Empty(_server.Expo.Sent);
    }

    [Fact]
    public async Task Logging_out_while_a_batch_is_being_sent_does_not_disturb_the_others()
    {
        await _server.AddCustomer("acme");
        var leaving = await _server.Phone("acme", "a1");
        await _server.Phone("acme", "a2");
        var id = (await _server.Send(new { all = true, title = "t", body = "b" })).Id;
        _server.Expo.DuringSend = () => leaving.PostAsync("/api/logout", null);
        await _server.Dispatch();
        Assert.Equal(1, await _server.Pushes(id, "accepted"));
        Assert.Equal(2, _server.Expo.Sent.Count);
    }

    [Fact]
    public async Task Malformed_push_tokens_are_refused()
    {
        await _server.AddCustomer("acme");
        var phone = await _server.Phone("acme");
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.PutAsJsonAsync("/api/device", new { pushToken = "nonsense" })).StatusCode);
    }
}
