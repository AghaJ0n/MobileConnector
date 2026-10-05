typedef unsigned char BYTE;
typedef unsigned short WORD;
typedef unsigned long DWORD;
typedef int BOOL;
typedef void* HANDLE;
typedef void* HMODULE;
typedef void* PVOID;
typedef unsigned short WCHAR;
typedef WCHAR* LPWSTR;
typedef const WCHAR* LPCWSTR;
typedef void* HWND;

#define WINAPI __stdcall
#define NULL ((void*)0)
#define INVALID_FILE_ATTRIBUTES 0xFFFFFFFFUL
#define FILE_ATTRIBUTE_DIRECTORY 0x00000010UL
#define MB_OK 0x00000000UL
#define MB_ICONERROR 0x00000010UL
#define CREATE_NO_WINDOW 0x08000000UL
#define INFINITE 0xFFFFFFFFUL
#define STILL_ACTIVE 259UL

#pragma pack(push, 8)
typedef struct _STARTUPINFOW {
    DWORD cb; LPWSTR lpReserved; LPWSTR lpDesktop; LPWSTR lpTitle;
    DWORD dwX; DWORD dwY; DWORD dwXSize; DWORD dwYSize; DWORD dwXCountChars; DWORD dwYCountChars;
    DWORD dwFillAttribute; DWORD dwFlags; WORD wShowWindow; WORD cbReserved2; BYTE* lpReserved2;
    HANDLE hStdInput; HANDLE hStdOutput; HANDLE hStdError;
} STARTUPINFOW;
typedef struct _PROCESS_INFORMATION { HANDLE hProcess; HANDLE hThread; DWORD dwProcessId; DWORD dwThreadId; } PROCESS_INFORMATION;
#pragma pack(pop)

__declspec(dllimport) DWORD WINAPI GetModuleFileNameW(HMODULE, LPWSTR, DWORD);
__declspec(dllimport) DWORD WINAPI GetWindowsDirectoryW(LPWSTR, DWORD);
__declspec(dllimport) DWORD WINAPI GetFileAttributesW(LPCWSTR);
__declspec(dllimport) BOOL WINAPI CreateProcessW(LPCWSTR, LPWSTR, PVOID, PVOID, BOOL, DWORD, PVOID, LPCWSTR, STARTUPINFOW*, PROCESS_INFORMATION*);
__declspec(dllimport) DWORD WINAPI WaitForSingleObject(HANDLE, DWORD);
__declspec(dllimport) BOOL WINAPI GetExitCodeProcess(HANDLE, DWORD*);
__declspec(dllimport) BOOL WINAPI CloseHandle(HANDLE);
__declspec(dllimport) void WINAPI ExitProcess(unsigned int);
__declspec(dllimport) int WINAPI MessageBoxW(HWND, LPCWSTR, LPCWSTR, unsigned int);

static WCHAR g_root[4096], g_target[4600], g_ready[4600], g_win[1024], g_cmdexe[1400], g_ps[1800], g_script[4600], g_log[4600], g_cmdline[14000], g_msg[9000];
static STARTUPINFOW g_si; static PROCESS_INFORMATION g_pi;
static unsigned int wlen(const WCHAR* s){unsigned int n=0;while(s&&s[n])++n;return n;}
static void zero_bytes(void* p,unsigned int n){BYTE* b=(BYTE*)p;while(n--)*b++=0;}
static int append_w(WCHAR* d,unsigned int c,unsigned int* p,const WCHAR* s){while(*s){if(*p+1>=c)return 0;d[(*p)++]=*s++;}d[*p]=0;return 1;}
static int dirname_inplace(WCHAR* p){unsigned int n=wlen(p);while(n>0){if(p[n-1]==L'\\'||p[n-1]==L'/'){p[n-1]=0;return 1;}--n;}return 0;}
static int make_path(WCHAR* o,unsigned int c,const WCHAR* r,const WCHAR* rel){unsigned int p=0;o[0]=0;return append_w(o,c,&p,r)&&append_w(o,c,&p,L"\\")&&append_w(o,c,&p,rel);}
static int file_exists(const WCHAR* p){DWORD a=GetFileAttributesW(p);return a!=INVALID_FILE_ATTRIBUTES&&!(a&FILE_ATTRIBUTE_DIRECTORY);}
static int launch_app(const WCHAR* exe){unsigned int p=0;g_cmdline[0]=0;if(!append_w(g_cmdline,14000,&p,L"\"")||!append_w(g_cmdline,14000,&p,exe)||!append_w(g_cmdline,14000,&p,L"\""))return 0;zero_bytes(&g_si,sizeof(g_si));zero_bytes(&g_pi,sizeof(g_pi));g_si.cb=sizeof(g_si);if(!CreateProcessW(exe,g_cmdline,NULL,NULL,0,0,NULL,g_root,&g_si,&g_pi))return 0;if(g_pi.hThread)CloseHandle(g_pi.hThread);if(g_pi.hProcess)CloseHandle(g_pi.hProcess);return 1;}
static int run_setup_hidden(void){
    DWORD wn=GetWindowsDirectoryW(g_win,1023); if(!wn||wn>=1023)return 0;
    unsigned int p=0;g_cmdexe[0]=0;if(!append_w(g_cmdexe,1400,&p,g_win)||!append_w(g_cmdexe,1400,&p,L"\\System32\\cmd.exe"))return 0;
    p=0;g_ps[0]=0;if(!append_w(g_ps,1800,&p,g_win)||!append_w(g_ps,1800,&p,L"\\System32\\WindowsPowerShell\\v1.0\\powershell.exe"))return 0;
    if(!make_path(g_script,4600,g_root,L"Build-Once.ps1")||!make_path(g_log,4600,g_root,L"MobileConnector-Setup.log"))return 0;
    p=0;g_cmdline[0]=0;
    if(!append_w(g_cmdline,14000,&p,L"\"")||!append_w(g_cmdline,14000,&p,g_cmdexe)||!append_w(g_cmdline,14000,&p,L"\" /d /s /c \"\"")||!append_w(g_cmdline,14000,&p,g_ps)||!append_w(g_cmdline,14000,&p,L"\" -NoProfile -ExecutionPolicy Bypass -File \"")||!append_w(g_cmdline,14000,&p,g_script)||!append_w(g_cmdline,14000,&p,L"\" > \"")||!append_w(g_cmdline,14000,&p,g_log)||!append_w(g_cmdline,14000,&p,L"\" 2>&1\""))return 0;
    zero_bytes(&g_si,sizeof(g_si));zero_bytes(&g_pi,sizeof(g_pi));g_si.cb=sizeof(g_si);
    if(!CreateProcessW(g_cmdexe,g_cmdline,NULL,NULL,0,CREATE_NO_WINDOW,NULL,g_root,&g_si,&g_pi))return 0;
    if(g_pi.hThread)CloseHandle(g_pi.hThread);WaitForSingleObject(g_pi.hProcess,INFINITE);DWORD code=STILL_ACTIVE;GetExitCodeProcess(g_pi.hProcess,&code);CloseHandle(g_pi.hProcess);return code==0;
}
static void fail(void){unsigned int p=0;g_msg[0]=0;append_w(g_msg,9000,&p,L"آماده‌سازی خودکار انجام نشد.\\n\\nفقط این فایل را برای تشخیص خطا بررسی کن:\\n");append_w(g_msg,9000,&p,g_log);MessageBoxW(NULL,g_msg,L"MobileConnector",MB_OK|MB_ICONERROR);}
void entry(void){
    DWORD n=GetModuleFileNameW(NULL,g_root,4095);if(!n||n>=4095||!dirname_inplace(g_root)){ExitProcess(2);} 
    if(!make_path(g_target,4600,g_root,L"App\\MobileConnector.exe")||!make_path(g_ready,4600,g_root,L"App\\.ready-4.8.3")){ExitProcess(2);} 
    if(file_exists(g_target)&&file_exists(g_ready)){if(launch_app(g_target))ExitProcess(0);MessageBoxW(NULL,L"MobileConnector.exe پیدا شد ولی اجرا نشد.",L"MobileConnector",MB_OK|MB_ICONERROR);ExitProcess(3);} 
    if(!run_setup_hidden()){fail();ExitProcess(4);} 
    if(file_exists(g_target)&&file_exists(g_ready)&&launch_app(g_target))ExitProcess(0);
    fail();ExitProcess(5);
}
