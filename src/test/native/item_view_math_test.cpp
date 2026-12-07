//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

// The item view's two 3x4 operations (item_view_math.h) against mathlib's own
// MatrixInvert and ConcatTransforms, which client.so cannot link: a model at
// rest is each bone's pose inverted under the model's transform, so a wrong
// inverse draws the model scattered.

#include "gtest/gtest.h"

#include "mathlib/vector.h"
#include "mathlib/mathlib.h"

#include "mathlib_test_env.h"

#include "../game/shared/item_view_math.h"

namespace
{

matrix3x4_t Pose(float pitch, float yaw, float roll, float x, float y, float z)
{
	matrix3x4_t m;
	AngleMatrix(QAngle(pitch, yaw, roll), Vector(x, y, z), m);
	return m;
}

void ExpectNear(const matrix3x4_t& a, const matrix3x4_t& b)
{
	for (int r = 0; r < 3; r++)
		for (int c = 0; c < 4; c++)
			EXPECT_NEAR(a[r][c], b[r][c], 1e-4f) << "row " << r << " column " << c;
}

TEST(ItemViewMath, TheRigidInverseIsMathlibsInverse)
{
	const matrix3x4_t pose = Pose(30, -120, 15, 12, -4, 7.5f);
	matrix3x4_t mine, theirs;

	ItemViewRigidInverse(pose, mine);
	MatrixInvert(pose, theirs);

	ExpectNear(mine, theirs);
}

TEST(ItemViewMath, TheProductIsMathlibsConcatTransforms)
{
	const matrix3x4_t a = Pose(10, 45, 0, 100, 0, -20);
	const matrix3x4_t b = Pose(-60, 5, 90, 3, 8, 1);
	matrix3x4_t mine, theirs;

	ItemViewConcat(a, b, mine);
	ConcatTransforms(a, b, theirs);

	ExpectNear(mine, theirs);
}

TEST(ItemViewMath, ABoneAtRestUndoesItsPose)
{
	// What the studio renderer draws with: bone-to-world times the bone's pose
	// is the model's transform, for every bone.
	const matrix3x4_t model = Pose(0, 90, 0, 0, 0, 40);
	const matrix3x4_t poseToBone = Pose(20, 70, -10, 5, 6, 7);
	matrix3x4_t boneToPose, boneToWorld, poseToWorld;

	ItemViewRigidInverse(poseToBone, boneToPose);
	ItemViewConcat(model, boneToPose, boneToWorld);
	ItemViewConcat(boneToWorld, poseToBone, poseToWorld);

	ExpectNear(poseToWorld, model);
}

} // namespace
