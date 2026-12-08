@echo off
rem Build tiglass.dll (TiMe glass host + liquid-glass-windows renderer, static) into the TiMe folder
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -property installationPath`) do set "VSROOT=%%i"
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cd /d "%~dp0"
set LG=..\vendor\liquid-glass-windows
if not exist obj mkdir obj
cl /nologo /std:c++17 /O2 /EHsc /utf-8 /MT /W3 /DUNICODE /D_UNICODE /DLG_STATIC /I%LG%\lib\include /c tiglass.cpp %LG%\lib\src\liquidglass.cpp %LG%\lib\src\liquidglass_c.cpp /Fo:obj\ || exit /b 1
link /nologo /DLL /OUT:..\tiglass.dll obj\tiglass.obj obj\liquidglass.obj obj\liquidglass_c.obj d3d11.lib dxgi.lib d3dcompiler.lib dcomp.lib user32.lib || exit /b 1
echo OK
