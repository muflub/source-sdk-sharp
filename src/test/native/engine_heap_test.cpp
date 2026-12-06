//========= SourceSharp — engine_heap.cpp finds the engine's tier0 allocator ===//
//
// FindEngineHeap answers the g_pMemAlloc of the libtier0 the engine runs on,
// and EngineHeapFree frees into it. This binary links no tier0; it loads
// fake_tier0/libtier0.so, whose g_pMemAlloc counts its frees. Built a second
// time with SS_FAKE_TIER0_SRV (engine_heap_dedicated_test): the dedicated
// server's layout, the engine's tier0 libtier0_srv.so with the client
// install's libtier0.so loaded beside it, whose heap no free may reach.
//
//=============================================================================//

#include "gtest/gtest.h"
#include "engine_heap.h"

#include <dlfcn.h>

namespace
{
struct FakeTier0
{
	void* m_pHeap = nullptr;
	int (*m_pFrees)() = nullptr;
};

// Loaded once and never closed, as the game keeps its libtier0.
FakeTier0 Load(const char* pszPath)
{
	FakeTier0 tier0;
	void* h = dlopen(pszPath, RTLD_NOW | RTLD_LOCAL);
	EXPECT_NE(nullptr, h) << dlerror();
	if (!h)
		return tier0;
	void** ppHeap = (void**)dlsym(h, "g_pMemAlloc");
	tier0.m_pHeap = ppHeap ? *ppHeap : nullptr;
	tier0.m_pFrees = (int (*)())dlsym(h, "FakeHeapFrees");
	return tier0;
}

class EngineHeap : public ::testing::Test
{
protected:
	static FakeTier0 s_Engine;
	static FakeTier0 s_Other;

	static void SetUpTestSuite()
	{
#ifdef SS_FAKE_TIER0_SRV
		s_Other = Load(SS_FAKE_TIER0);
		ASSERT_NE(nullptr, s_Other.m_pHeap);
		s_Engine = Load(SS_FAKE_TIER0_SRV);
#else
		s_Engine = Load(SS_FAKE_TIER0);
#endif
		ASSERT_NE(nullptr, s_Engine.m_pHeap);
		ASSERT_NE(nullptr, s_Engine.m_pFrees);
	}
};

FakeTier0 EngineHeap::s_Engine;
FakeTier0 EngineHeap::s_Other;
}

TEST_F(EngineHeap, TheHeapFoundIsTheEnginesTier0s)
{
	EXPECT_EQ(s_Engine.m_pHeap, (void*)ss::FindEngineHeap());
#ifdef SS_FAKE_TIER0_SRV
	// The client install's libtier0.so is a different heap, and not the one answered.
	EXPECT_NE(s_Other.m_pHeap, s_Engine.m_pHeap);
#endif
}

TEST_F(EngineHeap, AFreeGoesToTheEnginesTier0AndNoOther)
{
	const int nEngine = s_Engine.m_pFrees();
	const int nOther = s_Other.m_pFrees ? s_Other.m_pFrees() : 0;
	int block = 0;

	ss::EngineHeapFree(&block);

	EXPECT_EQ(nEngine + 1, s_Engine.m_pFrees());
	if (s_Other.m_pFrees)
		EXPECT_EQ(nOther, s_Other.m_pFrees());
}

TEST_F(EngineHeap, FreeingNullFreesNothing)
{
	const int nEngine = s_Engine.m_pFrees();

	ss::EngineHeapFree(nullptr);

	EXPECT_EQ(nEngine, s_Engine.m_pFrees());
}
