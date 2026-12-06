// Maps SourceSharp's collision group names to the engine's Collision_Group_t and
// back, through one table. The engine's numbers come from the .cpp that includes
// const.h, so this header stays engine-free.

#pragma once

// Must match the CollisionGroup enum in SourceSharp.Abi/ScriptedEntity.cs.
enum SourceSharpCollisionGroup_t
{
	SS_COLLISION_GROUP_NONE = 0,
	SS_COLLISION_GROUP_VEHICLE_CLIP = 1,
	SS_COLLISION_GROUP_WEAPON = 2,

	// A breaking prop in the neutral group hands its pieces INTERACTIVE, as stock's
	// PropBreakableCreateAll does, so they don't collide with the ejected debris.
	SS_COLLISION_GROUP_DEBRIS = 3,
	SS_COLLISION_GROUP_INTERACTIVE = 4,
	SS_COLLISION_GROUP_PROJECTILE = 5,
	SS_COLLISION_GROUP_BREAKABLE_GLASS = 6,
	SS_COLLISION_GROUP_PASSABLE_DOOR = 7,
	SS_COLLISION_GROUP_PLAYER = 8,
};

// A mod's own groups, which have no SourceSharp name: the engine's numbers from
// LAST_SHARED_COLLISION_GROUP up to the widest m_CollisionGroup the wire carries
// (STANDALONE_COLLISION_GROUP_BITS, 0..31), passed through both ways as they are,
// so the number on the entity is the mod's stock one (TF2's TF_COLLISIONGROUP_GRENADES
// is 20). The .cpp that holds the real table checks both ends against the engine's.
enum
{
	SS_COLLISION_GROUP_MOD_FIRST = 20,
	SS_COLLISION_GROUP_MOD_LAST = 31,
};

inline bool CollisionGroup_IsModGroup(int nGroup)
{
	return nGroup >= SS_COLLISION_GROUP_MOD_FIRST && nGroup <= SS_COLLISION_GROUP_MOD_LAST;
}

// The first row of a table is the neutral one, and every lookup falls back to it;
// a mod group the table does not name passes through.
struct CollisionGroupName_t
{
	int nSourceSharp;
	int nEngine;
};

inline int CollisionGroup_ToEngine(int nGroup, const CollisionGroupName_t* pNames, int nCount)
{
	if (!pNames || nCount <= 0)
		return 0;

	for (int i = 0; i < nCount; ++i)
	{
		if (pNames[i].nSourceSharp == nGroup)
			return pNames[i].nEngine;
	}

	if (CollisionGroup_IsModGroup(nGroup))
		return nGroup;

	return pNames[0].nEngine;
}

// Many-to-one: an engine group with no name here reads as the neutral one, and a
// mod group as itself.
inline int CollisionGroup_FromEngine(int nEngineGroup, const CollisionGroupName_t* pNames, int nCount)
{
	if (!pNames || nCount <= 0)
		return 0;

	for (int i = 0; i < nCount; ++i)
	{
		if (pNames[i].nEngine == nEngineGroup)
			return pNames[i].nSourceSharp;
	}

	if (CollisionGroup_IsModGroup(nEngineGroup))
		return nEngineGroup;

	return pNames[0].nSourceSharp;
}
