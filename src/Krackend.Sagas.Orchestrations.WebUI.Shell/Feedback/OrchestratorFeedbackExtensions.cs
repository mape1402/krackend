using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Krackend.Sagas.Orchestrations.WebUI.Shell.Feedback;

/// <summary>Stores portable operation feedback consumed once by the shared Razor layout.</summary>
public static class OrchestratorFeedbackExtensions
{
    /// <summary>Queues a success toast for the next rendered page after a confirmed successful operation.</summary>
    public static void SetOrchestratorSuccess(this ITempDataDictionary feedback, string title, string message)
    {
        ArgumentNullException.ThrowIfNull(feedback);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        feedback["OrchestratorMessage.Title"] = title;
        feedback["OrchestratorMessage.Body"] = message;
        feedback["OrchestratorMessage.Type"] = "success";
    }
}
