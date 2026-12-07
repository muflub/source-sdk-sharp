//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

// The two 3x4 operations the item view needs to put a model's bones at rest
// (shell_view_targets.cpp), for a module that links no mathlib: the inverse of a
// rigid transform (a bone's pose is a rotation and a translation) and a
// product. item_view_math_test.cpp holds them to mathlib's MatrixInvert and
// ConcatTransforms.
#pragma once

#include "mathlib/mathlib.h"

inline void ItemViewRigidInverse(const matrix3x4_t& in, matrix3x4_t& out)
{
	for (int r = 0; r < 3; r++)
		for (int c = 0; c < 3; c++)
			out[r][c] = in[c][r];
	for (int r = 0; r < 3; r++)
		out[r][3] = -(out[r][0] * in[0][3] + out[r][1] * in[1][3] + out[r][2] * in[2][3]);
}

inline void ItemViewConcat(const matrix3x4_t& a, const matrix3x4_t& b, matrix3x4_t& out)
{
	for (int r = 0; r < 3; r++)
	{
		for (int c = 0; c < 4; c++)
			out[r][c] = a[r][0] * b[0][c] + a[r][1] * b[1][c] + a[r][2] * b[2][c];
		out[r][3] += a[r][3];
	}
}
