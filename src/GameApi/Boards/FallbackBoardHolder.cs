using Academy.Rules;

namespace Academy.Api.Boards;

/// <summary>
/// Holds the fallback board that start-up loaded. Services are registered before the file is read, so the generator
/// takes the board from here when it is first used (always after start-up has set it).
/// </summary>
public sealed class FallbackBoardHolder
{
    public Board? Board { get; set; }
}
