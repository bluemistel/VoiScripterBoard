@echo off
rem Build vsb_mypaint.dll and install it into src\VoiScripterBoard.Paint\runtimes\win-x64\native.
rem Requires Visual Studio 2022 Build Tools (C++ and CMake). The first run downloads libmypaint and json-c sources.
rem Set VSB_WINSDK to choose a complete Windows SDK (default 10.0.26100.0). Set VSB_CMAKE_ARGS=--fresh to reconfigure.
setlocal
set HERE=%~dp0
set CMAKE=cmake
where cmake >nul 2>nul || set "CMAKE=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
if not defined VSB_WINSDK set VSB_WINSDK=10.0.26100.0
"%CMAKE%" -S "%HERE%." -B "%HERE%build" -G "Visual Studio 17 2022" -A "x64,version=%VSB_WINSDK%" %VSB_CMAKE_ARGS% || exit /b 1
"%CMAKE%" --build "%HERE%build" --config Release || exit /b 1
"%CMAKE%" --install "%HERE%build" --config Release --prefix "%HERE%..\..\src\VoiScripterBoard.Paint\runtimes\win-x64\native" || exit /b 1
echo done.
