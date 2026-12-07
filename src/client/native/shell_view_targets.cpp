//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

// SS_REASON b  an interface resolved by name at load
// A second camera drawn into a render target, as stock's monitors draw a
// point_camera. The client exports IClientRenderTargets, so it makes the
// engine's three well-known targets and adds its own _rt_SSView<n>. Managed
// code queues a view with RenderViewToTarget at FRAME_RENDER_START; the client
// mode's PreRender draws it inside View_Render before the main view, into the
// pushed target, with no HUD, viewmodel or monitors. It cannot recurse:
// RenderView does not call PreRender, and a draw under way refuses a second.
// A target may instead take one model drawn alone (ItemViewQueue), as stock's
// model panels draw theirs: the studio renderer, the model at rest, lit by the
// ambient cube and lights managed sends, with the engine's lighting left out;
// or several models posed by bones managed built (CharacterViewQueue: a hero,
// his weapon and his cosmetics, bone-merged and animated in managed code).

#include "materialsystem/itexture.h"
#include "materialsystem/imaterial.h"
#include "iviewrender.h"
#include "view_shared.h"

#include "vgui_controls/Controls.h"
#include "VGuiMatSurface/IMatSystemSurface.h"

#include "tier1/KeyValues.h"

#include "cdll_int.h"
#include "engine/ivmodelinfo.h"
#include "ivrenderview.h"
#include "istudiorender.h"
#include "datacache/imdlcache.h"
#include "studio.h"
#include <chrono>

#include "item_view_math.h"

#include "sourcesharp_entrypoints.h"
#include "shell_view_targets.h"
#include "shell_client_mode.h"
#include "shell_client_engine_interfaces.h"

// The layout ViewTargetSetup.cs mirrors.
COMPILE_TIME_ASSERT(sizeof(SourceSharpViewTargetSetup) == 64);
COMPILE_TIME_ASSERT(offsetof(SourceSharpViewTargetSetup, Fov) == 24);
COMPILE_TIME_ASSERT(offsetof(SourceSharpViewTargetSetup, OrthoLeft) == 36);
COMPILE_TIME_ASSERT(offsetof(SourceSharpViewTargetSetup, Width) == 52);
COMPILE_TIME_ASSERT(offsetof(SourceSharpViewTargetSetup, Flags) == 60);

// The layout ItemViewSetup.cs mirrors.
COMPILE_TIME_ASSERT(sizeof(SourceSharpItemViewSetup) == 216);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, Fov) == 48);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, Ambient) == 60);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, LightDirection) == 132);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, LightColor) == 156);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, Clear) == 180);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, Width) == 196);
COMPILE_TIME_ASSERT(offsetof(SourceSharpItemViewSetup, LightCount) == 212);

// The layout CharacterViewPart.cs mirrors.
COMPILE_TIME_ASSERT(sizeof(SourceSharpCharacterViewPart) == 20);
COMPILE_TIME_ASSERT(offsetof(SourceSharpCharacterViewPart, FirstBone) == 12);
COMPILE_TIME_ASSERT(offsetof(SourceSharpCharacterViewPart, BoneCount) == 16);

namespace
{
// Square; the view is drawn into its top left at the width and height asked
// for, up to this.
const int kViewTargetSize = 512;

// Stock's sizes for the engine's three (CBaseClientRenderTargets' defaults).
const int kWaterTextureSize = 1024;
const int kCameraTextureSize = 256;

void Release(ITexture*& pTexture)
{
	if (pTexture)
		pTexture->DecrementReferenceCount();
	pTexture = NULL;
}

ITexture* Hold(ITexture* pTexture)
{
	if (pTexture)
		pTexture->IncrementReferenceCount();
	return pTexture;
}

void TargetName(int nTarget, char* pOut, int nOut)
{
	V_snprintf(pOut, nOut, "_rt_SSView%d", nTarget);
}

double ItemViewSeconds()
{
	return std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
}
}

void CViewTargetsClient::InitClientRenderTargets(IMaterialSystem* pMaterialSystem,
												 IMaterialSystemHardwareConfig* pHardwareConfig)
{
	const int iWaterTextureSize = kWaterTextureSize;
	const int iCameraTextureSize = kCameraTextureSize;

	// Exporting this interface stops the engine making these three, and the water
	// and point_camera monitors read them by name.
	m_pWaterReflection = Hold(pMaterialSystem->CreateNamedRenderTargetTextureEx2(
		"_rt_WaterReflection", iWaterTextureSize, iWaterTextureSize, RT_SIZE_PICMIP,
		pMaterialSystem->GetBackBufferFormat(), MATERIAL_RT_DEPTH_SHARED, TEXTUREFLAGS_CLAMPS | TEXTUREFLAGS_CLAMPT,
		CREATERENDERTARGETFLAGS_HDR));
	m_pWaterRefraction = Hold(pMaterialSystem->CreateNamedRenderTargetTextureEx2(
		"_rt_WaterRefraction", iWaterTextureSize, iWaterTextureSize, RT_SIZE_PICMIP, IMAGE_FORMAT_RGBA8888,
		MATERIAL_RT_DEPTH_SHARED, TEXTUREFLAGS_CLAMPS | TEXTUREFLAGS_CLAMPT, CREATERENDERTARGETFLAGS_HDR));
	m_pCamera = Hold(pMaterialSystem->CreateNamedRenderTargetTextureEx2(
		"_rt_Camera", iCameraTextureSize, iCameraTextureSize, RT_SIZE_DEFAULT, pMaterialSystem->GetBackBufferFormat(),
		MATERIAL_RT_DEPTH_SHARED, 0, CREATERENDERTARGETFLAGS_HDR));

	// A depth buffer of its own: a shared one is the back buffer's, and a window
	// smaller than the target would leave it none.
	for (int i = 0; i < kViewTargets; i++)
	{
		char szName[32];
		TargetName(i, szName, sizeof(szName));
		m_Targets[i].pTexture = Hold(pMaterialSystem->CreateNamedRenderTargetTextureEx2(
			szName, kViewTargetSize, kViewTargetSize, RT_SIZE_LITERAL, pMaterialSystem->GetBackBufferFormat(),
			MATERIAL_RT_DEPTH_SEPARATE, TEXTUREFLAGS_CLAMPS | TEXTUREFLAGS_CLAMPT, CREATERENDERTARGETFLAGS_HDR));
	}
}

void CViewTargetsClient::ShutdownClientRenderTargets()
{
	Release(m_pWaterReflection);
	Release(m_pWaterRefraction);
	Release(m_pCamera);
	for (int i = 0; i < kViewTargets; i++)
	{
		Release(m_Targets[i].pTexture);
		m_Targets[i].bPending = false;
		m_Targets[i].bItemPending = false;
		m_Targets[i].pItemModel = NULL;
		m_Targets[i].bCharacterPending = false;
	}
	Release(m_pItemCubemap);
}

// Queues one view for this frame: 1 queued, 0 refused (no such target, never
// made, or a size outside it). A second request in a frame replaces the first.
int32_t CViewTargetsClient::RenderViewToTarget(int32_t nTarget, const SourceSharpViewTargetSetup* pSetup)
{
	if (!pSetup || nTarget < 0 || nTarget >= kViewTargets)
		return 0;

	ViewTarget& t = m_Targets[nTarget];
	if (!t.pTexture || t.pTexture->IsError())
		return 0;

	if (pSetup->Width <= 0 || pSetup->Height <= 0 || pSetup->Width > t.pTexture->GetActualWidth() ||
		pSetup->Height > t.pTexture->GetActualHeight())
		return 0;

	t.Setup = *pSetup;
	t.bPending = true;
	return 1;
}

// Width, height, the vgui texture id over the target (made on first ask), and
// the views drawn into it since load. 0 for no such target.
int32_t CViewTargetsClient::ViewTargetInfo(int32_t nTarget, int32_t* pOut4)
{
	if (!pOut4 || nTarget < 0 || nTarget >= kViewTargets)
		return 0;

	pOut4[0] = pOut4[1] = pOut4[2] = pOut4[3] = 0;

	ViewTarget& t = m_Targets[nTarget];
	if (!t.pTexture || t.pTexture->IsError())
		return 0;

	if (t.nVguiTexture == 0 && m_Engines.m_pMatSystemSurface && m_Engines.m_pMaterials)
	{
		char szTarget[32], szMaterial[48];
		TargetName(nTarget, szTarget, sizeof(szTarget));
		V_snprintf(szMaterial, sizeof(szMaterial), "__ss_view_target%d", nTarget);

		// Opaque, with no $vertexalpha: the scene shaders write depth into the target's
		// alpha, so blending by it would make the view mostly transparent.
		KeyValues* pKeys = new KeyValues("UnlitGeneric");
		pKeys->SetString("$basetexture", szTarget);
		pKeys->SetInt("$vertexcolor", 1);
		pKeys->SetInt("$ignorez", 1);
		pKeys->SetInt("$no_fullbright", 1);
		pKeys->SetInt("$nolod", 1);
		t.pMaterial = m_Engines.m_pMaterials->CreateMaterial(szMaterial, pKeys);
		if (t.pMaterial)
		{
			t.pMaterial->IncrementReferenceCount();
			t.nVguiTexture = m_Engines.m_pVGuiSurface->CreateNewTextureID(true);
			m_Engines.m_pMatSystemSurface->DrawSetTextureMaterial(t.nVguiTexture, t.pMaterial);
		}
	}

	pOut4[0] = t.pTexture->GetActualWidth();
	pOut4[1] = t.pTexture->GetActualHeight();
	pOut4[2] = t.nVguiTexture;
	pOut4[3] = t.nRenders;
	return 1;
}

// The top left nWidth x nHeight of a target, as RGB888 rows top first, into pOut
// (stock's TakeCubemapSnapshot reads its faces the same way): 1 read, 0 refused (no
// such target, a size outside it, too small a buffer, or a draw under way).
int32_t CViewTargetsClient::ReadViewTarget(int32_t nTarget, int32_t nWidth, int32_t nHeight, uint8_t* pOut,
										   int32_t nOutBytes)
{
	if (!pOut || m_bRendering || !m_Engines.m_pMaterials || nTarget < 0 || nTarget >= kViewTargets)
		return 0;

	ViewTarget& t = m_Targets[nTarget];
	if (!t.pTexture || t.pTexture->IsError())
		return 0;

	if (nWidth <= 0 || nHeight <= 0 || nWidth > t.pTexture->GetActualWidth() ||
		nHeight > t.pTexture->GetActualHeight() || (int64_t)nWidth * nHeight * 3 > nOutBytes)
		return 0;

	CMatRenderContextPtr pRenderContext(m_Engines.m_pMaterials);
	pRenderContext->PushRenderTargetAndViewport(t.pTexture, 0, 0, nWidth, nHeight);
	pRenderContext->ReadPixels(0, 0, nWidth, nHeight, pOut, IMAGE_FORMAT_RGB888);
	pRenderContext->PopRenderTargetAndViewport();
	return 1;
}

ITexture* CViewTargetsClient::Texture(int nTarget)
{
	if (nTarget < 0 || nTarget >= kViewTargets)
		return NULL;
	ITexture* pTexture = m_Targets[nTarget].pTexture;
	return (pTexture && !pTexture->IsError()) ? pTexture : NULL;
}

void CViewTargetsClient::NoteDrawn(int nTarget)
{
	if (nTarget >= 0 && nTarget < kViewTargets)
		m_Targets[nTarget].nRenders++;
}

// Draws every queued view into its target through the client's own RenderView.
void CViewTargetsClient::RenderQueued(CSourceSharpClientMode& clientMode)
{
	if (m_bRendering || !m_Engines.m_pViewRender || !m_Engines.m_pMaterials)
		return;

	m_bRendering = true;

	// Pixel visibility is off for a second view: RenderView draws as VIEW_MAIN, and
	// a second main view would re-issue each glow's query and answer the main view's
	// glows with this camera's occlusion. Stock's monitors issue none either.
	const bool bPixelVisibility = m_PixelVisibility.IsValid() && m_PixelVisibility.GetBool();
	if (bPixelVisibility)
		m_PixelVisibility.SetValue(0);

	for (int i = 0; i < kViewTargets; i++)
	{
		ViewTarget& t = m_Targets[i];
		if (!t.bPending)
			continue;
		t.bPending = false;

		if (!t.pTexture || t.pTexture->IsError())
			continue;

		const SourceSharpViewTargetSetup& s = t.Setup;

		CViewSetup v;
		v.x = v.m_nUnscaledX = 0;
		v.y = v.m_nUnscaledY = 0;
		v.width = v.m_nUnscaledWidth = s.Width;
		v.height = v.m_nUnscaledHeight = s.Height;
		v.origin.Init(s.OriginXYZ[0], s.OriginXYZ[1], s.OriginXYZ[2]);
		v.angles.Init(s.Angles[0], s.Angles[1], s.Angles[2]);
		v.fov = v.fovViewmodel = s.Fov;
		v.zNear = v.zNearViewmodel = s.ZNear;
		v.zFar = v.zFarViewmodel = s.ZFar;
		v.m_bOrtho = (s.Flags & SOURCESHARP_VIEWTARGET_ORTHO) != 0;
		v.m_OrthoLeft = s.OrthoLeft;
		v.m_OrthoTop = s.OrthoTop;
		v.m_OrthoRight = s.OrthoRight;
		v.m_OrthoBottom = s.OrthoBottom;
		v.m_flAspectRatio = (float)s.Width / (float)s.Height;
		v.m_bRenderToSubrectOfLargerScreen = true;
		v.m_bDoBloomAndToneMapping = false;
		v.m_bCacheFullSceneState = false;

		const bool bViewer = (s.Flags & SOURCESHARP_VIEWTARGET_DRAW_VIEWER) != 0;
		const bool bWasSeen = bViewer ? clientMode.ViewerSeenBegin() : false;

		CMatRenderContextPtr pRenderContext(m_Engines.m_pMaterials);
		pRenderContext->PushRenderTargetAndViewport(t.pTexture, 0, 0, s.Width, s.Height);
		pRenderContext.SafeRelease();

		m_Engines.m_pViewRender->RenderView(v, VIEW_CLEAR_COLOR | VIEW_CLEAR_DEPTH,
											RENDERVIEW_SUPPRESSMONITORRENDERING);

		pRenderContext.GetFrom(m_Engines.m_pMaterials);
		pRenderContext->PopRenderTargetAndViewport();
		pRenderContext.SafeRelease();

		if (bViewer)
			clientMode.ViewerSeenEnd(bWasSeen);

		t.nRenders++;
	}

	if (bPixelVisibility)
		m_PixelVisibility.SetValue(1);

	for (int i = 0; i < kViewTargets; i++)
	{
		ViewTarget& t = m_Targets[i];
		if (!t.bItemPending)
			continue;
		t.bItemPending = false;
		if (DrawItem(t))
			t.nRenders++;
		else
			m_nItemRefused++;
	}

	for (int i = 0; i < kViewTargets; i++)
	{
		ViewTarget& t = m_Targets[i];
		if (!t.bCharacterPending)
			continue;
		t.bCharacterPending = false;
		if (DrawCharacter(t))
			t.nRenders++;
	}

	m_bRendering = false;
}

// Queues one model for this frame: 1 queued, 0 refused (no such target, never
// made, a model that does not load as a studio model, a size outside the target).
// A second request in a frame replaces the first.
int32_t CViewTargetsClient::ItemViewQueue(int32_t nTarget, const char* pszModel, const SourceSharpItemViewSetup* pSetup)
{
	if (!pSetup || !pszModel || !pszModel[0] || nTarget < 0 || nTarget >= kViewTargets || !m_Engines.m_pModelInfo)
		return 0;

	ViewTarget& t = m_Targets[nTarget];
	if (!t.pTexture || t.pTexture->IsError())
		return 0;

	if (pSetup->Width <= 0 || pSetup->Height <= 0 || pSetup->Width > t.pTexture->GetActualWidth() ||
		pSetup->Height > t.pTexture->GetActualHeight() || pSetup->LightCount < 0 || pSetup->LightCount > 2)
		return 0;

	const model_t* pModel = m_Engines.m_pModelInfo->FindOrLoadModel(pszModel);
	if (!pModel || !m_Engines.m_pModelInfo->GetStudiomodel(pModel))
		return 0;

	t.pItemModel = pModel;
	t.Item = *pSetup;
	t.bItemPending = true;
	t.bCharacterPending = false;
	return 1;
}

// A model's bounds, loading it: 1, or 0 for one that does not load.
int32_t CViewTargetsClient::ItemViewBounds(const char* pszModel, float* pOutMinsMaxs)
{
	if (!pszModel || !pszModel[0] || !pOutMinsMaxs || !m_Engines.m_pModelInfo)
		return 0;
	const model_t* pModel = m_Engines.m_pModelInfo->FindOrLoadModel(pszModel);
	if (!pModel)
		return 0;
	// The box of what DrawItem draws, the model at rest: its hitboxes put where the rest pose
	// puts their bones (a sequence's box is the animated pose's, and a weapon's viewmodel is
	// animated off its rest); a model with no hitboxes answers its render bounds.
	Vector mins, maxs;
	m_Engines.m_pModelInfo->GetModelRenderBounds(pModel, mins, maxs);
	const studiohdr_t* pHdr = m_Engines.m_pModelInfo->GetStudiomodel(pModel);
	if (pHdr && pHdr->numhitboxsets > 0 && pHdr->numbones > 0)
	{
		const mstudiohitboxset_t* pSet = (const mstudiohitboxset_t*)(((const byte*)pHdr) + pHdr->hitboxsetindex);
		const mstudiobbox_t* pBoxes = (const mstudiobbox_t*)(((const byte*)pSet) + pSet->hitboxindex);
		const mstudiobone_t* pBones = (const mstudiobone_t*)(((const byte*)pHdr) + pHdr->boneindex);
		bool bAny = false;
		Vector lo(FLT_MAX, FLT_MAX, FLT_MAX), hi(-FLT_MAX, -FLT_MAX, -FLT_MAX);
		for (int i = 0; i < pSet->numhitboxes; i++)
		{
			const mstudiobbox_t& box = pBoxes[i];
			if (box.bone < 0 || box.bone >= pHdr->numbones)
				continue;
			matrix3x4_t boneToModel;
			ItemViewRigidInverse(pBones[box.bone].poseToBone, boneToModel);
			for (int corner = 0; corner < 8; corner++)
			{
				const Vector local((corner & 1) ? box.bbmax.x : box.bbmin.x, (corner & 2) ? box.bbmax.y : box.bbmin.y,
								   (corner & 4) ? box.bbmax.z : box.bbmin.z);
				for (int axis = 0; axis < 3; axis++)
				{
					const float v = boneToModel[axis][0] * local.x + boneToModel[axis][1] * local.y +
						boneToModel[axis][2] * local.z + boneToModel[axis][3];
					lo[axis] = v < lo[axis] ? v : lo[axis];
					hi[axis] = v > hi[axis] ? v : hi[axis];
				}
			}
			bAny = true;
		}
		if (bAny)
		{
			mins = lo;
			maxs = hi;
		}
	}
	pOutMinsMaxs[0] = mins.x;
	pOutMinsMaxs[1] = mins.y;
	pOutMinsMaxs[2] = mins.z;
	pOutMinsMaxs[3] = maxs.x;
	pOutMinsMaxs[4] = maxs.y;
	pOutMinsMaxs[5] = maxs.z;
	return 1;
}

int32_t CViewTargetsClient::ItemViewStats(int32_t* pOut4)
{
	if (!pOut4)
		return 0;
	pOut4[0] = m_nItemDraws;
	pOut4[1] = m_nItemLastMicros;
	pOut4[2] = m_nItemMaxMicros;
	pOut4[3] = m_nItemRefused;
	return 1;
}

// Queues several posed models for this frame: 1 queued, 0 refused (no such
// target, never made, too many parts or bones, a part whose name or bones lie
// outside their buffers, a model that does not load as a studio model, a size
// outside the target). A second request in a frame replaces the first.
int32_t CViewTargetsClient::CharacterViewQueue(int32_t nTarget, const SourceSharpItemViewSetup* pSetup,
											   const SourceSharpCharacterViewPart* pParts, int32_t nParts,
											   const char* pNames, int32_t nNameBytes, const float* pBones,
											   int32_t nBoneFloats)
{
	if (!pSetup || !pParts || !pNames || !pBones || nParts <= 0 || nParts > kCharacterParts || nNameBytes <= 0 ||
		nBoneFloats <= 0 || nBoneFloats > kCharacterBones * 12 || nBoneFloats % 12 != 0 || nTarget < 0 ||
		nTarget >= kViewTargets || !m_Engines.m_pModelInfo)
		return 0;

	ViewTarget& t = m_Targets[nTarget];
	if (!t.pTexture || t.pTexture->IsError())
		return 0;

	if (pSetup->Width <= 0 || pSetup->Height <= 0 || pSetup->Width > t.pTexture->GetActualWidth() ||
		pSetup->Height > t.pTexture->GetActualHeight() || pSetup->LightCount < 0 || pSetup->LightCount > 2)
		return 0;

	const int nBones = nBoneFloats / 12;
	CharacterPart parts[kCharacterParts];
	for (int i = 0; i < nParts; i++)
	{
		const SourceSharpCharacterViewPart& p = pParts[i];
		if (p.NameOffset < 0 || p.NameOffset >= nNameBytes || p.FirstBone < 0 || p.BoneCount <= 0 ||
			p.BoneCount > MAXSTUDIOBONES || p.FirstBone > nBones - p.BoneCount)
			return 0;
		// The name must end inside the buffer.
		const char* pszName = pNames + p.NameOffset;
		if (!memchr(pszName, 0, nNameBytes - p.NameOffset) || !pszName[0])
			return 0;
		const model_t* pModel = m_Engines.m_pModelInfo->FindOrLoadModel(pszName);
		if (!pModel || !m_Engines.m_pModelInfo->GetStudiomodel(pModel))
			return 0;
		parts[i].pModel = pModel;
		parts[i].nSkin = p.Skin;
		parts[i].nBody = p.Body;
		parts[i].nFirstBone = p.FirstBone;
		parts[i].nBones = p.BoneCount;
	}

	// One character view is held at a time: the latest ask wins, and the
	// target it is drawn into takes nothing else this frame.
	for (int i = 0; i < kViewTargets; i++)
		m_Targets[i].bCharacterPending = false;
	memcpy(m_CharacterParts, parts, sizeof(parts[0]) * nParts);
	m_nCharacterParts = nParts;
	memcpy(m_CharacterBones, pBones, sizeof(float) * nBoneFloats);
	m_CharacterSetup = *pSetup;
	t.bCharacterPending = true;
	t.bItemPending = false;
	return 1;
}

int32_t CViewTargetsClient::CharacterViewStats(int32_t* pOut4)
{
	if (!pOut4)
		return 0;
	pOut4[0] = m_nCharacterDraws;
	pOut4[1] = m_nCharacterLastMicros;
	pOut4[2] = m_nCharacterMaxMicros;
	pOut4[3] = m_nCharacterRefused;
	return 1;
}

int CViewTargetsClient::DrawItem(ViewTarget& t)
{
	if (!t.pItemModel)
		return 0;
	const double flStart = ItemViewSeconds();
	const CharacterPart part = {t.pItemModel, t.Item.Skin, t.Item.Body, 0, 0};
	if (DrawModels(t, t.Item, &part, 1, NULL) != 1)
		return 0;
	const int nMicros = (int)((ItemViewSeconds() - flStart) * 1e6);
	m_nItemDraws++;
	m_nItemLastMicros = nMicros;
	if (nMicros > m_nItemMaxMicros)
		m_nItemMaxMicros = nMicros;
	return 1;
}

int CViewTargetsClient::DrawCharacter(ViewTarget& t)
{
	const double flStart = ItemViewSeconds();
	if (DrawModels(t, m_CharacterSetup, m_CharacterParts, m_nCharacterParts, m_CharacterBones) <= 0)
		return 0;
	const int nMicros = (int)((ItemViewSeconds() - flStart) * 1e6);
	m_nCharacterDraws++;
	m_nCharacterLastMicros = nMicros;
	if (nMicros > m_nCharacterMaxMicros)
		m_nCharacterMaxMicros = nMicros;
	return 1;
}

int CViewTargetsClient::DrawModels(ViewTarget& t, const SourceSharpItemViewSetup& s, const CharacterPart* pParts,
								   int nParts, const float* pBones)
{
	IVModelInfoClient* pInfo = m_Engines.m_pModelInfo;
	IStudioRender* pStudio = m_Engines.m_pStudioRender;
	if (!t.pTexture || t.pTexture->IsError() || !pInfo || !pStudio || !m_Engines.m_pRender || !m_Engines.m_pMdlCache ||
		!m_Engines.m_pMaterials)
		return 0;

	CMDLCacheCriticalSection cacheLock(m_Engines.m_pMdlCache);

	CViewSetup v;
	v.x = v.m_nUnscaledX = 0;
	v.y = v.m_nUnscaledY = 0;
	v.width = v.m_nUnscaledWidth = s.Width;
	v.height = v.m_nUnscaledHeight = s.Height;
	v.origin.Init(s.CameraOrigin[0], s.CameraOrigin[1], s.CameraOrigin[2]);
	v.angles.Init(s.CameraAngles[0], s.CameraAngles[1], s.CameraAngles[2]);
	v.fov = v.fovViewmodel = s.Fov;
	v.zNear = v.zNearViewmodel = s.ZNear;
	v.zFar = v.zFarViewmodel = s.ZFar;
	v.m_bOrtho = false;
	v.m_flAspectRatio = (float)s.Width / (float)s.Height;
	v.m_bRenderToSubrectOfLargerScreen = true;
	v.m_bDoBloomAndToneMapping = false;
	v.m_bCacheFullSceneState = false;

	CMatRenderContextPtr pRenderContext(m_Engines.m_pMaterials);
	pRenderContext->ClearColor4ub((unsigned char)(clamp(s.Clear[0], 0.0f, 1.0f) * 255.0f),
								  (unsigned char)(clamp(s.Clear[1], 0.0f, 1.0f) * 255.0f),
								  (unsigned char)(clamp(s.Clear[2], 0.0f, 1.0f) * 255.0f),
								  (unsigned char)(clamp(s.Clear[3], 0.0f, 1.0f) * 255.0f));
	pRenderContext.SafeRelease();

	Frustum frustum;
	m_Engines.m_pRender->Push3DView(v, VIEW_CLEAR_COLOR | VIEW_CLEAR_DEPTH, t.pTexture, frustum);

	pRenderContext.GetFrom(m_Engines.m_pMaterials);
	if (!m_pItemCubemap)
	{
		m_pItemCubemap = m_Engines.m_pMaterials->FindTexture("editor/cubemap", NULL, true);
		if (m_pItemCubemap)
			m_pItemCubemap->IncrementReferenceCount();
	}
	pRenderContext->BindLocalCubemap(m_pItemCubemap);

	// The camera the studio renderer lights and culls by: the view's own.
	Vector vecForward, vecRight, vecUp;
	AngleVectors(v.angles, &vecForward, &vecRight, &vecUp);
	pStudio->SetViewState(v.origin, vecRight, vecUp, vecForward);

	Vector ambient[6];
	for (int i = 0; i < 6; i++)
		ambient[i].Init(s.Ambient[3 * i], s.Ambient[3 * i + 1], s.Ambient[3 * i + 2]);
	LightDesc_t lights[2];
	for (int i = 0; i < s.LightCount; i++)
	{
		Vector dir(s.LightDirection[3 * i], s.LightDirection[3 * i + 1], s.LightDirection[3 * i + 2]);
		VectorNormalize(dir);
		// A directional light as stock's model panels make theirs (potterywheelpanel.cpp).
		memset(&lights[i], 0, sizeof(lights[i]));
		lights[i].m_Type = MATERIAL_LIGHT_DIRECTIONAL;
		lights[i].m_Color.Init(s.LightColor[3 * i], s.LightColor[3 * i + 1], s.LightColor[3 * i + 2]);
		lights[i].m_Direction = dir;
		lights[i].m_Attenuation0 = 1.0f;
		// What LightDesc_t::RecalculateDerivedValues answers for it (mathlib, not linked here).
		lights[i].m_Flags =
			LIGHTTYPE_OPTIMIZATIONFLAGS_DERIVED_VALUES_CALCED | LIGHTTYPE_OPTIMIZATIONFLAGS_HAS_ATTENUATION0;
	}
	pStudio->SetAmbientLightColors(ambient);
	pStudio->SetLocalLights(s.LightCount, lights);
	const float white[3] = {1.0f, 1.0f, 1.0f};
	pStudio->SetColorModulation(white);
	pStudio->SetAlphaModulation(1.0f);

	matrix3x4_t modelToWorld;
	AngleMatrix(QAngle(s.ModelAngles[0], s.ModelAngles[1], s.ModelAngles[2]),
				Vector(s.ModelOrigin[0], s.ModelOrigin[1], s.ModelOrigin[2]), modelToWorld);

	int nDrawn = 0;
	for (int iPart = 0; iPart < nParts; iPart++)
	{
		const CharacterPart& part = pParts[iPart];
		studiohdr_t* pHdr = part.pModel ? pInfo->GetStudiomodel(part.pModel) : NULL;
		// Posed bones are one for every bone of the model.
		studiohwdata_t* pHardware =
			pHdr ? m_Engines.m_pMdlCache->GetHardwareData(pInfo->GetCacheHandle(part.pModel)) : NULL;
		if (!pHdr || !pHardware || pHdr->numbones <= 0 || pHdr->numbones > MAXSTUDIOBONES ||
			(pBones && part.nBones != pHdr->numbones))
		{
			if (pBones)
				m_nCharacterRefused++;
			continue;
		}

		// Each bone where the caller put it, or the model at rest (its pose under
		// the model's transform), in the studio renderer's own frame memory (a
		// queued renderer reads it later).
		matrix3x4_t* pBoneToWorld = pStudio->LockBoneMatrices(pHdr->numbones);
		if (pBones)
			memcpy(pBoneToWorld, pBones + 12 * part.nFirstBone, sizeof(matrix3x4_t) * pHdr->numbones);
		else
		{
			const mstudiobone_t* pStudioBones = (const mstudiobone_t*)(((const byte*)pHdr) + pHdr->boneindex);
			for (int i = 0; i < pHdr->numbones; i++)
			{
				matrix3x4_t boneToPose;
				ItemViewRigidInverse(pStudioBones[i].poseToBone, boneToPose);
				ItemViewConcat(modelToWorld, boneToPose, pBoneToWorld[i]);
			}
		}
		pStudio->UnlockBoneMatrices();

		// No flexes: a neutral face.
		float* pFlexWeights = NULL;
		float* pFlexDelayedWeights = NULL;
		if (pHdr->numflexdesc > 0)
		{
			pStudio->LockFlexWeights(pHdr->numflexdesc, &pFlexWeights, &pFlexDelayedWeights);
			memset(pFlexWeights, 0, pHdr->numflexdesc * sizeof(float));
			if (pFlexDelayedWeights)
				memset(pFlexDelayedWeights, 0, pHdr->numflexdesc * sizeof(float));
			pStudio->UnlockFlexWeights();
		}

		DrawModelInfo_t info;
		memset(&info, 0, sizeof(info));
		info.m_pStudioHdr = pHdr;
		info.m_pHardwareData = pHardware;
		info.m_Decals = NULL;
		info.m_Skin = part.nSkin;
		info.m_Body = part.nBody;
		info.m_HitboxSet = 0;
		info.m_pClientEntity = NULL;
		info.m_Lod = 0;
		info.m_pColorMeshes = NULL;
		info.m_bStaticLighting = false;
		for (int i = 0; i < 6; i++)
			info.m_vecAmbientCube[i] = ambient[i];
		info.m_nLocalLightCount = s.LightCount;
		for (int i = 0; i < s.LightCount; i++)
			info.m_LocalLightDescs[i] = lights[i];

		pStudio->DrawModel(NULL, info, pBoneToWorld, pFlexWeights, pFlexDelayedWeights,
						   Vector(s.ModelOrigin[0], s.ModelOrigin[1], s.ModelOrigin[2]),
						   STUDIORENDER_DRAW_ENTIRE_MODEL);
		nDrawn++;
	}

	pRenderContext->BindLocalCubemap(NULL);
	pRenderContext.SafeRelease();
	m_Engines.m_pRender->PopView(frustum);
	return nDrawn;
}
