using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Desk;
using Desk.Api;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Desk.Tests;

public class ApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public ApiTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Meta_uses_the_single_product_name_and_approval_is_logged()
    {
        using var client = _factory.CreateClient();
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var meta = await client.GetFromJsonAsync<JsonElement>("/api/meta");
        Assert.Equal(ProductInfo.Name, meta.GetProperty("name").GetString());
        Assert.Equal(ProductInfo.Disclaimer, meta.GetProperty("disclaimer").GetString());

        var ladder = await client.GetFromJsonAsync<JsonElement>("/api/ladder/harbour");
        Assert.Equal(10, ladder.GetProperty("days").GetArrayLength());

        var actions = await client.GetFromJsonAsync<JsonElement>("/api/actions");
        Assert.True(actions.GetArrayLength() > 0);
        var pending = actions.EnumerateArray().First(item => item.GetProperty("status").GetString() == "pending");
        var id = pending.GetProperty("id").GetString();
        var approved = await client.PostAsJsonAsync($"/api/actions/{id}/approve", new DecisionBody("Test reviewer", "Looks right"));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var body = await approved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("approved", body.GetProperty("status").GetString());

        var again = await client.PostAsJsonAsync($"/api/actions/{id}/approve", new DecisionBody("Test reviewer", "Again"));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        var log = await client.GetFromJsonAsync<JsonElement>("/api/governance");
        Assert.True(log.GetProperty("intact").GetBoolean());
        Assert.Contains(log.GetProperty("entries").EnumerateArray(), entry => entry.GetProperty("eventType").GetString() == "action_approved");
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"desk-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:App", $"Data Source={_db}");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (File.Exists(_db))
        {
            File.Delete(_db);
        }
    }
}
