#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <commctrl.h>
#include <objbase.h>
#include <string>
#include <atomic>
#include <cwchar>
#include <thread>

enum class Mode { Normal, Update, Silent };

constexpr auto caption = L"Preparing Whisper Windows Setup";
constexpr auto activate = WM_APP + 1;
static std::atomic<DWORD> childId{};
static std::atomic<int> result{-1};

static BOOL CALLBACK findDialog(HWND w, LPARAM data) {
    DWORD pid = 0;
    GetWindowThreadProcessId(w, &pid);
    if (pid != childId || !IsWindowVisible(w) || GetWindow(w, GW_OWNER)) return TRUE;
    *reinterpret_cast<HWND*>(data) = w;
    return FALSE;
}

static HWND setupDialog() {
    HWND dialog = nullptr;
    if (childId) EnumWindows(findDialog, reinterpret_cast<LPARAM>(&dialog));
    return dialog;
}

// Only stage the small .NET setup host. The app ZIP stays in this EXE.
static int launch(Mode mode) {
    wchar_t temp[32768], self[32768], id[40];
    GUID guid;
    DWORD n = GetTempPathW(ARRAYSIZE(temp), temp);
    if (!n || n >= ARRAYSIZE(temp) || FAILED(CoCreateGuid(&guid)) ||
        !StringFromGUID2(guid, id, ARRAYSIZE(id))) return 1;
    n = GetModuleFileNameW(nullptr, self, ARRAYSIZE(self));
    if (!n || n >= ARRAYSIZE(self)) return 1;
    auto res = FindResourceW(nullptr, MAKEINTRESOURCEW(101), RT_RCDATA);
    auto bytes = SizeofResource(nullptr, res);
    auto data = LockResource(LoadResource(nullptr, res));
    if (!data || !bytes) return 1;

    std::wstring dir = std::wstring(temp) + L"WhisperSetup-" + id;
    auto exe = dir + L"\\WhisperWindowsSetup.exe";
    const wchar_t* flag = mode == Mode::Update ? L" --update" : mode == Mode::Silent ? L" --silent" : L"";
    auto args = L"\"" + exe + L"\" --package \"" + self + L"\"" + flag;
    if (!CreateDirectoryW(dir.c_str(), nullptr)) return 1;
    int code = 1;
    HANDLE file = CreateFileW(exe.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file != INVALID_HANDLE_VALUE) {
        DWORD written = 0;
        bool ok = WriteFile(file, data, bytes, &written, nullptr) && written == bytes;
        CloseHandle(file);
        STARTUPINFOW si{sizeof(si)};
        PROCESS_INFORMATION pi{};
        if (ok && CreateProcessW(exe.c_str(), args.data(), nullptr, nullptr, FALSE, 0, nullptr, dir.c_str(), &si, &pi)) {
            childId = pi.dwProcessId;
            CloseHandle(pi.hThread);
            WaitForSingleObject(pi.hProcess, INFINITE);
            DWORD exitCode = 1;
            if (GetExitCodeProcess(pi.hProcess, &exitCode)) {
                if (exitCode == 0) code = 0;
                else if (exitCode == 2) code = 2;
            }
            CloseHandle(pi.hProcess);
        }
        for (int i=0; i<10 && !DeleteFileW(exe.c_str()); ++i) Sleep(50);
    }
    RemoveDirectoryW(dir.c_str());
    return code;
}

static INT_PTR CALLBACK splash(HWND w, UINT msg, WPARAM, LPARAM) {
    switch (msg) {
    case WM_INITDIALOG:
        SendDlgItemMessageW(w, 12, PBM_SETMARQUEE, TRUE, 22);
        SendMessageW(w, WM_SETICON, ICON_SMALL, (LPARAM)LoadIconW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(1)));
        return TRUE;
    case WM_CLOSE: return TRUE;
    case activate:
        if (HWND target = setupDialog()) SetForegroundWindow(GetLastActivePopup(target));
        else SetForegroundWindow(w);
        return TRUE;
    }
    return FALSE;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR args, int) {
    std::wstring trimmed = args ? args : L"";
    while (!trimmed.empty() && (trimmed.front() == L' ' || trimmed.front() == L'\t')) trimmed.erase(trimmed.begin());
    while (!trimmed.empty() && (trimmed.back() == L' ' || trimmed.back() == L'\t')) trimmed.pop_back();
    Mode mode = Mode::Normal;
    if (_wcsicmp(trimmed.c_str(), L"--update") == 0) mode = Mode::Update;
    else if (_wcsicmp(trimmed.c_str(), L"--silent") == 0 ||
             _wcsicmp(trimmed.c_str(), L"/s") == 0 ||
             _wcsicmp(trimmed.c_str(), L"/silent") == 0) mode = Mode::Silent;

    HANDLE lock = CreateMutexW(nullptr, FALSE, L"Local\\WhisperWindows.Setup.Launcher");
    if (!lock) return 1;
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        if (mode != Mode::Silent) {
            if (auto first = FindWindowW(L"#32770", caption)) PostMessageW(first, activate, 0, 0);
        }
        CloseHandle(lock);
        return mode == Mode::Silent ? 1 : 0;
    }
    if (mode == Mode::Silent) {
        int code = launch(Mode::Silent);
        CloseHandle(lock);
        return code == 0 ? 0 : 1;
    }
    INITCOMMONCONTROLSEX controls{sizeof(controls), ICC_PROGRESS_CLASS};
    InitCommonControlsEx(&controls);
    HWND w = CreateDialogW(instance, MAKEINTRESOURCEW(10), nullptr, splash);
    if (!w) {
        CloseHandle(lock);
        MessageBoxW(nullptr, L"Could not open setup. Please download the installer again.", caption, MB_ICONERROR);
        return 1;
    }
    ShowWindow(w, SW_SHOW);
    UpdateWindow(w);
    std::thread worker([mode] {
        result = launch(mode);
    });
    HANDLE thread = worker.native_handle();
    bool waiting = true;
    while (result < 0) {
        MsgWaitForMultipleObjects(1, &thread, FALSE, waiting ? 30 : INFINITE, QS_ALLINPUT);
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        if (waiting && setupDialog()) {
            SendDlgItemMessageW(w, 12, PBM_SETMARQUEE, FALSE, 0);
            ShowWindow(w, SW_HIDE);
            waiting = false;
        }
    }
    worker.join();
    if (result == 1) MessageBoxW(nullptr, L"Setup could not start or closed unexpectedly. Check free space in your temporary folder and download setup again.", caption, MB_ICONERROR);
    DestroyWindow(w);
    CloseHandle(lock);
    return result == 0 ? 0 : 1;
}
