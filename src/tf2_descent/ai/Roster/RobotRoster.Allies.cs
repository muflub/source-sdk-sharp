using TF2.Descent.Ai.Level;

namespace TF2.Descent.Ai.Roster;

public sealed partial class RobotRoster
{
    /// <summary>
    /// A summoned ally (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05): a robot put on the
    /// roster as <see cref="Add"/> puts one, on the heroes' side (<see cref="RobotSide.Heroes"/>), the hero in
    /// seat <paramref name="summoner"/> its summoner, its lifetime ending at tick <paramref name="expires"/>
    /// (<see cref="Expire"/>). It starts far, so the server lends it a body at once; with
    /// <paramref name="joinLastPack"/> it joins the newest pack (the rest of one cast's allies), else it starts
    /// its own. Its home is its summoner's place from then on (<see cref="Follow"/>). Answers none when the
    /// roster is full.
    /// </summary>
    public RobotId Summon(string template, double? scale, int room, PackMarker at, ulong seed, int partySize, int summoner, long expires,
                          bool joinLastPack = false)
    {
        var id = Add(template, scale, room, at, seed, partySize, joinLastPack: joinLastPack);
        if (!id.IsValid)
            return id;
        int i = id.Index;
        _side[i] = RobotSide.Heroes;
        _summoner[i] = summoner;
        _expires[i] = expires;
        return id;
    }

    /// <summary>
    /// Each living ally's home moves to where its summoner stands (<paramref name="heroes"/>, by seat): its post
    /// and its home room, so the far simulation walks it after him, and the leash (<see cref="HordeLeash"/>)
    /// measures from his room, as a hero's party keeps within a few doors of him. An ally whose summoner is not
    /// among the heroes (dead, gone) keeps the last place he stood. Answers the allies moved.
    /// </summary>
    public int Follow(ReadOnlySpan<HeroPlace> heroes)
    {
        int moved = 0;
        for (int i = 0; i < Count; i++)
        {
            if (_side[i] != RobotSide.Heroes || _state[i] is RobotState.Dead or RobotState.Empty)
                continue;
            foreach (ref readonly var h in heroes)
            {
                if (h.Seat != _summoner[i] || h.Room < 0)
                    continue;
                _post[i] = h.Position;
                _homeRoom[i] = h.Room;
                moved++;
                break;
            }
        }

        return moved;
    }

    /// <summary>
    /// The robots whose lifetime has ended by <paramref name="now"/> (allies: a robot of the horde has none) die, as a hit that takes their last life
    /// does (<see cref="Hurt"/>): their statuses go, and a body one holds is released by the embodiment rules'
    /// next decision. Answers how many.
    /// </summary>
    public int Expire(long now)
    {
        int ended = 0;
        for (int i = 0; i < Count; i++)
        {
            if (now < _expires[i] || _state[i] is RobotState.Dead or RobotState.Empty)
                continue;
            Hurt(i, _life[i]);
            ended++;
        }

        return ended;
    }
}
