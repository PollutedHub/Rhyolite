#pragma once
#include <cstdint>
#include <string_view>

// OPERATOR: protocol constants Roblox rotates. Update per build.
// Nothing downstream reads these from anywhere else.
namespace rhy::config {

inline constexpr std::string_view kClientVersion     = "0.671.1.6710829";
inline constexpr std::string_view kClientBinaryType  = "WindowsPlayer";
inline constexpr std::string_view kUserAgent =
    "Roblox/WinInet RobloxApp/0.671.1.6710829 (GlobalDist; RobloxDirectDownload)";

inline constexpr std::string_view kAuthTicketURL =
    "https://auth.roblox.com/v1/authentication-ticket";
inline constexpr std::string_view kJoinGameURL =
    "https://gamejoin.roblox.com/v1/join-game";
inline constexpr std::string_view kJoinGameInstanceURL =
    "https://gamejoin.roblox.com/v1/join-game-instance";

inline constexpr std::uint8_t kRakOfflineMagic[16] = {
    0x00,0xff,0xff,0x00,0xfe,0xfe,0xfe,0xfe,
    0xfd,0xfd,0xfd,0xfd,0x12,0x34,0x56,0x78};

inline constexpr std::uint16_t kMTUProbe[3] = { 1464, 1172, 576 };
inline constexpr std::uint8_t  kRakProtocolVersion = 0x05;

inline constexpr int kReplicationTickHz = 20;
inline constexpr int kHeartbeatHz       = 60;
inline constexpr int kPhysicsTickHz     = 240;
inline constexpr int kIdleSleepMicros   = 250;

inline constexpr std::size_t kInstanceHeapBytes = 4 * 1024 * 1024;

inline constexpr std::string_view kRsb1Ident = "Rhyolite";

} // namespace rhy::config
