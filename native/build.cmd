@echo off
setlocal
cd /d "%~dp0.."
set "TMP=%CD%\.work"
set "TEMP=%TMP%"
if not defined WEBRTC_ROOT set "WEBRTC_ROOT=%TMP%\webrtc"
set "I=%WEBRTC_ROOT%\include"
if not exist "%WEBRTC_ROOT%\lib\webrtc.lib" exit /b 2
if not exist .work mkdir .work
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
set "TARGET=/LD native\rtc.cpp /Fo.work\rtc.obj /Fe.work\Transport.dll"
if /i "%~1"=="check" set "TARGET=tests\Layers.cpp /Fo.work\layers.obj /Fe.work\layers.exe"
if /i "%~1"=="loop" set "TARGET=/DSCREENSHARE_LOOP /LD native\rtc.cpp /Fo.work\loop.obj /Fe.work\LoopTransport.dll"
cl /nologo /std:c++20 /permissive- /utf-8 /EHsc /O2 /bigobj /MT /W3 /wd4191 /DWINDOWS /DWIN32 /D_WIN32_WINNT=0x0A00 /DWEBRTC_WIN /DWEBRTC_USE_H264 /DWEBRTC_ENABLE_PROTOBUF=0 /DNDEBUG /D_CRT_SECURE_NO_WARNINGS /DNOMINMAX /DWIN32_LEAN_AND_MEAN /I".work\ffmpeg-7.1.1" /I"%I%" /I"%I%\third_party\abseil-cpp" /I"%I%\third_party\libyuv\include" %TARGET% /link /INCREMENTAL:NO /OPT:REF /OPT:ICF "%WEBRTC_ROOT%\lib\webrtc.lib" d3d11.lib dxgi.lib ws2_32.lib iphlpapi.lib secur32.lib crypt32.lib winmm.lib wmcodecdspuuid.lib advapi32.lib user32.lib shell32.lib ole32.lib oleaut32.lib uuid.lib bcrypt.lib dbghelp.lib gdi32.lib strmiids.lib msdmo.lib dmoguids.lib winhttp.lib shlwapi.lib runtimeobject.lib dwmapi.lib wininet.lib ntdll.lib
exit /b %errorlevel%
