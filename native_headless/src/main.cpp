#include "core/client.hpp"
#include "core/logger.hpp"
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

static void usage() {
    std::fprintf(stderr,
        "usage: rhyolite_headless --place <id> --cookie <.ROBLOSECURITY> [--build-hash <hex>] [--log trace|info|warn|error]\n");
}

int main(int argc, char** argv) {
    rhy::ClientOptions opts;
    for (int i = 1; i < argc; ++i) {
        auto eq = [&](const char* k){ return std::strcmp(argv[i], k) == 0 && i + 1 < argc; };
        if (eq("--place"))      opts.place_id = std::strtoull(argv[++i], nullptr, 10);
        else if (eq("--cookie")) opts.roblosecurity = argv[++i];
        else if (eq("--build-hash")) opts.build_hash = std::strtoull(argv[++i], nullptr, 16);
        else if (eq("--log")) {
            std::string l = argv[++i];
            if (l == "trace") rhy::log::level() = rhy::log::Level::Trace;
            else if (l == "info")  rhy::log::level() = rhy::log::Level::Info;
            else if (l == "warn")  rhy::log::level() = rhy::log::Level::Warn;
            else if (l == "error") rhy::log::level() = rhy::log::Level::Error;
        }
        else if (std::strcmp(argv[i], "--help") == 0) { usage(); return 0; }
    }
    if (!opts.place_id || opts.roblosecurity.empty()) { usage(); return 2; }

    rhy::Client c(std::move(opts));
    return c.run() ? 0 : 1;
}
