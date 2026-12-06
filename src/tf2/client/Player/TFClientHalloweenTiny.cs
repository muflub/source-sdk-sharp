//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Client;

using TF2.Shared;

namespace TF2.Client.Player;

/// <summary>
/// The client's half of <c>TF_COND_HALLOWEEN_TINY</c>'s model scale: stock's server sets it
/// (<c>OnAddHalloweenTiny</c>'s <c>SetModelScale( 0.5f )</c>, tf_player_shared.cpp:5292, and the removal's 1,
/// :5402) and the client reads it off <c>CBaseAnimating</c>'s networked <c>m_flModelScale</c>. This build networks
/// no model scale for a player, so the client sets its own copy from the same condition word it already decodes:
/// any player's, the half scale on the add and the full one on the removal. The copy is what the player is drawn
/// at and what the local player's prediction scales its hulls and eyes by (the movement's <c>VEC_*_SCALED</c>), so
/// the replay runs the server's box.
/// </summary>
[SideService(Side.Client)]
public sealed class TFClientHalloweenTiny(IEngineEntityRender render) : ITFClientConditionHook, IOrderedHook
{
    /// <summary>The server arm's half scale (:5292).</summary>
    public const float TinyScale = 0.5f;

    public int HookOrder => TFClientConditionOrders.HalloweenTiny;

    public void OnAdded(EntityHandle player, TFCond cond)
    {
        if (cond == TFCond.HalloweenTiny)
            render.SetModelScale(player, TinyScale);
    }

    public void OnRemoved(EntityHandle player, TFCond cond)
    {
        if (cond == TFCond.HalloweenTiny)
            render.SetModelScale(player, 1f);
    }
}
