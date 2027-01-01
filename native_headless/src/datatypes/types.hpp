#pragma once
#include <cstdint>
#include <string>
#include <variant>
#include "datatypes/vector3.hpp"
#include "datatypes/cframe.hpp"

namespace rhy::dt {

struct Color3 { float r=0,g=0,b=0; };
struct UDim   { float scale=0; std::int32_t offset=0; };
struct UDim2  { UDim x{}, y{}; };
struct Vector2 { float x=0,y=0; };
struct Region3 { Vector3 min{}, max{}; };
struct Ray    { Vector3 origin{}, direction{}; };

using Variant = std::variant<
    std::monostate,
    bool, std::int32_t, std::int64_t, float, double,
    std::string,
    Vector3, Vector2, CFrame, Color3, UDim, UDim2, Region3, Ray>;

} // namespace rhy::dt
