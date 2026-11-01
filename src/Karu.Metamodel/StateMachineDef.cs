namespace Karu.Metamodel;

/// <summary>The allowed moves out of one state, in declaration order.</summary>
/// <param name="From">The state, e.g. Draft.</param>
/// <param name="To">The states it may move to, in declaration order, e.g. [Active].</param>
public sealed record StateMoves(string From, IReadOnlyList<string> To);

/// <summary>A state machine on an enum field of an entity (ADR-0023): the allowed moves, in declaration order.</summary>
/// <param name="Field">The state field's name, e.g. status.</param>
/// <param name="Moves">One entry per declared state, in declaration order.</param>
public sealed record StateMachineDef(string Field, IReadOnlyList<StateMoves> Moves)
{
    /// <summary>True when the machine declares the move <paramref name="from"/> → <paramref name="to"/>.</summary>
    public bool Allows(string from, string to) =>
        Moves.Any(m => m.From == from && m.To.Contains(to));
}
