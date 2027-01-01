#pragma once
#include <string>
#include <string_view>
#include <vector>
#include <map>
#include <optional>

namespace rhy::http {

struct Response {
    long status = 0;
    std::map<std::string, std::string> headers;
    std::string body;
};

struct Request {
    std::string url;
    std::string method = "GET";
    std::map<std::string, std::string> headers;
    std::string body;
    long timeout_ms = 15000;
};

class Client {
public:
    Client();
    ~Client();
    Response perform(const Request& req);

    void set_cookie(std::string_view name, std::string_view value);
    void set_user_agent(std::string_view ua) { ua_.assign(ua); }
    std::optional<std::string> cookie(std::string_view name) const;

private:
    std::string ua_;
    std::map<std::string, std::string> cookies_;
};

} // namespace rhy::http
