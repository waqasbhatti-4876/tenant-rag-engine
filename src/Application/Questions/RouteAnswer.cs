namespace TenantRag.Application.Questions;

/// <summary>
/// The JSON the model must return for prompt route.v1. The schema is generated from this class,
/// so it needs settable properties. The rest of the app uses the checked <see cref="QuestionPlan"/>.
/// </summary>
public sealed class RouteAnswer
{
    // First, so the model has understood the question before it picks a route.
    public string StandaloneQuery { get; set; } = "";
    public QuestionRoute Route { get; set; }
    public List<string> SubQueries { get; set; } = [];
}
