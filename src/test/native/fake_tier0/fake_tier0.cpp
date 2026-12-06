//========= SourceSharp — a libtier0.so with only a spew slot ==================//
//
// For tier0_spew_forward_test: built as fake_tier0/libtier0.so, so the loaded-
// object list names it as the game's libtier0.so is named. It exports tier0's
// two slot functions and its g_pMemAlloc, unmangled as the game's are (nm -D),
// and nothing else. The slot starts empty; the test installs its recorder
// through it. The heap counts the frees handed to it (engine_heap_test).
//
//=============================================================================//

typedef int (*FakeSpewFunc_t)(int type, const char* pText);

static FakeSpewFunc_t s_pSpew = nullptr;

extern "C" __attribute__((visibility("default"))) void SpewOutputFunc(FakeSpewFunc_t func)
{
	s_pSpew = func;
}

extern "C" __attribute__((visibility("default"))) FakeSpewFunc_t GetSpewOutputFunc()
{
	return s_pSpew;
}

// tier0's IMemAlloc as far as engine_heap.h's IEngineHeap reads it: three slots.
class FakeHeap
{
public:
	virtual void* Alloc(unsigned long) { return nullptr; }

	virtual void* Realloc(void*, unsigned long) { return nullptr; }

	virtual void Free(void*) { ++m_nFrees; }

	int m_nFrees = 0;
};

static FakeHeap s_Heap;

extern "C" __attribute__((visibility("default"))) FakeHeap* g_pMemAlloc = &s_Heap;

extern "C" __attribute__((visibility("default"))) int FakeHeapFrees()
{
	return s_Heap.m_nFrees;
}
