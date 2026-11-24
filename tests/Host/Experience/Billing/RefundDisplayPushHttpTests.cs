using System.Net;
using System.Text.Json;
using ALKAROS.Host.DualScreen;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ALKAROS.Host.Experience.Billing.Tests;

public sealed partial class PaymentRefundHttpTests
{
    [Fact]
    public async Task AskingForARefundTellsTheCustomerDisplay()
    {
        var seeded = await _database.SeedBillAsync();
        var paymentId = await CashPaymentAsync(seeded.BillId, 250m);
        await OpenSessionAsync(_cashierId);
        var hub = new DisplayHub();
        await using var app = await StartWithHubAsync(hub);
        using var client = CreateClient(app);

        await RequestAsync(client, seeded.BillId, paymentId, "Müşteri vazgeçti");

        AssertPaymentChangedPush(Assert.Single(hub.Pushes));
    }

    [Fact]
    public async Task ApprovingARefundTellsTheCustomerDisplay()
    {
        var seeded = await _database.SeedBillAsync();
        var paymentId = await CashPaymentAsync(seeded.BillId, 250m);
        await OpenSessionAsync(_cashierId);
        var hub = new DisplayHub();
        await using var app = await StartWithHubAsync(hub);
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Müşteri vazgeçti");

        await DecideAsync(client, request.RequestId, "approve", _managerCookie);

        Assert.Equal(2, hub.Pushes.Count);
        AssertPaymentChangedPush(hub.Pushes[^1]);
    }

    [Fact]
    public async Task ApprovingARefundWithTheManagersPasswordAtTheTillTellsTheCustomerDisplay()
    {
        var manager = await ManagerWithPasswordAsync("push-manager", "payments.refund.approve");
        var seeded = await _database.SeedBillAsync();
        var paymentId = await CashPaymentAsync(seeded.BillId, 250m);
        await OpenSessionAsync(_cashierId);
        var hub = new DisplayHub();
        await using var app = await StartWithHubAsync(hub);
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Müşteri vazgeçti");

        using var response = await ApproveInPlaceAsync(client, request.RequestId, manager.Username, InPlacePassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, hub.Pushes.Count);
        AssertPaymentChangedPush(hub.Pushes[^1]);
    }

    [Fact]
    public async Task CompletingACardRefundByHandTellsTheCustomerDisplay()
    {
        var seeded = await _database.SeedBillAsync();
        var paymentId = await CardPaymentAsync(seeded.BillId, 250m);
        await OpenSessionAsync(_cashierId);
        var hub = new DisplayHub();
        await using var app = await StartWithHubAsync(hub);
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Müşteri vazgeçti");
        await DecideAsync(client, request.RequestId, "approve", _managerCookie);
        var before = hub.Pushes.Count;

        using var complete = await client.SendAsync(
            Post($"refund-requests/{request.RequestId:D}/complete", _cashierCookie, new RefundCompleteInputV1("POS-1202", null)));

        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal(before + 1, hub.Pushes.Count);
        AssertPaymentChangedPush(hub.Pushes[^1]);
    }

    [Fact]
    public async Task ARefundStillSucceedsWhenTheCustomerDisplayCannotBeReached()
    {
        var seeded = await _database.SeedBillAsync();
        var paymentId = await CashPaymentAsync(seeded.BillId, 250m);
        await OpenSessionAsync(_cashierId);
        var hub = new DisplayHub { Fails = true };
        await using var app = await StartWithHubAsync(hub);
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Müşteri vazgeçti");

        var approved = await DecideAsync(client, request.RequestId, "approve", _managerCookie);

        Assert.Equal("Completed", approved.Status);
        Assert.Equal(2, hub.Pushes.Count);
    }

    private void AssertPaymentChangedPush((string Group, string Method, string Argument) push)
    {
        Assert.Equal(DualScreenApplication.TerminalGroup(_terminalId), push.Group);
        Assert.Equal(CustomerDisplayHub.SnapshotChanged, push.Method);
        Assert.Contains("PaymentChanged", push.Argument);
    }

    private async Task<WebApplication> StartWithHubAsync(IHubContext<CustomerDisplayHub> hub)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(Npgsql.NpgsqlDataSource.Create(_database.ConnectionString));
        builder.Services.AddBillingSplitExperience();
        builder.Services.AddSingleton(hub);
        var app = builder.Build();
        app.MapBillingSplitApi();
        await app.StartAsync();
        return app;
    }

    private sealed class DisplayHub : IHubContext<CustomerDisplayHub>
    {
        public List<(string Group, string Method, string Argument)> Pushes { get; } = [];

        public bool Fails { get; init; }

        public IHubClients Clients => new DisplayClients(Pushes, Fails);

        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class DisplayClients(List<(string Group, string Method, string Argument)> pushes, bool fails) : IHubClients
    {
        public IClientProxy Group(string groupName) => new DisplayProxy(groupName, pushes, fails);

        public IClientProxy All => throw new NotSupportedException();

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Client(string connectionId) => throw new NotSupportedException();

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IClientProxy User(string userId) => throw new NotSupportedException();

        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class DisplayProxy(string group, List<(string Group, string Method, string Argument)> pushes, bool fails) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            pushes.Add((group, method, JsonSerializer.Serialize(args[0])));
            return fails ? throw new InvalidOperationException("The display connection is down.") : Task.CompletedTask;
        }
    }
}
