namespace Academy.Shared;

/// <summary>A controlled storage failure; the error middleware maps it to 500 SAVE_FAILED.</summary>
public sealed class SaveFailure(string message) : Exception(message)
{
    public SaveFailure() : this("Training failure injected after the write and before commit.")
    {
    }
}
