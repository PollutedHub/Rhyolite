#pragma once
#include <cstdio>
#include <mutex>
#include <string_view>
#include <chrono>

namespace rhy::log {

enum class Level { Trace, Info, Warn, Error };

inline std::mutex& mu() { static std::mutex m; return m; }
inline Level& level() { static Level l = Level::Info; return l; }

inline const char* tag(Level l) {
    switch (l) { case Level::Trace: return "TRC";
                 case Level::Info:  return "INF";
                 case Level::Warn:  return "WRN";
                 case Level::Error: return "ERR"; }
    return "?";
}

template <class... Args>
inline void write(Level l, const char* fmt, Args&&... args) {
    if (l < level()) return;
    using namespace std::chrono;
    auto ms = duration_cast<milliseconds>(
        system_clock::now().time_since_epoch()).count() % 1000000;
    std::scoped_lock lk(mu());
    std::fprintf(stderr, "[%06lld][%s] ", (long long)ms, tag(l));
    if constexpr (sizeof...(Args) == 0) std::fputs(fmt, stderr);
    else std::fprintf(stderr, fmt, std::forward<Args>(args)...);
    std::fputc('\n', stderr);
}

} // namespace rhy::log

#define RHY_TRC(...) ::rhy::log::write(::rhy::log::Level::Trace, __VA_ARGS__)
#define RHY_INF(...) ::rhy::log::write(::rhy::log::Level::Info,  __VA_ARGS__)
#define RHY_WRN(...) ::rhy::log::write(::rhy::log::Level::Warn,  __VA_ARGS__)
#define RHY_ERR(...) ::rhy::log::write(::rhy::log::Level::Error, __VA_ARGS__)
