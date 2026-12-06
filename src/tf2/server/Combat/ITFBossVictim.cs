namespace TF2.Server.Combat;

/// <summary>
/// A victim that is not a player, runs the damage rules
/// (<see cref="SourceSharp.Server.ScriptedEntity.RunsDamageRules"/>) and pays
/// the hitting weapon's whole on-hit walk: the answer to the test
/// <c>CTFWeaponBase::ApplyOnHitAttributes</c> puts after its ammo refund,
/// <c>pVictim || dynamic_cast&lt;CHalloweenBaseBoss*&gt;</c>
/// (tf_weaponbase.cpp:5090-5095, which keeps buildables and the tank from
/// paying health or ÜberCharge). Such a victim's hit heals a Blutsauger, fills
/// an Ubersaw and pays a Baby Face's boost; a victim
/// that runs the rules without this is stock's tank (<c>CTFBaseBoss</c>) and
/// pays the refund alone. The arms stock asks of a player victim
/// (<c>if ( pVictim )</c>) stay off for both. The answer is asked at each
/// hit (<see cref="IsBoss"/>), so a pooled body that is sometimes the tank
/// answers as the body it is now.
/// </summary>
public interface ITFBossVictim
{
    /// <summary>Whether the victim answers the boss test now.</summary>
    bool IsBoss { get; }
}
