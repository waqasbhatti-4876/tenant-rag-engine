using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using TenantRag.Application.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Agents;

namespace TenantRag.McpServer.IntegrationTests;

public sealed class McpServerTests(McpFactory server) : IClassFixture<McpFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<CallToolResult> CallAsync(RunIdentity identity, string tool)
    {
        await using var client = await server.ConnectAsync(McpFactory.Token(identity));
        return await client.CallToolAsync(tool, cancellationToken: Ct);
    }

    private static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    // ---- What an agent sees ----

    [Theory]
    [InlineData(AgentNames.Valuation)]
    [InlineData(AgentNames.Compliance)]
    [InlineData(AgentNames.Income)]
    public async Task A_specialist_sees_get_deal_without_any_parameter(string agent)
    {
        var scene = await server.SeedAsync();
        await using var client = await server.ConnectAsync(McpFactory.Token(scene.As(agent)));

        var tool = Assert.Single(await client.ListToolsAsync(cancellationToken: Ct));

        Assert.Equal(ToolNames.GetDeal, tool.Name);
        Assert.Empty(tool.JsonSchema.GetProperty("properties").EnumerateObject());
    }

    [Fact]
    public async Task A_token_for_another_tool_does_not_show_get_deal()
    {
        var scene = await server.SeedAsync();
        var executor = scene.As(AgentNames.Executor, UserRole.TenantReviewer);
        await using var client = await server.ConnectAsync(McpFactory.Token(executor));

        Assert.DoesNotContain(await client.ListToolsAsync(cancellationToken: Ct), tool =>
            tool.Name == ToolNames.GetDeal
        );
    }

    [Fact]
    public async Task Get_deal_returns_the_figures_and_the_documents_of_the_deal()
    {
        var scene = await server.SeedAsync();

        var result = await CallAsync(scene.As(AgentNames.Compliance), ToolNames.GetDeal);

        Assert.NotEqual(true, result.IsError);
        var expected = """
            {
              "reference": "CF-4092",
              "name": "Harbour Court",
              "borrowerName": "Harbour Holdings",
              "propertyType": "Office",
              "city": "Rotterdam",
              "floorAreaM2": 1200,
              "purchasePrice": 3100000,
              "loanAmount": 2500000,
              "statedNoi": 230000,
              "currency": "USD",
              "annualRate": 0.065,
              "amortizationYears": 25,
              "documents": [
                { "fileName": "a-kyc.pdf", "kind": "Kyc", "status": "Uploaded", "pages": null },
                { "fileName": "b-valuation.pdf", "kind": "Valuation", "status": "Uploaded", "pages": null }
              ]
            }
            """;
        using var want = JsonDocument.Parse(expected);
        using var got = JsonDocument.Parse(Text(result));
        Assert.True(JsonElement.DeepEquals(want.RootElement, got.RootElement), Text(result));
    }

    // ---- What is refused ----

    [Theory]
    [InlineData(AgentNames.Executor, ToolNames.GetDeal)]
    [InlineData(AgentNames.Compliance, ToolNames.ExecuteDecision)]
    public async Task A_tool_that_is_not_in_the_token_is_refused_and_logged_but_not_counted(
        string agent,
        string tool
    )
    {
        var scene = await server.SeedAsync();

        var error = await Assert.ThrowsAnyAsync<McpException>(() =>
            CallAsync(scene.As(agent, UserRole.TenantReviewer), tool)
        );

        Assert.Contains("forbidden", error.Message, StringComparison.OrdinalIgnoreCase);
        var entry = Assert.Single(await server.AuditAsync(scene));
        Assert.Equal(AuditAction.ToolDenied, entry.Action);
        Assert.Equal(AuditActorType.Agent, entry.ActorType);
        Assert.Equal((scene.DealId, scene.RunId), (entry.DealId!.Value, entry.RunId!.Value));
        Assert.Equal((agent, tool), AgentAndTool(entry));
        Assert.Equal((0, 0), await server.CallsAsync(scene, AgentNames.Compliance));
    }

    [Theory]
    [InlineData(ToolNames.GetPropertyComparables, ToolNames.GetPropertyComparables)]
    // A name that the model made up, perhaps from a document, does not go in the log.
    [InlineData("secret text from a document", "unknown")]
    public async Task A_tool_that_the_server_does_not_have_is_refused_and_logged_too(
        string tool,
        string logged
    )
    {
        var scene = await server.SeedAsync();

        var result = await CallAsync(scene.As(AgentNames.Compliance), tool);

        Assert.True(result.IsError);
        Assert.Equal("You do not have this tool.", Text(result));
        var entry = Assert.Single(await server.AuditAsync(scene));
        Assert.Equal(("compliance", logged), AgentAndTool(entry));
        Assert.Equal((0, 0), await server.CallsAsync(scene, AgentNames.Compliance));
    }

    [Fact]
    public async Task An_allowed_call_is_not_logged_as_denied()
    {
        var scene = await server.SeedAsync();

        await CallAsync(scene.As(AgentNames.Compliance), ToolNames.GetDeal);

        Assert.Empty(await server.AuditAsync(scene));
    }

    private static (string?, string?) AgentAndTool(AuditEntry entry)
    {
        using var data = JsonDocument.Parse(entry.Data!);
        return (
            data.RootElement.GetProperty("agent").GetString(),
            data.RootElement.GetProperty("tool").GetString()
        );
    }

    [Fact]
    public async Task Without_a_valid_run_token_nothing_answers()
    {
        var identity = (await server.SeedAsync()).As(AgentNames.Compliance);

        Assert.Equal(HttpStatusCode.OK, await PostAsync(McpFactory.Token(identity)));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(null));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PostAsync(
                McpFactory.Token(identity, key: "another-key-0123456789-0123456789-abc")
            )
        );
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PostAsync(McpFactory.Token(identity, age: TimeSpan.FromMinutes(6)))
        );
        // A login token of the Api, even if both had the same key.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PostAsync(Handmade("tenant-rag", "tenant-rag-api", identity.TenantId))
        );
        // Signed correctly, but it does not say which run and deal.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PostAsync(Handmade(RunTokens.Issuer, RunTokens.Audience, identity.TenantId))
        );
    }

    private static string Handmade(string issuer, string audience, Guid tenantId) =>
        new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                Expires = DateTime.UtcNow.AddMinutes(5),
                Subject = new ClaimsIdentity([
                    new Claim(RunClaimTypes.UserId, Guid.CreateVersion7().ToString()),
                    new Claim(RunClaimTypes.Role, nameof(UserRole.TenantAdmin)),
                    new Claim(RunClaimTypes.TenantId, tenantId.ToString()),
                    new Claim(RunClaimTypes.Tools, ToolNames.GetDeal),
                ]),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(McpFactory.SigningKey)),
                    SecurityAlgorithms.HmacSha256
                ),
            }
        );

    private async Task<HttpStatusCode> PostAsync(string? token)
    {
        using var http = server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(
                new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "tools/list",
                }
            ),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, Ct);
        return response.StatusCode;
    }

    [Fact]
    public async Task A_token_that_mixes_two_tenants_reaches_nothing()
    {
        var mine = await server.SeedAsync();
        var theirs = await server.SeedAsync();

        // Even if the Worker made a mistake: the database only shows the tenant of the token.
        var theirRun = await CallAsync(
            theirs.As(AgentNames.Compliance) with
            {
                TenantId = mine.TenantId,
            },
            ToolNames.GetDeal
        );
        var theirDeal = await CallAsync(
            mine.As(AgentNames.Compliance) with
            {
                DealId = theirs.DealId,
            },
            ToolNames.GetDeal
        );

        Assert.Equal((true, "This run is not active. Stop."), (theirRun.IsError, Text(theirRun)));
        Assert.Equal((true, "This run is not active. Stop."), (theirDeal.IsError, Text(theirDeal)));
        Assert.Equal((0, 0), await server.CallsAsync(theirs, AgentNames.Compliance));
        Assert.Equal((0, 0), await server.CallsAsync(mine, AgentNames.Compliance));
    }

    // ---- Counting ----

    [Fact]
    public async Task A_step_stops_at_its_limit_and_the_other_steps_go_on()
    {
        var scene = await server.SeedAsync();
        var compliance = scene.As(AgentNames.Compliance);
        for (var i = 0; i < McpFactory.CallsPerStep; i++)
            Assert.NotEqual(true, (await CallAsync(compliance, ToolNames.GetDeal)).IsError);

        var refused = await CallAsync(compliance, ToolNames.GetDeal);
        var other = await CallAsync(scene.As(AgentNames.Income), ToolNames.GetDeal);

        Assert.True(refused.IsError);
        Assert.Equal("Tool call limit reached. Answer with what you have.", Text(refused));
        Assert.NotEqual(true, other.IsError);
        Assert.Equal((4, 3), await server.CallsAsync(scene, AgentNames.Compliance));
    }

    [Fact]
    public async Task Calls_at_the_same_moment_never_pass_the_limit_of_the_run()
    {
        var scene = await server.SeedAsync();
        string[] agents = [AgentNames.Valuation, AgentNames.Compliance, AgentNames.Income];

        // 3 agents x 3 calls = 9, and the run allows 5.
        var results = await Task.WhenAll(
            agents
                .SelectMany(agent => Enumerable.Repeat(agent, McpFactory.CallsPerStep))
                .Select(agent => CallAsync(scene.As(agent), ToolNames.GetDeal))
        );

        Assert.Equal(McpFactory.CallsPerRun, results.Count(result => result.IsError != true));
        var counts = await Task.WhenAll(agents.Select(agent => server.CallsAsync(scene, agent)));
        Assert.All(counts, count => Assert.Equal(McpFactory.CallsPerRun, count.Run));
        // A refused call was not counted on its step either.
        Assert.Equal(McpFactory.CallsPerRun, counts.Sum(count => count.Step));
    }

    [Fact]
    public async Task A_token_of_a_cancelled_run_no_longer_works()
    {
        var scene = await server.SeedAsync(run => run.Cancel(DateTimeOffset.UtcNow));

        var result = await CallAsync(scene.As(AgentNames.Compliance), ToolNames.GetDeal);

        Assert.True(result.IsError);
        Assert.Equal("This run is not active. Stop.", Text(result));
        Assert.Equal((0, 0), await server.CallsAsync(scene, AgentNames.Compliance));
    }

    // ---- Health ----

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_needs_no_token(string path)
    {
        using var http = server.CreateClient();
        Assert.Equal("Healthy", await http.GetStringAsync(path, Ct));
    }
}
