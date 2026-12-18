# Memory

- Runtime settings as `ENV` in `Server/Api/Dockerfile` (the CI image sets the same): `DOTNET_gcServer=0`
  (workstation GC), `DOTNET_GCConserveMemory=5`, `DOTNET_GCHeapHardLimit=0x20000000` (512 MB),
  `MALLOC_ARENA_MAX=2`.
- `IdleMemoryTrimmer` runs a compacting collection and `malloc_trim` once 64 MB were allocated and
  the service has been quiet for 10 s.
- The publisher holds about 100 classes of a pair at a time, not all its rights (an IFC grant is
  about 240,000 rows).
- Reading a topic back fetches at most 4 MB ahead.
