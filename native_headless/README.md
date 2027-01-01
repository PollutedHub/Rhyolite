# rhyolite_headless

Standalone C++20 headless Roblox client. Replaces the "hide the window and throttle the real client" path in `loader/headless.go` for jobs that don't need a visible Roblox.

- no GPU
- ~4 MB RAM per instance (pooled arena)
- RSB1 challenge solver
- replication + physics
- PathfindingService, CFrame, TweenService

## Build

```
cd native_headless
cmake -B build -S . -DCMAKE_BUILD_TYPE=Release
cmake --build build --config Release -j
```

Artifacts land in `build/` (`rhyolite_headless.exe` on Windows, `rhyolite_headless` elsewhere). The loader looks for the binary next to itself as `rhyolite_headless[.exe]`.

## Usage

```
rhyolite_headless --place <placeId> --cookie <.ROBLOSECURITY> [--build-hash <hex>] [--log info|trace]
```

## Operator notes

All the rotating protocol constants are in `src/core/config.hpp` — update that file per build. Nothing else reads them from anywhere else.
