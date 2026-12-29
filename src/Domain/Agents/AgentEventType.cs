namespace TenantRag.Domain.Agents;

public enum AgentEventType
{
    StepStarted,
    ToolCalled,
    ToolReturned,
    StepCompleted,
    StepFailed,
    Paused,
    Resumed,
    Finished,
}
