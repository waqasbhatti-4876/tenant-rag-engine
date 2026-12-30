using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TenantRag.Application.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.McpServer;

/// <summary>What happens around every tool call, whatever the tool.</summary>
public static class ToolFilters
{
    /// <summary>
    /// Writes a call without the right to it in the audit log. It only records; refusing comes after
    /// this. A message filter, because the SDK checks the policy of a tool before the filters for tool
    /// calls, so those do not see every refused call.
    /// </summary>
    public static McpMessageHandler AuditDenied(McpMessageHandler next) =>
        async (context, ct) =>
        {
            if (CalledTool(context.JsonRpcMessage) is { } tool && !MayCall(context, tool))
            {
                var services = context.Services!;
                var identity = services.GetRequiredService<RunIdentity>();
                var db = services.GetRequiredService<AppDbContext>();
                db.AuditEntries.Add(
                    AuditEntry.Create(
                        identity.TenantId,
                        AuditActorType.Agent,
                        actorId: null,
                        AuditAction.ToolDenied,
                        services.GetRequiredService<TimeProvider>().GetUtcNow(),
                        identity.DealId,
                        identity.RunId,
                        data: JsonSerializer.Serialize(
                            new
                            {
                                agent = identity.Agent,
                                // The model makes up other names, perhaps from a document: not in the log.
                                tool = ToolNames.All.Contains(tool) ? tool : "unknown",
                            }
                        )
                    )
                );
                await db.SaveChangesAsync(ct);
            }

            await next(context, ct);
        };

    /// <summary>
    /// Refuses what is not in the token, and counts the rest up to the limits. The SDK has already
    /// checked the policy, but not for a tool that does not exist or that has no [Authorize].
    /// </summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> CheckAndCount(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next
    ) =>
        async (context, ct) =>
        {
            if (!MayCall(context, context.Params.Name))
                return Refuse("You do not have this tool.");

            // The limits are for models. An approved decision must not fail because they were busy.
            if (context.Params.Name == ToolNames.ExecuteDecision)
                return await next(context, ct);

            var counter = context.Services!.GetRequiredService<ToolCallCounter>();
            return await counter.TryCountAsync(ct) is { } refusal
                ? Refuse(refusal)
                : await next(context, ct);
        };

    private static bool MayCall(MessageContext context, string tool) =>
        context.User?.HasClaim(RunClaimTypes.Tools, tool) == true;

    private static CallToolResult Refuse(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    private static string? CalledTool(JsonRpcMessage message) =>
        message is JsonRpcRequest { Method: RequestMethods.ToolsCall, Params: JsonObject call }
        && call["name"] is JsonValue name
        && name.TryGetValue<string>(out var tool)
            ? tool
            : null;
}
