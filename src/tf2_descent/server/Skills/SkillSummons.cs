using SourceSharp.Abi;

namespace TF2.Descent.Server.Skills;

/// <summary>
/// Where a skill's <c>summon</c> raises its allies (plan_descent_logic 8.6): the level's horde, as robots on the heroes'
/// side. The server answers it from the horde (<c>Horde.HordeSummons</c>); a fact answers its own.
/// </summary>
public interface ISkillSummons
{
    /// <summary>
    /// <paramref name="count"/> allies of robot template <paramref name="template"/> for the hero in seat
    /// <paramref name="summoner"/>, each living <paramref name="lifetimeSeconds"/>, at <paramref name="scale"/> (null: the
    /// template's own roll), risen round <paramref name="at"/>, rolled from <paramref name="seed"/>. Answers how many
    /// were put on the roster (none with no horde this level or a full roster).
    /// </summary>
    int Summon(int summoner, string template, int count, double lifetimeSeconds, double? scale, Vector at, ulong seed);
}
