@echo off
rem Builds FileTint.dll, the Explorer helper, next to this file.
rem Needs Visual Studio 2022 or its Build Tools with the C++ x64 tools.
setlocal
cd /d "%~dp0"
rem the menu's words, from ..\strings\*.json, into menu-strings.h (Windows PowerShell)
powershell -NoProfile -ExecutionPolicy Bypass -File strings.ps1 -Strings "%~dp0..\strings" || exit /b 1
set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%vswhere%" (echo vswhere.exe not found: install Visual Studio 2022 or its Build Tools & exit /b 1)
for /f "usebackq delims=" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs (echo The C++ x64 tools of Visual Studio were not found & exit /b 1)
rem vcvars64.bat runs vswhere.exe by name, so put its folder on PATH
for %%i in ("%vswhere%") do set "PATH=%%~dpi;%PATH%"
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cl /nologo /LD /MT /EHsc /utf-8 /std:c++17 /DUNICODE /D_UNICODE command.cpp comctl32.lib shlwapi.lib user32.lib shell32.lib ole32.lib oleaut32.lib uuid.lib version.lib propsys.lib gdi32.lib /link /export:DllGetClassObject /export:DllCanUnloadNow /out:FileTint.dll
