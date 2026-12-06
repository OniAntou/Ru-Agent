namespace RuAgent.Harness.Core.Context;

public sealed class ModelContextLimitResolutionException : Exception, IStableStepError
{
    public ModelContextLimitResolutionException(string stepErrorCode, Exception? innerException = null)
        : base("The run's pinned model context metadata could not be resolved.", innerException)
    {
        if (!HarnessIdentifier.IsSafeCode(stepErrorCode))
        {
            throw new ArgumentException("The context metadata error code is invalid.", nameof(stepErrorCode));
        }

        StepErrorCode = stepErrorCode;
    }

    public string StepErrorCode { get; }
}
