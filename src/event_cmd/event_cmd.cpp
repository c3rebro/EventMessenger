// event_cmd.exe - the connector between SimonsVoss LSM and EventMessenger.
//
// LSM ("Simplified Event Management") starts this program for every lock event and passes ONE ';'-separated argument string:
//
//   1;9;2026.12.19-10:00:00;0x0000;00FR7LP;15507;20;0;"Eichenstrasse 21";"Haustuer_00020 / 00FR7LP";" / ";
//
// The program sends that command line, unchanged and as UTF-16, to the running EventMessenger through the named pipe
// \\.\pipe\EA2pipe and exits. It decides nothing and parses nothing: all interpretation happens in EventMessenger.
//
// Wire format (keep in sync with src/EventMessenger.Core/Pipe/PipeProtocol.cs):
//   client -> server:  'E' 'M' | version (1 byte) | payload length in bytes (UInt32 little endian) | payload (UTF-16LE)
//   server -> client:  one byte, 0x06 = accepted, 0x15 = rejected
//
// If EventMessenger cannot be reached or does not accept the message, one line is appended to event_cmd_exe.txt next to this
// exe, so that no event vanishes without a trace.

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>

#include <cstdio>
#include <cstring>
#include <string>
#include <vector>

namespace
{
    // ---- protocol -------------------------------------------------------------------------------------------------------

    const wchar_t PipeName[] = L"\\\\.\\pipe\\EA2pipe";
    const BYTE ProtocolVersion = 1;
    const DWORD HeaderSize = 7;
    const DWORD MaxPayloadBytes = 64 * 1024;
    const BYTE Ack = 0x06;

    // ---- behaviour ------------------------------------------------------------------------------------------------------

    // Exit codes. LSM may ignore them; they make a manual test and the logs of LSM meaningful.
    enum ExitCode
    {
        Delivered = 0,
        AppNotRunning = 2,          // nobody listens on the pipe (EventMessenger is not running)
        NoArguments = 3,            // started without any argument
        Rejected = 4,               // EventMessenger answered, but did not accept the message
        CommunicationError = 5,     // pipe busy for too long, access denied, no answer in time, broken connection
        TooLong = 6                 // does not fit the protocol (cannot happen with a real command line: Windows allows 32767 characters)
    };

    const DWORD BusyBudgetMs = 8000;            // how long to wait for a free pipe instance when all are busy
    const DWORD NotFoundBudgetMs = 1500;        // the pipe may be missing for a moment while EventMessenger restarts its listener
    const DWORD IoTimeoutMs = 5000;             // for sending the message and, separately, for the answer
    const DWORD MaxFallbackFileBytes = 256 * 1024;

    // ---- connecting -----------------------------------------------------------------------------------------------------

    enum class Connect { Ok, NotRunning, Failed };

    Connect OpenPipe(HANDLE& pipe, DWORD& error)
    {
        const ULONGLONG start = GetTickCount64();

        for (;;)
        {
            pipe = CreateFileW(PipeName, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);

            if (pipe != INVALID_HANDLE_VALUE)
                return Connect::Ok;

            error = GetLastError();
            const ULONGLONG elapsed = GetTickCount64() - start;

            if (error == ERROR_PIPE_BUSY)
            {
                // every instance is serving someone else: wait until one is free
                if (elapsed >= BusyBudgetMs)
                    return Connect::Failed;

                const ULONGLONG left = BusyBudgetMs - elapsed;

                if (!WaitNamedPipeW(PipeName, left < 2000 ? static_cast<DWORD>(left) : 2000) && GetLastError() != ERROR_SEM_TIMEOUT)
                    Sleep(50);      // failed at once (e.g. the pipe vanished): do not spin

                continue;
            }

            if (error == ERROR_FILE_NOT_FOUND)
            {
                if (elapsed >= NotFoundBudgetMs)
                    return Connect::NotRunning;

                Sleep(100);
                continue;
            }

            return Connect::Failed;     // typically ERROR_ACCESS_DENIED: the pipe belongs to another account
        }
    }

    // ---- sending --------------------------------------------------------------------------------------------------------

    // Reads or writes exactly `length` bytes within `timeoutMs`. On failure `error` is the Win32 error (WAIT_TIMEOUT for a timeout).
    bool Transfer(HANDLE pipe, bool write, void* buffer, DWORD length, DWORD timeoutMs, DWORD& error)
    {
        OVERLAPPED overlapped = {};
        overlapped.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);

        if (overlapped.hEvent == nullptr)
        {
            error = GetLastError();
            return false;
        }

        DWORD transferred = 0;
        bool success = false;
        BOOL started = write ? WriteFile(pipe, buffer, length, nullptr, &overlapped)
                             : ReadFile(pipe, buffer, length, nullptr, &overlapped);

        if (!started && GetLastError() != ERROR_IO_PENDING)
        {
            error = GetLastError();
        }
        else if (!started && WaitForSingleObject(overlapped.hEvent, timeoutMs) != WAIT_OBJECT_0)
        {
            // Stop the request and wait until it is really finished: buffer and OVERLAPPED live on our stack. The request may have
            // completed just before the cancel, in which case the result below says so and it counts as success.
            CancelIoEx(pipe, &overlapped);
            success = GetOverlappedResult(pipe, &overlapped, &transferred, TRUE) != FALSE && transferred == length;
            error = success ? ERROR_SUCCESS : WAIT_TIMEOUT;
        }
        else
        {
            success = GetOverlappedResult(pipe, &overlapped, &transferred, FALSE) != FALSE && transferred == length;
            error = success ? ERROR_SUCCESS : (GetLastError() != ERROR_SUCCESS ? GetLastError() : ERROR_BROKEN_PIPE);
        }

        CloseHandle(overlapped.hEvent);
        return success;
    }

    std::wstring WithError(const wchar_t* text, DWORD error)
    {
        return std::wstring(text) + L" (error " + std::to_wstring(error) + L")";
    }

    ExitCode Deliver(const std::wstring& message, std::wstring& reason)
    {
        HANDLE pipe = INVALID_HANDLE_VALUE;
        DWORD error = 0;

        switch (OpenPipe(pipe, error))
        {
        case Connect::NotRunning:
            reason = L"EventMessenger is not running (pipe not found)";
            return AppNotRunning;

        case Connect::Failed:
            reason = error == ERROR_ACCESS_DENIED ? L"access to the pipe was denied (EventMessenger runs under another Windows account?)"
                   : error == ERROR_PIPE_BUSY ? L"the pipe stayed busy"
                   : WithError(L"could not open the pipe", error);
            return CommunicationError;

        case Connect::Ok:
            break;
        }

        const DWORD payloadBytes = static_cast<DWORD>(message.size() * sizeof(wchar_t));
        std::vector<BYTE> frame(HeaderSize + payloadBytes);
        frame[0] = 'E';
        frame[1] = 'M';
        frame[2] = ProtocolVersion;
        frame[3] = static_cast<BYTE>(payloadBytes);
        frame[4] = static_cast<BYTE>(payloadBytes >> 8);
        frame[5] = static_cast<BYTE>(payloadBytes >> 16);
        frame[6] = static_cast<BYTE>(payloadBytes >> 24);
        std::memcpy(frame.data() + HeaderSize, message.data(), payloadBytes);

        ExitCode result = Delivered;
        BYTE answer = 0;

        if (!Transfer(pipe, true, frame.data(), static_cast<DWORD>(frame.size()), IoTimeoutMs, error))
        {
            reason = error == WAIT_TIMEOUT ? L"EventMessenger did not take the message in time" : WithError(L"could not send the message", error);
            result = CommunicationError;
        }
        else if (!Transfer(pipe, false, &answer, 1, IoTimeoutMs, error))
        {
            reason = error == WAIT_TIMEOUT ? L"EventMessenger did not answer in time" : WithError(L"no answer from EventMessenger", error);
            result = CommunicationError;
        }
        else if (answer != Ack)
        {
            reason = L"EventMessenger rejected the message";
            result = Rejected;
        }

        CloseHandle(pipe);      // the server waits for this hang-up before it serves the next client on this instance
        return result;
    }

    // ---- fallback file --------------------------------------------------------------------------------------------------

    std::wstring ExeDirectory()
    {
        wchar_t path[2 * MAX_PATH];
        const DWORD length = GetModuleFileNameW(nullptr, path, ARRAYSIZE(path));

        if (length == 0 || length >= ARRAYSIZE(path))
            return std::wstring();

        const std::wstring full(path, length);
        const size_t slash = full.find_last_of(L'\\');
        return slash == std::wstring::npos ? std::wstring() : full.substr(0, slash + 1);
    }

    std::string ToUtf8(const std::wstring& text)
    {
        if (text.empty())
            return std::string();

        const int bytes = WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);

        if (bytes <= 0)
            return std::string();

        std::string utf8(static_cast<size_t>(bytes), '\0');
        WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), &utf8[0], bytes, nullptr, nullptr);
        return utf8;
    }

    // Appends "time  reason  command line" to event_cmd_exe.txt next to the exe. Failures are ignored: there is nowhere left to report them.
    void WriteFallback(const std::wstring& reason, const std::wstring& message)
    {
        const std::wstring directory = ExeDirectory();

        if (directory.empty())
            return;

        const std::wstring file = directory + L"event_cmd_exe.txt";

        // keep the file small: when it has grown too large the old content is moved aside (replacing the previous copy)
        WIN32_FILE_ATTRIBUTE_DATA info;

        if (GetFileAttributesExW(file.c_str(), GetFileExInfoStandard, &info) && (info.nFileSizeHigh != 0 || info.nFileSizeLow > MaxFallbackFileBytes))
            MoveFileExW(file.c_str(), (directory + L"event_cmd_exe.old.txt").c_str(), MOVEFILE_REPLACE_EXISTING);

        SYSTEMTIME now;
        GetLocalTime(&now);

        wchar_t stamp[40];
        swprintf_s(stamp, L"%04d-%02d-%02d %02d:%02d:%02d", now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);

        // one line per event: line breaks inside the LSM string (it may end in "\n\n") must not split the entry
        std::wstring oneLine = message;

        for (wchar_t& c : oneLine)
            if (c == L'\r' || c == L'\n')
                c = L' ';

        const size_t last = oneLine.find_last_not_of(L' ');
        oneLine.erase(last == std::wstring::npos ? 0 : last + 1);

        std::string text = ToUtf8(std::wstring(stamp) + L"  " + reason + L"  " + oneLine + L"\r\n");

        // FILE_APPEND_DATA alone: concurrent instances append whole lines instead of overwriting each other
        const HANDLE handle = CreateFileW(file.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);

        if (handle == INVALID_HANDLE_VALUE)
            return;

        if (GetLastError() != ERROR_ALREADY_EXISTS)
            text.insert(0, "\xEF\xBB\xBF");     // a new file gets a UTF-8 byte order mark so that editors show umlauts correctly

        DWORD written = 0;
        WriteFile(handle, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
        CloseHandle(handle);
    }
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR commandLine, int)
{
    // never show an error dialog of the system: nobody is there to click it away
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);

    try
    {
        // lpCmdLine is the raw command line behind the program name, quotes and all, as UTF-16 (no ANSI conversion anywhere)
        const std::wstring message(commandLine != nullptr ? commandLine : L"");

        if (message.find_first_not_of(L" \t\r\n") == std::wstring::npos)
            return NoArguments;

        if (message.size() * sizeof(wchar_t) > MaxPayloadBytes)
        {
            WriteFallback(L"command line too long for the protocol", message);
            return TooLong;
        }

        std::wstring reason;
        const ExitCode result = Deliver(message, reason);

        if (result != Delivered)
            WriteFallback(reason, message);

        return result;
    }
    catch (...)
    {
        return CommunicationError;
    }
}
