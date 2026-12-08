@echo off
rem Build only liquidglass.dll (no demo) into the TiMe folder
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -property installationPath`) do set "VSROOT=%%i"
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cd /d "%~dp0liquid-glass-windows"
if not exist build\obj\dll mkdir build\obj\dll
cl /nologo /std:c++17 /O2 /EHsc /utf-8 /MT /DUNICODE /D_UNICODE /Ilib\include /W4 /c /DLG_BUILD_DLL lib\src\liquidglass.cpp lib\src\liquidglass_c.cpp /Fo:build\obj\dll\ || exit /b 1
link /nologo /DLL /OUT:..\..\liquidglass.dll /IMPLIB:build\liquidglass.lib build\obj\dll\liquidglass.obj build\obj\dll\liquidglass_c.obj d3d11.lib dxgi.lib d3dcompiler.lib user32.lib || exit /b 1
echo OK
