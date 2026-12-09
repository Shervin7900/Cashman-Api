using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Cashman.Api.Tests;

public sealed class ApiFlowTests(CashmanApiFactory factory) : IClassFixture<CashmanApiFactory>
{
    private static async Task<(HttpClient Client, JsonNode Profile)> RegisterAsync(CashmanApiFactory factory, string name = "Api Tester")
    {
        var client = factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@cashman.app";

        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = "Cashman1234",
            displayName = name,
            homeCurrency = "IRR"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body["data"]!["token"]!.GetValue<string>());

        return (client, body["data"]!["profile"]!);
    }

    [Fact]
    public async Task Register_returns_token_and_profile()
    {
        var (client, profile) = await RegisterAsync(factory);

        profile["email"]!.GetValue<string>().Should().EndWith("@cashman.app");
        profile["avatarInitials"]!.GetValue<string>().Should().HaveLength(2);

        var me = await client.GetAsync("/api/auth/me");
        me.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = JsonNode.Parse(await me.Content.ReadAsStringAsync())!;
        body["data"]!["stats"]!["transactions"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task Transactions_feed_the_month_ledger_and_dashboard()
    {
        var (client, _) = await RegisterAsync(factory);

        (await client.PostAsJsonAsync("/api/transactions", new
        {
            kind = "income", amount = 50_000_000m, categorySlug = "salary", note = "Salary"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await client.PostAsJsonAsync("/api/transactions", new
        {
            kind = "expense", amount = 2_000_000m, categorySlug = "groceries", note = "Shop"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var list = JsonNode.Parse(await (await client.GetAsync("/api/transactions")).Content.ReadAsStringAsync())!;
        list["data"]!["totalCount"]!.GetValue<int>().Should().Be(2);
        list["data"]!["totalSpentIrr"]!.GetValue<decimal>().Should().Be(2_000_000m);
        list["data"]!["totalIncomeIrr"]!.GetValue<decimal>().Should().Be(50_000_000m);
        list["data"]!["groups"]!.AsArray().Should().HaveCount(1);

        var dashboard = await client.GetAsync("/api/dashboard");
        dashboard.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = JsonNode.Parse(await dashboard.Content.ReadAsStringAsync())!;
        body["data"]!["owner"]!["displayName"]!.GetValue<string>().Should().Be("Api Tester");
        body["data"]!["stats"]!["spentIrr"]!.GetValue<decimal>().Should().Be(2_000_000m);
    }

    [Fact]
    public async Task Budgets_are_unique_per_category_and_report_status()
    {
        var (client, _) = await RegisterAsync(factory);

        var create = await client.PostAsJsonAsync("/api/budgets", new
        {
            categorySlug = "dining", monthlyLimitIrr = 5_000_000m, rollover = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);

        var duplicate = await client.PostAsJsonAsync("/api/budgets", new
        {
            categorySlug = "dining", monthlyLimitIrr = 9_000_000m
        });
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var overview = JsonNode.Parse(await (await client.GetAsync("/api/budgets/overview")).Content.ReadAsStringAsync())!;
        overview["data"]!["totalLimitIrr"]!.GetValue<decimal>().Should().Be(5_000_000m);
        overview["data"]!["status"]!.GetValue<string>().Should().Be("onTrack");
        overview["data"]!["categories"]!.AsArray().Should().HaveCount(1);
    }

    [Fact]
    public async Task Sync_push_applies_then_skips_stale_clients()
    {
        var (client, _) = await RegisterAsync(factory);
        var id = Guid.NewGuid();

        var first = await client.PostAsJsonAsync("/api/sync/push", new
        {
            items = new[]
            {
                new
                {
                    id, kind = "expense", amountIrr = 750_000m, categorySlug = "transport",
                    note = "Offline taxi", clientUpdatedAt = "2026-11-18T10:00:00Z"
                }
            }
        });
        first.StatusCode.Should().Be(HttpStatusCode.OK);

        var firstBody = JsonNode.Parse(await first.Content.ReadAsStringAsync())!;
        firstBody["data"]!["applied"]!.AsArray().Should().HaveCount(1);

        var stale = await client.PostAsJsonAsync("/api/sync/push", new
        {
            items = new[]
            {
                new
                {
                    id, kind = "expense", amountIrr = 900_000m, categorySlug = "transport",
                    clientUpdatedAt = "2026-11-17T10:00:00Z"
                }
            }
        });

        var staleBody = JsonNode.Parse(await stale.Content.ReadAsStringAsync())!;
        staleBody["data"]!["skipped"]!.AsArray().Should().HaveCount(1);
        staleBody["data"]!["applied"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task Unauthenticated_calls_are_rejected()
    {
        var client = factory.CreateClient();

        (await client.GetAsync("/api/dashboard")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/transactions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
