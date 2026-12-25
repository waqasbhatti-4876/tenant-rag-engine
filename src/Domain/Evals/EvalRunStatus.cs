namespace TenantRag.Domain.Evals;

public enum EvalRunStatus
{
    /// <summary>Waiting for the Api's eval job to pick it up.</summary>
    Queued,

    /// <summary>Asking the golden questions, one after another.</summary>
    Running,

    /// <summary>Every question was asked; the scores are in.</summary>
    Finished,

    /// <summary>Stopped before the end: the error says why. The results so far are kept.</summary>
    Failed,
}
