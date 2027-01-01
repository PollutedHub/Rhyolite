#include "util/http.hpp"
#include "core/config.hpp"

#ifdef _WIN32
// WinHTTP backend: zero external deps, ships in every Windows install.
#include <windows.h>
#include <winhttp.h>
#include <string>
#include <sstream>

namespace {
std::wstring to_w(const std::string& s) {
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
    std::wstring w(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), w.data(), n);
    return w;
}
std::string from_w(const std::wstring& w) {
    int n = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), nullptr, 0, nullptr, nullptr);
    std::string s(n, '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), s.data(), n, nullptr, nullptr);
    return s;
}
} // namespace

namespace rhy::http {

Client::Client()  { ua_.assign(config::kUserAgent); }
Client::~Client() = default;

void Client::set_cookie(std::string_view k, std::string_view v) {
    cookies_[std::string(k)] = std::string(v);
}
std::optional<std::string> Client::cookie(std::string_view k) const {
    auto it = cookies_.find(std::string(k));
    return it == cookies_.end() ? std::nullopt : std::optional<std::string>(it->second);
}

Response Client::perform(const Request& req) {
    Response out;

    URL_COMPONENTSW uc{ sizeof(uc) };
    wchar_t host[256]{}, path[2048]{};
    uc.lpszHostName = host; uc.dwHostNameLength = 256;
    uc.lpszUrlPath = path; uc.dwUrlPathLength = 2048;
    auto wurl = to_w(req.url);
    if (!WinHttpCrackUrl(wurl.c_str(), 0, 0, &uc)) { out.status = -1; return out; }

    HINTERNET hs = WinHttpOpen(to_w(ua_).c_str(), WINHTTP_ACCESS_TYPE_DEFAULT_PROXY,
                               WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!hs) { out.status = -1; return out; }
    HINTERNET hc = WinHttpConnect(hs, host, uc.nPort, 0);
    if (!hc) { WinHttpCloseHandle(hs); out.status = -1; return out; }
    DWORD flags = uc.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0;
    HINTERNET hr = WinHttpOpenRequest(hc, to_w(req.method).c_str(), path, nullptr,
                                      WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, flags);
    if (!hr) { WinHttpCloseHandle(hc); WinHttpCloseHandle(hs); out.status = -1; return out; }

    WinHttpSetTimeouts(hr, (int)req.timeout_ms, (int)req.timeout_ms, (int)req.timeout_ms, (int)req.timeout_ms);

    std::wstring hdrs;
    for (auto& [k, v] : req.headers) hdrs += to_w(k) + L": " + to_w(v) + L"\r\n";
    if (!cookies_.empty()) {
        std::ostringstream os;
        bool first = true;
        for (auto& [k, v] : cookies_) { if (!first) os << "; "; os << k << '=' << v; first = false; }
        hdrs += L"Cookie: " + to_w(os.str()) + L"\r\n";
    }

    BOOL sent = WinHttpSendRequest(hr,
        hdrs.empty() ? WINHTTP_NO_ADDITIONAL_HEADERS : hdrs.c_str(),
        hdrs.empty() ? 0 : (DWORD)-1,
        req.body.empty() ? WINHTTP_NO_REQUEST_DATA : (LPVOID)req.body.data(),
        (DWORD)req.body.size(), (DWORD)req.body.size(), 0);
    if (!sent || !WinHttpReceiveResponse(hr, nullptr)) {
        WinHttpCloseHandle(hr); WinHttpCloseHandle(hc); WinHttpCloseHandle(hs);
        out.status = -1; return out;
    }

    DWORD code = 0, codeSz = sizeof(code);
    WinHttpQueryHeaders(hr, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                        nullptr, &code, &codeSz, nullptr);
    out.status = code;

    DWORD hdrSize = 0;
    WinHttpQueryHeaders(hr, WINHTTP_QUERY_RAW_HEADERS_CRLF, nullptr, nullptr, &hdrSize, nullptr);
    if (hdrSize) {
        std::wstring raw(hdrSize / sizeof(wchar_t), L'\0');
        if (WinHttpQueryHeaders(hr, WINHTTP_QUERY_RAW_HEADERS_CRLF, nullptr,
                                raw.data(), &hdrSize, nullptr)) {
            std::string all = from_w(raw);
            std::size_t i = all.find("\r\n");
            while (i != std::string::npos) {
                std::size_t j = all.find("\r\n", i + 2);
                if (j == std::string::npos) break;
                std::string line = all.substr(i + 2, j - i - 2);
                auto c = line.find(':');
                if (c != std::string::npos) {
                    std::string k = line.substr(0, c), v = line.substr(c + 1);
                    std::size_t a = v.find_first_not_of(' ');
                    if (a != std::string::npos) v.erase(0, a);
                    out.headers[k] = v;
                }
                i = j;
            }
        }
    }

    DWORD n = 0;
    while (WinHttpQueryDataAvailable(hr, &n) && n) {
        std::string chunk(n, '\0');
        DWORD read = 0;
        if (!WinHttpReadData(hr, chunk.data(), n, &read)) break;
        out.body.append(chunk.data(), read);
    }

    WinHttpCloseHandle(hr);
    WinHttpCloseHandle(hc);
    WinHttpCloseHandle(hs);
    return out;
}

} // namespace rhy::http

#else
// POSIX: libcurl backend (unchanged behaviour).
#include <curl/curl.h>
#include <sstream>

namespace {
std::size_t write_body(char* p, std::size_t s, std::size_t n, void* ud) {
    static_cast<std::string*>(ud)->append(p, s * n);
    return s * n;
}
std::size_t write_hdr(char* p, std::size_t s, std::size_t n, void* ud) {
    auto* m = static_cast<std::map<std::string, std::string>*>(ud);
    std::string line(p, s * n);
    auto c = line.find(':');
    if (c != std::string::npos) {
        std::string k = line.substr(0, c), v = line.substr(c + 1);
        while (!v.empty() && (v.back() == '\r' || v.back() == '\n' || v.back() == ' ')) v.pop_back();
        std::size_t a = v.find_first_not_of(' ');
        if (a != std::string::npos) v.erase(0, a);
        (*m)[k] = v;
    }
    return s * n;
}
} // namespace

namespace rhy::http {

Client::Client()  { curl_global_init(CURL_GLOBAL_DEFAULT); ua_.assign(config::kUserAgent); }
Client::~Client() { curl_global_cleanup(); }

void Client::set_cookie(std::string_view k, std::string_view v) {
    cookies_[std::string(k)] = std::string(v);
}
std::optional<std::string> Client::cookie(std::string_view k) const {
    auto it = cookies_.find(std::string(k));
    return it == cookies_.end() ? std::nullopt : std::optional<std::string>(it->second);
}

Response Client::perform(const Request& req) {
    auto* c = curl_easy_init();
    Response out;
    if (!c) { out.status = -1; return out; }
    curl_easy_setopt(c, CURLOPT_URL, req.url.c_str());
    curl_easy_setopt(c, CURLOPT_TIMEOUT_MS, req.timeout_ms);
    curl_easy_setopt(c, CURLOPT_CUSTOMREQUEST, req.method.c_str());
    curl_easy_setopt(c, CURLOPT_FOLLOWLOCATION, 1L);
    curl_easy_setopt(c, CURLOPT_WRITEFUNCTION, write_body);
    curl_easy_setopt(c, CURLOPT_WRITEDATA, &out.body);
    curl_easy_setopt(c, CURLOPT_HEADERFUNCTION, write_hdr);
    curl_easy_setopt(c, CURLOPT_HEADERDATA, &out.headers);
    curl_easy_setopt(c, CURLOPT_USERAGENT, ua_.c_str());
    curl_slist* hdrs = nullptr;
    for (auto& [k, v] : req.headers) hdrs = curl_slist_append(hdrs, (k + ": " + v).c_str());
    if (hdrs) curl_easy_setopt(c, CURLOPT_HTTPHEADER, hdrs);
    if (!cookies_.empty()) {
        std::ostringstream os; bool first = true;
        for (auto& [k, v] : cookies_) { if (!first) os << "; "; os << k << '=' << v; first = false; }
        curl_easy_setopt(c, CURLOPT_COOKIE, os.str().c_str());
    }
    if (!req.body.empty()) {
        curl_easy_setopt(c, CURLOPT_POSTFIELDS, req.body.data());
        curl_easy_setopt(c, CURLOPT_POSTFIELDSIZE, (long)req.body.size());
    }
    CURLcode rc = curl_easy_perform(c);
    if (hdrs) curl_slist_free_all(hdrs);
    if (rc != CURLE_OK) { out.status = -1; }
    else { curl_easy_getinfo(c, CURLINFO_RESPONSE_CODE, &out.status); }
    curl_easy_cleanup(c);
    return out;
}

} // namespace rhy::http
#endif
