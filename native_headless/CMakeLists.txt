cmake_minimum_required(VERSION 3.22)
project(rhyolite_headless CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

option(RHY_USE_CURL "Use libcurl for HTTP (POSIX only; Windows uses WinHTTP)" OFF)

if(MSVC)
    add_compile_options(/W4 /permissive- /Zc:__cplusplus /EHsc /O2 /Oi /GL /GS-)
    add_link_options(/LTCG /OPT:REF /OPT:ICF)
else()
    add_compile_options(-Wall -Wextra -Wpedantic -O3 -ffast-math
                        -fvisibility=hidden -fdata-sections -ffunction-sections)
    add_link_options(-flto -Wl,--gc-sections -s)
endif()

include(FetchContent)
FetchContent_Declare(json
    GIT_REPOSITORY https://github.com/nlohmann/json.git
    GIT_TAG v3.11.3)
set(JSON_BuildTests OFF CACHE INTERNAL "")
FetchContent_MakeAvailable(json)

find_package(Threads REQUIRED)

file(GLOB_RECURSE SRC CONFIGURE_DEPENDS src/*.cpp)

add_executable(rhyolite_headless ${SRC})
target_include_directories(rhyolite_headless PRIVATE src)
target_link_libraries(rhyolite_headless PRIVATE
    nlohmann_json::nlohmann_json
    Threads::Threads)

if(WIN32)
    target_link_libraries(rhyolite_headless PRIVATE ws2_32 winmm iphlpapi bcrypt winhttp)
    target_compile_definitions(rhyolite_headless PRIVATE
        _WIN32_WINNT=0x0A00 WIN32_LEAN_AND_MEAN NOMINMAX)
else()
    if(RHY_USE_CURL)
        find_package(CURL REQUIRED)
        target_link_libraries(rhyolite_headless PRIVATE CURL::libcurl)
    endif()
endif()

install(TARGETS rhyolite_headless RUNTIME DESTINATION bin)
