// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "bridge.h"

namespace ncmbridge {
namespace {

constexpr size_t kMaxQueuedBytes = kSampleRate * kBytesPerFrame * 12; // twelve seconds
constexpr size_t kPrefillBytes = kSampleRate * kBytesPerFrame * 2; // two seconds

std::atomic<bool> g_stopping{false};
std::thread g_serverThread;
std::mutex g_socketMutex;
SOCKET g_listenSocket = INVALID_SOCKET;
SOCKET g_clientSocket = INVALID_SOCKET;

class StartLiveInputCallback : public main_thread_callback {
public:
    void callback_run() override {
        try {
            auto playlists = playlist_manager::get();
            const t_size count = playlists->activeplaylist_get_item_count();
            for (t_size i = 0; i < count; ++i) {
                metadb_handle_ptr item;
                if (playlists->activeplaylist_get_item_handle(item, i) &&
                    stricmp_utf8(item->get_path(), "ncm-pcm://live") == 0) {
                    playlists->activeplaylist_execute_default_action(i);
                    return;
                }
            }

            pfc::list_t<const char*> locations;
            locations.add_item("ncm-pcm://live");
            if (playlists->activeplaylist_add_locations(
                    locations, true, core_api::get_main_window())) {
                const t_size newCount = playlists->activeplaylist_get_item_count();
                if (newCount > 0) {
                    playlists->activeplaylist_execute_default_action(newCount - 1);
                }
            }
        } catch (const std::exception& e) {
            pfc::string8 message;
            message << "NCM PCM Bridge: cannot start live input: " << e.what();
            console::print(message);
        }
    }
};

void queueStartLiveInput() {
    main_thread_callback_manager::get()->add_callback(
        new service_impl_t<StartLiveInputCallback>());
}

bool recvExact(SOCKET socket, void* output, size_t bytes) {
    auto* cursor = static_cast<uint8_t*>(output);
    while (bytes > 0 && !g_stopping.load()) {
        const int amount = recv(socket, reinterpret_cast<char*>(cursor),
            static_cast<int>(std::min<size_t>(bytes, INT_MAX)), 0);
        if (amount == 0) return false;
        if (amount == SOCKET_ERROR) {
            const int error = WSAGetLastError();
            if (error == WSAEINTR) continue;
            return false;
        }
        cursor += amount;
        bytes -= static_cast<size_t>(amount);
    }
    return bytes == 0;
}

bool sendAll(SOCKET socket, const void* input, size_t bytes) {
    auto* cursor = static_cast<const uint8_t*>(input);
    while (bytes > 0 && !g_stopping.load()) {
        const int amount = send(socket, reinterpret_cast<const char*>(cursor),
            static_cast<int>(std::min<size_t>(bytes, INT_MAX)), 0);
        if (amount <= 0) return false;
        cursor += amount;
        bytes -= static_cast<size_t>(amount);
    }
    return bytes == 0;
}

std::string trim(std::string value) {
    while (!value.empty() && (value.front() == ' ' || value.front() == '\t')) {
        value.erase(value.begin());
    }
    while (!value.empty() &&
           (value.back() == ' ' || value.back() == '\t' || value.back() == '\r')) {
        value.pop_back();
    }
    return value;
}

std::string headerValue(const std::string& request, const std::string& name) {
    size_t offset = 0;
    while (offset < request.size()) {
        const size_t end = request.find("\n", offset);
        const std::string line = request.substr(offset,
            end == std::string::npos ? std::string::npos : end - offset);
        if (line.size() > name.size() &&
            _strnicmp(line.c_str(), name.c_str(), name.size()) == 0 &&
            line[name.size()] == ':') {
            return trim(line.substr(name.size() + 1));
        }
        if (end == std::string::npos) break;
        offset = end + 1;
    }
    return {};
}

bool sha1(const uint8_t* input, size_t size, std::vector<uint8_t>& output) {
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    DWORD objectBytes = 0, hashBytes = 0, copied = 0;
    std::vector<uint8_t> object;
    bool ok = false;

    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA1_ALGORITHM, nullptr, 0) < 0) goto done;
    if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH,
            reinterpret_cast<PUCHAR>(&objectBytes), sizeof(objectBytes), &copied, 0) < 0) goto done;
    if (BCryptGetProperty(algorithm, BCRYPT_HASH_LENGTH,
            reinterpret_cast<PUCHAR>(&hashBytes), sizeof(hashBytes), &copied, 0) < 0) goto done;
    object.resize(objectBytes);
    output.resize(hashBytes);
    if (BCryptCreateHash(algorithm, &hash, object.data(), objectBytes, nullptr, 0, 0) < 0) goto done;
    if (BCryptHashData(hash, const_cast<PUCHAR>(input), static_cast<ULONG>(size), 0) < 0) goto done;
    if (BCryptFinishHash(hash, output.data(), hashBytes, 0) < 0) goto done;
    ok = true;

done:
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    return ok;
}

std::string base64(const std::vector<uint8_t>& input) {
    DWORD chars = 0;
    if (!CryptBinaryToStringA(input.data(), static_cast<DWORD>(input.size()),
            CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, nullptr, &chars)) {
        return {};
    }
    std::string output(chars, '\0');
    if (!CryptBinaryToStringA(input.data(), static_cast<DWORD>(input.size()),
            CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, output.data(), &chars)) {
        return {};
    }
    if (!output.empty() && output.back() == '\0') output.pop_back();
    return output;
}

bool handshake(SOCKET socket) {
    std::string request;
    request.reserve(2048);
    char buffer[1024];
    while (request.find("\r\n\r\n") == std::string::npos && request.size() < 8192) {
        const int amount = recv(socket, buffer, sizeof(buffer), 0);
        if (amount <= 0) return false;
        request.append(buffer, amount);
    }

    const std::string expectedPath = std::string("GET /ncm-foobar/v1?token=") + kProtocolMarker + " ";
    if (request.rfind(expectedPath, 0) != 0) return false;
    const std::string key = headerValue(request, "Sec-WebSocket-Key");
    if (key.empty()) return false;

    const std::string source = key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    std::vector<uint8_t> digest;
    if (!sha1(reinterpret_cast<const uint8_t*>(source.data()), source.size(), digest)) return false;
    const std::string accept = base64(digest);
    if (accept.empty()) return false;

    const std::string response =
        "HTTP/1.1 101 Switching Protocols\r\n"
        "Upgrade: websocket\r\n"
        "Connection: Upgrade\r\n"
        "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
    return sendAll(socket, response.data(), response.size());
}

bool sendFrame(SOCKET socket, uint8_t opcode, const uint8_t* payload, size_t bytes) {
    std::vector<uint8_t> header;
    header.push_back(static_cast<uint8_t>(0x80 | opcode));
    if (bytes <= 125) {
        header.push_back(static_cast<uint8_t>(bytes));
    } else if (bytes <= 0xffff) {
        header.push_back(126);
        header.push_back(static_cast<uint8_t>((bytes >> 8) & 0xff));
        header.push_back(static_cast<uint8_t>(bytes & 0xff));
    } else {
        header.push_back(127);
        for (int shift = 56; shift >= 0; shift -= 8) {
            header.push_back(static_cast<uint8_t>((bytes >> shift) & 0xff));
        }
    }
    return sendAll(socket, header.data(), header.size()) &&
        (bytes == 0 || sendAll(socket, payload, bytes));
}

bool receiveFrame(SOCKET socket) {
    uint8_t first[2];
    if (!recvExact(socket, first, sizeof(first))) return false;
    const bool finalFrame = (first[0] & 0x80) != 0;
    const uint8_t opcode = first[0] & 0x0f;
    const bool masked = (first[1] & 0x80) != 0;
    uint64_t bytes = first[1] & 0x7f;
    if (!finalFrame || !masked) return false;
    if (bytes == 126) {
        uint8_t extended[2];
        if (!recvExact(socket, extended, sizeof(extended))) return false;
        bytes = (static_cast<uint64_t>(extended[0]) << 8) | extended[1];
    } else if (bytes == 127) {
        uint8_t extended[8];
        if (!recvExact(socket, extended, sizeof(extended))) return false;
        bytes = 0;
        for (uint8_t value : extended) bytes = (bytes << 8) | value;
    }
    if (bytes > 4 * 1024 * 1024) return false;

    uint8_t mask[4];
    if (!recvExact(socket, mask, sizeof(mask))) return false;
    std::vector<uint8_t> payload(static_cast<size_t>(bytes));
    if (bytes > 0 && !recvExact(socket, payload.data(), payload.size())) return false;
    for (size_t i = 0; i < payload.size(); ++i) payload[i] ^= mask[i & 3];

    if (opcode == 0x8) {
        sendFrame(socket, 0x8, payload.data(), payload.size());
        return false;
    }
    if (opcode == 0x9) return sendFrame(socket, 0xA, payload.data(), payload.size());
    if (opcode == 0x2) pcmQueue().push(payload.data(), payload.size());
    return true;
}

std::wstring processImageName(DWORD pid) {
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return {};
    std::wstring path(32768, L'\0');
    DWORD chars = static_cast<DWORD>(path.size());
    const BOOL ok = QueryFullProcessImageNameW(process, 0, path.data(), &chars);
    CloseHandle(process);
    if (!ok) return {};
    path.resize(chars);
    const size_t slash = path.find_last_of(L"\\/");
    return slash == std::wstring::npos ? path : path.substr(slash + 1);
}

struct MutedSession {
    Microsoft::WRL::ComPtr<ISimpleAudioVolume> volume;
    Microsoft::WRL::ComPtr<IUnknown> identity;
    BOOL wasMuted = FALSE;
};

void muteCloudMusicSessions(std::vector<MutedSession>& muted) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IMMDeviceEnumerator> enumerator;
    ComPtr<IMMDeviceCollection> devices;
    if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
            IID_PPV_ARGS(&enumerator)))) return;
    if (FAILED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &devices))) return;

    UINT deviceCount = 0;
    devices->GetCount(&deviceCount);
    for (UINT deviceIndex = 0; deviceIndex < deviceCount; ++deviceIndex) {
        ComPtr<IMMDevice> device;
        ComPtr<IAudioSessionManager2> manager;
        ComPtr<IAudioSessionEnumerator> sessions;
        if (FAILED(devices->Item(deviceIndex, &device))) continue;
        if (FAILED(device->Activate(__uuidof(IAudioSessionManager2), CLSCTX_ALL,
                nullptr, &manager))) continue;
        if (FAILED(manager->GetSessionEnumerator(&sessions))) continue;
        int count = 0;
        sessions->GetCount(&count);
        for (int i = 0; i < count; ++i) {
            ComPtr<IAudioSessionControl> control;
            ComPtr<IAudioSessionControl2> control2;
            ComPtr<ISimpleAudioVolume> volume;
            ComPtr<IUnknown> identity;
            if (FAILED(sessions->GetSession(i, &control))) continue;
            if (FAILED(control.As(&control2))) continue;
            DWORD pid = 0;
            if (FAILED(control2->GetProcessId(&pid)) || pid == 0) continue;
            if (_wcsicmp(processImageName(pid).c_str(), L"cloudmusic.exe") != 0) continue;
            if (FAILED(control.As(&volume))) continue;
            if (FAILED(volume.As(&identity))) continue;

            const bool alreadyTracked = std::any_of(muted.begin(), muted.end(),
                [&](const MutedSession& entry) { return entry.identity.Get() == identity.Get(); });
            if (!alreadyTracked) {
                BOOL wasMuted = FALSE;
                if (SUCCEEDED(volume->GetMute(&wasMuted))) {
                    muted.push_back({volume, identity, wasMuted});
                }
            }
            volume->SetMute(TRUE, nullptr);
        }
    }
}

void restoreCloudMusicSessions(std::vector<MutedSession>& muted) {
    for (auto& entry : muted) {
        if (entry.volume) entry.volume->SetMute(entry.wasMuted, nullptr);
    }
    muted.clear();
}

void serverMain() {
    WSADATA data{};
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) {
        console::print("NCM PCM Bridge: WSAStartup failed");
        return;
    }
    const HRESULT comResult = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(comResult)) {
        pfc::string8 message;
        message << "NCM PCM Bridge: COM initialization failed (HRESULT 0x"
                << pfc::format_hex(static_cast<t_uint32>(comResult), 8) << ")";
        console::print(message);
        WSACleanup();
        return;
    }

    SOCKET listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (listener == INVALID_SOCKET) {
        WSACleanup();
        CoUninitialize();
        return;
    }
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        g_listenSocket = listener;
    }
    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_port = htons(kWebSocketPort);
    inet_pton(AF_INET, "127.0.0.1", &address.sin_addr);
    BOOL exclusive = TRUE;
    setsockopt(listener, SOL_SOCKET, SO_EXCLUSIVEADDRUSE,
        reinterpret_cast<const char*>(&exclusive), sizeof(exclusive));

    if (bind(listener, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == SOCKET_ERROR ||
        listen(listener, 1) == SOCKET_ERROR) {
        pfc::string8 message;
        message << "NCM PCM Bridge: cannot listen on 127.0.0.1:"
                << kWebSocketPort << " (error " << WSAGetLastError() << ")";
        console::print(message);
        closesocket(listener);
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_listenSocket = INVALID_SOCKET;
        }
        WSACleanup();
        CoUninitialize();
        return;
    }
    pfc::string8 listenMessage;
    listenMessage << "NCM PCM Bridge: listening on 127.0.0.1:" << kWebSocketPort;
    console::print(listenMessage);

    while (!g_stopping.load()) {
        fd_set readSet;
        FD_ZERO(&readSet);
        FD_SET(listener, &readSet);
        timeval timeout{};
        timeout.tv_sec = 0;
        timeout.tv_usec = 500000;
        const int ready = select(0, &readSet, nullptr, nullptr, &timeout);
        if (ready == 0) continue;
        if (ready == SOCKET_ERROR) {
            if (g_stopping.load()) break;
            continue;
        }
        SOCKET client = accept(listener, nullptr, nullptr);
        if (client == INVALID_SOCKET) {
            if (g_stopping.load()) break;
            continue;
        }
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_clientSocket = client;
        }
        DWORD receiveTimeoutMs = 5000;
        setsockopt(client, SOL_SOCKET, SO_RCVTIMEO,
            reinterpret_cast<const char*>(&receiveTimeoutMs), sizeof(receiveTimeoutMs));
        if (handshake(client)) {
            receiveTimeoutMs = 0;
            setsockopt(client, SOL_SOCKET, SO_RCVTIMEO,
                reinterpret_cast<const char*>(&receiveTimeoutMs), sizeof(receiveTimeoutMs));
            std::vector<MutedSession> muted;
            pcmQueue().reset();
            pcmQueue().setClientConnected(true);
            muteCloudMusicSessions(muted);
            queueStartLiveInput();
            console::print("NCM PCM Bridge: BetterNCM connected; CloudMusic session muted");

            auto lastMuteScan = std::chrono::steady_clock::now();
            while (!g_stopping.load() && receiveFrame(client)) {
                const auto now = std::chrono::steady_clock::now();
                if (now - lastMuteScan >= std::chrono::seconds(1)) {
                    muteCloudMusicSessions(muted);
                    lastMuteScan = now;
                }
            }

            pcmQueue().setClientConnected(false);
            pcmQueue().reset();
            restoreCloudMusicSessions(muted);
            console::print("NCM PCM Bridge: BetterNCM disconnected; CloudMusic mute restored");
        }
        shutdown(client, SD_BOTH);
        closesocket(client);
        {
            std::lock_guard<std::mutex> guard(g_socketMutex);
            g_clientSocket = INVALID_SOCKET;
        }
    }

    closesocket(listener);
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        g_listenSocket = INVALID_SOCKET;
    }
    CoUninitialize();
    WSACleanup();
}

} // namespace

void PcmQueue::push(const uint8_t* data, size_t bytes) {
    bytes -= bytes % kBytesPerFrame;
    if (bytes == 0) return;
    std::vector<uint8_t> packet(data, data + bytes);
    {
        std::lock_guard<std::mutex> guard(m_mutex);
        if (bytes > kMaxQueuedBytes) {
            packet.erase(packet.begin(), packet.end() - kMaxQueuedBytes);
            bytes = packet.size();
        }
        while (!m_packets.empty() && m_queuedBytes + bytes > kMaxQueuedBytes) {
            m_queuedBytes -= m_packets.front().size();
            m_packets.pop_front();
            m_dropped.fetch_add(1);
        }
        m_queuedBytes += bytes;
        m_packets.emplace_back(std::move(packet));
        m_received.fetch_add(1);
    }
    m_cv.notify_one();
}

bool PcmQueue::pop(std::vector<uint8_t>& out, abort_callback& abort) {
    std::unique_lock<std::mutex> lock(m_mutex);
    for (;;) {
        if (abort.is_aborting()) abort.check();

        if (!m_connected.load() && m_packets.empty()) return false;

        // foobar2000's decoder thread reads ahead. Starting it from an empty
        // live queue makes normal 10-30 ms callback jitter look like an
        // underrun. Build a generous real-PCM cushion once, then never fabricate
        // silence between two NCM packets: blocking preserves sample
        // continuity and lets foobar2000's own output buffer absorb jitter.
        if (!m_prefilled) {
            if (m_queuedBytes >= kPrefillBytes) {
                m_prefilled = true;
            } else {
                m_cv.wait_for(lock, std::chrono::milliseconds(20));
                continue;
            }
        }

        if (!m_packets.empty()) {
            out = std::move(m_packets.front());
            m_queuedBytes -= out.size();
            m_packets.pop_front();
            return true;
        }

        m_cv.wait_for(lock, std::chrono::milliseconds(20));
    }
}

void PcmQueue::reset() {
    std::lock_guard<std::mutex> guard(m_mutex);
    m_packets.clear();
    m_queuedBytes = 0;
    m_prefilled = false;
    m_cv.notify_all();
}

void PcmQueue::setClientConnected(bool connected) {
    m_connected.store(connected);
    m_cv.notify_all();
}
bool PcmQueue::clientConnected() const noexcept { return m_connected.load(); }
uint64_t PcmQueue::packetsReceived() const noexcept { return m_received.load(); }
uint64_t PcmQueue::packetsDropped() const noexcept { return m_dropped.load(); }

PcmQueue& pcmQueue() {
    static PcmQueue instance;
    return instance;
}

void startServer() {
    if (g_serverThread.joinable()) return;
    g_stopping.store(false);
    g_serverThread = std::thread(serverMain);
}

void stopServer() {
    g_stopping.store(true);
    {
        std::lock_guard<std::mutex> guard(g_socketMutex);
        if (g_clientSocket != INVALID_SOCKET) shutdown(g_clientSocket, SD_BOTH);
        if (g_listenSocket != INVALID_SOCKET) shutdown(g_listenSocket, SD_BOTH);
    }
    if (g_serverThread.joinable()) g_serverThread.join();
    pcmQueue().setClientConnected(false);
    pcmQueue().reset();
}

} // namespace ncmbridge
