#pragma once
#include <cstdint>

namespace rhy::net {

// Roblox RakNet packet identifiers. OPERATOR: these move; confirm against
// the current client's enum before using in production. Values here match
// the commonly observed 2026-era set.
enum : std::uint8_t {
    ID_CONNECTED_PING                = 0x00,
    ID_UNCONNECTED_PING              = 0x01,
    ID_CONNECTED_PONG                = 0x03,
    ID_DETECT_LOST_CONNECTIONS       = 0x04,
    ID_OPEN_CONNECTION_REQUEST_1     = 0x05,
    ID_OPEN_CONNECTION_REPLY_1       = 0x06,
    ID_OPEN_CONNECTION_REQUEST_2     = 0x07,
    ID_OPEN_CONNECTION_REPLY_2       = 0x08,
    ID_CONNECTION_REQUEST            = 0x09,
    ID_CONNECTION_REQUEST_ACCEPTED   = 0x10,
    ID_NEW_INCOMING_CONNECTION       = 0x13,
    ID_DISCONNECTION_NOTIFICATION    = 0x15,
    ID_UNCONNECTED_PONG              = 0x1C,
    ID_ACK                           = 0xC0,
    ID_NACK                          = 0xA0,

    // Roblox-specific
    ID_ROBLOX_AUTH                   = 0x81,
    ID_ROBLOX_REPLICATION            = 0x83,
    ID_ROBLOX_PHYSICS                = 0x85,
    ID_ROBLOX_TOUCH                  = 0x86,
    ID_ROBLOX_SUBMIT_TICKET          = 0x8A,
    ID_ROBLOX_CLUSTER                = 0x8B,
    ID_ROBLOX_DATA                   = 0x8C,
    ID_ROBLOX_MARKER                 = 0x8D,
    ID_ROBLOX_TELEMETRY              = 0x8E,
    ID_ROBLOX_RSB1_CHALLENGE         = 0x97,
    ID_ROBLOX_RSB1_RESPONSE          = 0x98,
};

} // namespace rhy::net
