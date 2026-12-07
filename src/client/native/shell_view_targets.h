// Second-camera views drawn into render targets, from the client mode's PreRender, and the
// engine's three named render targets. A member of the client DLL object.
#pragma once

#include <stdint.h>

#include "managed_convar_ref.h"
#include "tier1/interface.h"

#include "sourcesharp.h"

class CClientEngineInterfaces;
class CSourceSharpClientMode;
class IMaterial;
class IMaterialSystem;
class IMaterialSystemHardwareConfig;
class ITexture;
struct model_t;

// The engine's interface, restated as it calls it: two slots, no base, no
// destructor. The engine passes no sizes.
abstract_class IClientRenderTargets
{
public:
	virtual void InitClientRenderTargets(IMaterialSystem * pMaterialSystem,
										 IMaterialSystemHardwareConfig * pHardwareConfig) = 0;
	virtual void ShutdownClientRenderTargets() = 0;
};

#define CLIENTRENDERTARGETS_INTERFACE_VERSION "ClientRenderTargets001"

class CViewTargetsClient final : public IClientRenderTargets
{
public:
	explicit CViewTargetsClient(const CClientEngineInterfaces& engines)
		: m_Engines(engines)
	{
	}

	CViewTargetsClient(const CViewTargetsClient&) = delete;
	CViewTargetsClient& operator=(const CViewTargetsClient&) = delete;

	void InitClientRenderTargets(IMaterialSystem* pMaterialSystem,
								 IMaterialSystemHardwareConfig* pHardwareConfig) override;
	void ShutdownClientRenderTargets() override;

	// IShimViewClient.
	int32_t RenderViewToTarget(int32_t nTarget, const SourceSharpViewTargetSetup* pSetup);
	int32_t ViewTargetInfo(int32_t nTarget, int32_t* pOut4);
	int32_t ReadViewTarget(int32_t nTarget, int32_t nWidth, int32_t nHeight, uint8_t* pOut, int32_t nOutBytes);
	int32_t ItemViewQueue(int32_t nTarget, const char* pszModel, const SourceSharpItemViewSetup* pSetup);
	int32_t ItemViewBounds(const char* pszModel, float* pOutMinsMaxs);
	int32_t ItemViewStats(int32_t* pOut4);
	int32_t CharacterViewQueue(int32_t nTarget, const SourceSharpItemViewSetup* pSetup,
							   const SourceSharpCharacterViewPart* pParts, int32_t nParts, const char* pNames,
							   int32_t nNameBytes, const float* pBones, int32_t nBoneFloats);
	int32_t CharacterViewStats(int32_t* pOut4);

	// Draws every view queued by RenderViewToTarget this frame.
	void RenderQueued(CSourceSharpClientMode& clientMode);

	// A render target's texture, and a note that one more view was drawn into it.
	ITexture* Texture(int nTarget);
	void NoteDrawn(int nTarget);

private:
	enum
	{
		// 0 the second camera's, 1 the portal captures', 2 the item views', 3 the
		// character view's.
		kViewTargets = 4,
		// A character view's parts (body, weapon, cosmetics) and their bones in all.
		kCharacterParts = 8,
		kCharacterBones = 640
	};

	// One part of the queued character view: its model and where its bones start.
	struct CharacterPart
	{
		const model_t* pModel;
		int nSkin;
		int nBody;
		int nFirstBone;
		int nBones;
	};

	struct ViewTarget
	{
		ITexture* pTexture;
		IMaterial* pMaterial; // UnlitGeneric over the texture, for vgui
		int nVguiTexture; // 0 until the UI first asks
		bool bPending;
		SourceSharpViewTargetSetup Setup;
		int nRenders;
		// A model to draw alone instead of a view (ItemViewQueue).
		bool bItemPending;
		const model_t* pItemModel;
		SourceSharpItemViewSetup Item;
		// Several posed models to draw instead (CharacterViewQueue).
		bool bCharacterPending;
	};

	// Draws a queued model into its target through the studio renderer: 1 drawn.
	int DrawItem(ViewTarget& t);
	// Draws the queued character view into its target: 1 drawn.
	int DrawCharacter(ViewTarget& t);
	// Draws models into a target under one camera and light, each at rest
	// (pBones null: a part's bones unread) or posed by its bones in pBones: the
	// parts drawn. Clears the target first.
	int DrawModels(ViewTarget& t, const SourceSharpItemViewSetup& s, const CharacterPart* pParts, int nParts,
				   const float* pBones);

	const CClientEngineInterfaces& m_Engines;
	ViewTarget m_Targets[kViewTargets] = {};
	ITexture* m_pWaterReflection = nullptr;
	ITexture* m_pWaterRefraction = nullptr;
	ITexture* m_pCamera = nullptr;
	bool m_bRendering = false;
	CManagedConVarRef m_PixelVisibility{"r_dopixelvisibility"};
	ITexture* m_pItemCubemap = nullptr; // the item views' reflections (stock's model panels bind it too)
	int m_nItemDraws = 0;
	int m_nItemLastMicros = 0;
	int m_nItemMaxMicros = 0;
	int m_nItemRefused = 0;
	// The character view queued this frame (one target at a time takes it).
	SourceSharpItemViewSetup m_CharacterSetup = {};
	CharacterPart m_CharacterParts[kCharacterParts] = {};
	int m_nCharacterParts = 0;
	float m_CharacterBones[kCharacterBones * 12] = {};
	int m_nCharacterDraws = 0;
	int m_nCharacterLastMicros = 0;
	int m_nCharacterMaxMicros = 0;
	int m_nCharacterRefused = 0;
};
