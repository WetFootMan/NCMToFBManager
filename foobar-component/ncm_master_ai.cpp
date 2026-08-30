// SPDX-License-Identifier: GPL-3.0-only
#include "stdafx.h"
#include "ncm_master_ai.h"

namespace ncmbridge {
namespace {

constexpr wchar_t kCloudMusicDll[] = L"cloudmusic.dll";
constexpr wchar_t kAiDll[] = L"neaudioaiif.dll";
constexpr char kAiFactory[] = "?Create@CNEAIAudioProcess@@SAPEAV1@XZ";
constexpr char kCloudMusicSha256[] =
    "421ba7a8140be89a13982e50aaae35fa3abd806c61d81275f73aad9b0a1c463a";
constexpr char kAiDllSha256[] =
    "d0bb2ad18d0a8a0a58dd2fca77560d11bac98e4a2346182056c09a5c5d06f08c";
constexpr char kModel192Sha256[] =
    "e6160a7d20c668fd219b9dbcbbfdbee38192dde644933c23d58a1fa4a7849f4c";
constexpr char kModel96Sha256[] =
    "7ef28bb2f8b2c040872aef560195c3f58f250970dc05fed8a82f9b964a4f5fdf";

// These RVAs are valid only for kCloudMusicSha256 and are never called before
// that exact file hash has been verified.
constexpr uintptr_t kDecryptRva = 0xCD4EE0;
constexpr uintptr_t kNativeStringDestroyRva = 0x6F340;
constexpr size_t kMaxModelBytes = 16 * 1024 * 1024;

struct NativeString {
    uint64_t storage[2]{};
    uint64_t size = 0;
    uint64_t capacity = 15;

    const uint8_t* data() const noexcept {
        if (capacity >= 16) {
            return reinterpret_cast<const uint8_t*>(
                static_cast<uintptr_t>(storage[0]));
        }
        return reinterpret_cast<const uint8_t*>(storage);
    }
};
static_assert(sizeof(NativeString) == 32, "Unexpected MSVC string ABI layout");

using DecryptFn = int (*)(const void*, int, NativeString&, int&);
using NativeStringDestroyFn = void (*)(NativeString*);
using CreateFn = void* (*)();
using NoArgFn = int (*)(void*);
using PushFn = int (*)(void*, void*, int);
using PullFn = int (*)(void*, void*, int&, uint8_t&);
using ParamsFn = void (*)(void*, int&, int&);
using LoadModelFn = int (*)(void*, void*, int, int, int);
using SelectFn = int (*)(void*, int, int);
using DestroyFn = void (*)(void*);

struct ModelCache {
    std::mutex mutex;
    std::vector<uint8_t> model192;
    std::vector<uint8_t> model96;
    std::wstring installDirectory;
};

ModelCache& modelCache() {
    static ModelCache cache;
    return cache;
}

std::wstring joinPath(const std::wstring& left, const std::wstring& right) {
    if (left.empty()) return right;
    if (left.back() == L'\\' || left.back() == L'/') return left + right;
    return left + L"\\" + right;
}

bool fileExists(const std::wstring& path) {
    const DWORD attributes = GetFileAttributesW(path.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES &&
        (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
}

std::wstring directoryName(const std::wstring& path) {
    const size_t separator = path.find_last_of(L"\\/");
    return separator == std::wstring::npos ? std::wstring() : path.substr(0, separator);
}

std::wstring findCloudMusicDirectory() {
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot != INVALID_HANDLE_VALUE) {
        PROCESSENTRY32W entry{};
        entry.dwSize = sizeof(entry);
        if (Process32FirstW(snapshot, &entry)) {
            do {
                if (_wcsicmp(entry.szExeFile, L"cloudmusic.exe") != 0) continue;
                HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,
                    FALSE, entry.th32ProcessID);
                if (process == nullptr) continue;
                std::vector<wchar_t> path(32768);
                DWORD length = static_cast<DWORD>(path.size());
                const BOOL ok = QueryFullProcessImageNameW(
                    process, 0, path.data(), &length);
                CloseHandle(process);
                if (ok && length > 0) {
                    CloseHandle(snapshot);
                    return directoryName(std::wstring(path.data(), length));
                }
            } while (Process32NextW(snapshot, &entry));
        }
        CloseHandle(snapshot);
    }

    wchar_t programFiles[32768]{};
    const DWORD length = GetEnvironmentVariableW(
        L"ProgramFiles", programFiles, static_cast<DWORD>(std::size(programFiles)));
    if (length > 0 && length < std::size(programFiles)) {
        const std::wstring fallback = joinPath(programFiles, L"NetEase\\CloudMusic");
        if (fileExists(joinPath(fallback, kCloudMusicDll))) return fallback;
    }
    return {};
}

bool readFile(const std::wstring& path, std::vector<uint8_t>& output,
              size_t maximumBytes, std::string& reason) {
    output.clear();
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        reason = "cannot open required file";
        return false;
    }
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart <= 0 ||
        static_cast<uint64_t>(size.QuadPart) > maximumBytes) {
        CloseHandle(file);
        reason = "required file has an invalid size";
        return false;
    }
    output.resize(static_cast<size_t>(size.QuadPart));
    size_t offset = 0;
    while (offset < output.size()) {
        const DWORD request = static_cast<DWORD>(std::min<size_t>(
            output.size() - offset, 1024 * 1024));
        DWORD read = 0;
        if (!ReadFile(file, output.data() + offset, request, &read, nullptr) || read == 0) {
            CloseHandle(file);
            output.clear();
            reason = "cannot read required file";
            return false;
        }
        offset += read;
    }
    CloseHandle(file);
    return true;
}

bool sha256(const std::wstring& path, std::string& output) {
    output.clear();
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    HANDLE file = INVALID_HANDLE_VALUE;
    std::vector<uint8_t> hashObject;
    std::vector<uint8_t> digest;
    bool success = false;

    do {
        if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM,
                nullptr, 0) < 0) break;
        DWORD objectLength = 0;
        DWORD digestLength = 0;
        DWORD returned = 0;
        if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH,
                reinterpret_cast<PUCHAR>(&objectLength), sizeof(objectLength),
                &returned, 0) < 0) break;
        if (BCryptGetProperty(algorithm, BCRYPT_HASH_LENGTH,
                reinterpret_cast<PUCHAR>(&digestLength), sizeof(digestLength),
                &returned, 0) < 0 || digestLength != 32) break;
        hashObject.resize(objectLength);
        digest.resize(digestLength);
        if (BCryptCreateHash(algorithm, &hash, hashObject.data(),
                static_cast<ULONG>(hashObject.size()), nullptr, 0, 0) < 0) break;

        file = CreateFileW(path.c_str(), GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file == INVALID_HANDLE_VALUE) break;
        std::vector<uint8_t> buffer(1024 * 1024);
        for (;;) {
            DWORD read = 0;
            if (!ReadFile(file, buffer.data(), static_cast<DWORD>(buffer.size()),
                    &read, nullptr)) break;
            if (read == 0) {
                if (BCryptFinishHash(hash, digest.data(),
                        static_cast<ULONG>(digest.size()), 0) < 0) break;
                static constexpr char digits[] = "0123456789abcdef";
                output.reserve(digest.size() * 2);
                for (const uint8_t byte : digest) {
                    output.push_back(digits[byte >> 4]);
                    output.push_back(digits[byte & 0x0f]);
                }
                success = true;
                break;
            }
            if (BCryptHashData(hash, buffer.data(), read, 0) < 0) break;
        }
    } while (false);

    if (file != INVALID_HANDLE_VALUE) CloseHandle(file);
    if (hash != nullptr) BCryptDestroyHash(hash);
    if (algorithm != nullptr) BCryptCloseAlgorithmProvider(algorithm, 0);
    return success;
}

bool verifyHash(const std::wstring& path, const char* expected, std::string& reason) {
    std::string actual;
    if (!sha256(path, actual)) {
        reason = "cannot hash required file";
        return false;
    }
    if (_stricmp(actual.c_str(), expected) != 0) {
        reason = "installed NetEase component or model version is not supported";
        return false;
    }
    return true;
}

bool getLocalAppData(std::wstring& output) {
    std::vector<wchar_t> value(32768);
    const DWORD length = GetEnvironmentVariableW(
        L"LOCALAPPDATA", value.data(), static_cast<DWORD>(value.size()));
    if (length == 0 || length >= value.size()) return false;
    output.assign(value.data(), length);
    return true;
}

bool parseFilesDirectory(const std::vector<uint8_t>& config, std::wstring& output) {
    const std::string text(config.begin(), config.end());
    const std::string key = "\"filesdir\"";
    size_t position = text.find(key);
    if (position == std::string::npos) return false;
    position = text.find(':', position + key.size());
    if (position == std::string::npos) return false;
    position = text.find('"', position + 1);
    if (position == std::string::npos) return false;
    const size_t end = text.find('"', position + 1);
    if (end == std::string::npos || end == position + 1 || end - position > 80) return false;
    const std::string value = text.substr(position + 1, end - position - 1);
    if (!std::all_of(value.begin(), value.end(), [](const unsigned char c) {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                (c >= '0' && c <= '9') || c == '_' || c == '-';
        })) return false;
    output.assign(value.begin(), value.end());
    return true;
}

bool guardedDecrypt(DecryptFn function, const std::vector<uint8_t>& encrypted,
                    NativeString& output, int& detail, int& result) noexcept {
    __try {
        result = function(encrypted.data(), static_cast<int>(encrypted.size()),
            output, detail);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedNativeStringDestroy(NativeStringDestroyFn function,
                                NativeString& value) noexcept {
    __try {
        function(&value);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool decryptModel(HMODULE cloudMusic, const std::vector<uint8_t>& encrypted,
                  std::vector<uint8_t>& decrypted, std::string& reason) {
    auto base = reinterpret_cast<uint8_t*>(cloudMusic);
    const auto decrypt = reinterpret_cast<DecryptFn>(base + kDecryptRva);
    const auto destroy = reinterpret_cast<NativeStringDestroyFn>(
        base + kNativeStringDestroyRva);
    NativeString native;
    int detail = 0;
    int result = -1;
    const bool invoked = guardedDecrypt(decrypt, encrypted, native, detail, result);
    bool valid = invoked && result == 0 && detail == 1 && native.size > 0 &&
        native.size <= kMaxModelBytes && native.data() != nullptr;
    if (valid) {
        decrypted.assign(native.data(), native.data() + native.size);
    }
    const bool destroyed = guardedNativeStringDestroy(destroy, native);
    if (!valid || !destroyed) {
        decrypted.clear();
        reason = invoked ? "NetEase model decryption failed" :
            "NetEase model decryptor raised an exception";
        return false;
    }
    return true;
}

bool loadModels(ModelCache& cache, std::string& reason) {
    const std::wstring install = findCloudMusicDirectory();
    if (install.empty()) {
        reason = "cannot locate the running NetEase Cloud Music installation";
        return false;
    }
    const std::wstring cloudPath = joinPath(install, kCloudMusicDll);
    const std::wstring aiPath = joinPath(install, kAiDll);
    if (!verifyHash(cloudPath, kCloudMusicSha256, reason) ||
        !verifyHash(aiPath, kAiDllSha256, reason)) return false;

    std::wstring localAppData;
    if (!getLocalAppData(localAppData)) {
        reason = "LOCALAPPDATA is unavailable";
        return false;
    }
    const std::wstring resourceRoot = joinPath(localAppData,
        L"NetEase\\CloudMusic\\aioresource\\2332204");
    const std::wstring configPath = joinPath(resourceRoot, L"2332204.cfg");
    std::vector<uint8_t> config;
    if (!readFile(configPath, config, 1024 * 1024, reason)) return false;
    std::wstring filesDirectory;
    if (!parseFilesDirectory(config, filesDirectory)) {
        reason = "cannot parse the NetEase Master model configuration";
        return false;
    }
    const std::wstring modelRoot = joinPath(resourceRoot, filesDirectory);
    const std::wstring model192Path = joinPath(modelRoot, L"model_192k");
    const std::wstring model96Path = joinPath(modelRoot, L"model_96k");
    if (!verifyHash(model192Path, kModel192Sha256, reason) ||
        !verifyHash(model96Path, kModel96Sha256, reason)) return false;

    // Decrypted models can stay in this foobar2000 process, but every new
    // processor must still prove that the currently installed DLLs and model
    // files are the exact supported build. This prevents a client update made
    // between tracks from bypassing the version lock through a warm cache.
    if (!cache.model192.empty() && !cache.model96.empty() &&
        _wcsicmp(cache.installDirectory.c_str(), install.c_str()) == 0) {
        return true;
    }

    std::vector<uint8_t> encrypted192;
    std::vector<uint8_t> encrypted96;
    if (!readFile(model192Path, encrypted192, kMaxModelBytes, reason) ||
        !readFile(model96Path, encrypted96, kMaxModelBytes, reason)) return false;

    HMODULE cloudMusic = LoadLibraryExW(
        cloudPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (cloudMusic == nullptr) {
        reason = "cannot load the supported NetEase decoder module";
        return false;
    }
    std::vector<uint8_t> decrypted192;
    std::vector<uint8_t> decrypted96;
    const bool decrypted = decryptModel(
        cloudMusic, encrypted192, decrypted192, reason) &&
        decryptModel(cloudMusic, encrypted96, decrypted96, reason);
    FreeLibrary(cloudMusic);
    if (!decrypted) return false;

    cache.model192 = std::move(decrypted192);
    cache.model96 = std::move(decrypted96);
    cache.installDirectory = install;
    return true;
}

template<typename Function>
Function vtableFunction(void* object, size_t slot) noexcept {
    if (object == nullptr) return nullptr;
    auto table = *reinterpret_cast<void***>(object);
    return table == nullptr ? nullptr : reinterpret_cast<Function>(table[slot]);
}

bool guardedCreate(CreateFn function, void*& object) noexcept {
    __try {
        object = function();
        return object != nullptr;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        object = nullptr;
        return false;
    }
}

bool guardedNoArg(void* object, size_t slot, int& result) noexcept {
    __try {
        const auto function = vtableFunction<NoArgFn>(object, slot);
        if (function == nullptr) return false;
        result = function(object);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedLoadModel(void* object, void* data, int bytes,
                      int type, int mode, int& result) noexcept {
    __try {
        const auto function = vtableFunction<LoadModelFn>(object, 10);
        if (function == nullptr) return false;
        result = function(object, data, bytes, type, mode);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedSelect(void* object, int type, int mode, int& result) noexcept {
    __try {
        const auto function = vtableFunction<SelectFn>(object, 12);
        if (function == nullptr) return false;
        result = function(object, type, mode);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedParams(void* object, int& rate, int& channels) noexcept {
    __try {
        const auto function = vtableFunction<ParamsFn>(object, 6);
        if (function == nullptr) return false;
        function(object, rate, channels);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedPush(void* object, void* data, int bytes, int& result) noexcept {
    __try {
        const auto function = vtableFunction<PushFn>(object, 2);
        if (function == nullptr) return false;
        result = function(object, data, bytes);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedPull(void* object, void* data, int& bytes,
                 uint8_t& flag, int& result) noexcept {
    __try {
        const auto function = vtableFunction<PullFn>(object, 3);
        if (function == nullptr) return false;
        result = function(object, data, bytes, flag);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool guardedDestroy(void* object) noexcept {
    __try {
        const auto function = vtableFunction<DestroyFn>(object, 15);
        if (function == nullptr) return false;
        function(object);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

} // namespace

std::unique_ptr<MasterAiProcessor> MasterAiProcessor::create(std::string& reason) {
    auto instance = std::unique_ptr<MasterAiProcessor>(new MasterAiProcessor());
    if (!instance->initialize(reason)) return {};
    return instance;
}

MasterAiProcessor::~MasterAiProcessor() {
    if (m_object != nullptr) {
        const bool destroyed = guardedDestroy(m_object);
        m_object = nullptr;
        // If destruction itself faulted, retaining the module is safer than
        // unloading code that an incompletely destroyed object may still use.
        if (!destroyed) m_aiModule = nullptr;
    }
    if (m_aiModule != nullptr) FreeLibrary(m_aiModule);
}

bool MasterAiProcessor::initialize(std::string& reason) {
    ModelCache& cache = modelCache();
    std::lock_guard<std::mutex> guard(cache.mutex);
    if (!loadModels(cache, reason)) return false;

    const std::wstring aiPath = joinPath(cache.installDirectory, kAiDll);
    m_aiModule = LoadLibraryExW(aiPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (m_aiModule == nullptr) {
        reason = "cannot load NetEase AI processor";
        return false;
    }
    const auto createFunction = reinterpret_cast<CreateFn>(GetProcAddress(
        m_aiModule, kAiFactory));
    if (createFunction == nullptr || !guardedCreate(createFunction, m_object)) {
        reason = "cannot create NetEase AI processor";
        return false;
    }

    int result192 = -1;
    int result96 = -1;
    if (!guardedLoadModel(m_object, cache.model192.data(),
            static_cast<int>(cache.model192.size()), 2, 5, result192) || result192 != 0 ||
        !guardedLoadModel(m_object, cache.model96.data(),
            static_cast<int>(cache.model96.size()), 1, 5, result96) || result96 != 0) {
        reason = "NetEase AI model initialization failed";
        return false;
    }
    m_pullBuffer.resize(64 * 1024);
    return reset(reason);
}

bool MasterAiProcessor::reset(std::string& reason) {
    int resetResult = -1;
    int selectResult = -1;
    int initResult = -1;
    int rate = 0;
    int channelCount = 0;
    if (!guardedNoArg(m_object, 1, resetResult) || resetResult != 0 ||
        !guardedSelect(m_object, 2, 5, selectResult) || selectResult != 0 ||
        !guardedNoArg(m_object, 0, initResult) || initResult != 0 ||
        !guardedParams(m_object, rate, channelCount) ||
        rate != static_cast<int>(sampleRate()) ||
        channelCount != static_cast<int>(channels())) {
        reason = "NetEase AI reset or format negotiation failed";
        return false;
    }
    m_finishSent = false;
    m_finished = false;
    return true;
}

bool MasterAiProcessor::push(const float* interleavedSamples, size_t valueCount,
                             std::string& reason) {
    if (m_finishSent || interleavedSamples == nullptr || valueCount == 0 ||
        valueCount % channels() != 0 ||
        valueCount > static_cast<size_t>(std::numeric_limits<int>::max() / sizeof(float))) {
        reason = "invalid PCM block for NetEase AI";
        return false;
    }
    int result = -1;
    if (!guardedPush(m_object, const_cast<float*>(interleavedSamples),
            static_cast<int>(valueCount * sizeof(float)), result) || result != 0) {
        reason = "NetEase AI rejected a PCM block";
        return false;
    }
    return true;
}

bool MasterAiProcessor::finish(std::string& reason) {
    if (m_finishSent) return true;
    int result = -1;
    if (!guardedPush(m_object, nullptr, 0, result) || result != 0) {
        reason = "NetEase AI flush request failed";
        return false;
    }
    m_finishSent = true;
    return true;
}

MasterAiProcessor::PullResult MasterAiProcessor::pull(
        std::vector<float>& output, std::string& reason) {
    output.clear();
    if (m_finished) return PullResult::Finished;
    int bytes = static_cast<int>(m_pullBuffer.size() * sizeof(float));
    uint8_t flag = 0;
    int result = -1;
    if (!guardedPull(m_object, m_pullBuffer.data(), bytes, flag, result) ||
        result != 0 || bytes < 0 ||
        bytes > static_cast<int>(m_pullBuffer.size() * sizeof(float)) ||
        bytes % (sizeof(float) * channels()) != 0) {
        reason = "NetEase AI returned an invalid PCM block";
        return PullResult::Error;
    }
    if (bytes > 0) {
        output.assign(m_pullBuffer.begin(),
            m_pullBuffer.begin() + bytes / sizeof(float));
        if (flag != 0) m_finished = true;
        return PullResult::Output;
    }
    if (flag != 0) {
        m_finished = true;
        return PullResult::Finished;
    }
    return PullResult::Empty;
}

} // namespace ncmbridge
