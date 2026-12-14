# VoiScripterBoard 用 libmypaint ラッパー DLL（vsb_mypaint.dll）
#
# libmypaint と json-c はリリースのソースを取得して静的リンクする（glib・gettext は使わない）。
# ビルド: native/mypaint-shim/build.cmd を実行する（出力は src/VoiScripterBoard.Paint/runtimes/win-x64/native へコピー）。
cmake_minimum_required(VERSION 3.24)
project(vsb_mypaint C)

include(FetchContent)
set(FETCHCONTENT_QUIET OFF)

# --- json-c（静的ライブラリ） ---
set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
set(BUILD_STATIC_LIBS ON CACHE BOOL "" FORCE)
set(BUILD_TESTING OFF CACHE BOOL "" FORCE)
set(BUILD_APPS OFF CACHE BOOL "" FORCE)
set(DISABLE_WERROR ON CACHE BOOL "" FORCE)
set(DISABLE_EXTRA_LIBS ON CACHE BOOL "" FORCE)
FetchContent_Declare(jsonc
  URL https://github.com/json-c/json-c/archive/refs/tags/json-c-0.18-20240915.tar.gz
  URL_HASH SHA256=3112c1f25d39eca661fe3fc663431e130cc6e2f900c081738317fba49d29e298
  DOWNLOAD_EXTRACT_TIMESTAMP TRUE
  EXCLUDE_FROM_ALL)
FetchContent_MakeAvailable(jsonc)

# --- libmypaint 1.6.1（ISC ライセンス） ---
FetchContent_Declare(libmypaint
  URL https://github.com/mypaint/libmypaint/releases/download/v1.6.1/libmypaint-1.6.1.tar.xz
  URL_HASH SHA256=741754f293f6b7668f941506da07cd7725629a793108bb31633fb6c3eae5315f
  DOWNLOAD_EXTRACT_TIMESTAMP TRUE)
FetchContent_GetProperties(libmypaint)
if(NOT libmypaint_POPULATED)
  FetchContent_Populate(libmypaint)
endif()

# 配布物の config.h は glib・gettext 前提なので、この DLL 用の設定で上書きする
# （ソースは #include "config.h" で同じフォルダを先に探すため、インクルードパスでは差し替えられない）。
file(COPY_FILE ${CMAKE_CURRENT_SOURCE_DIR}/config/config.h ${libmypaint_SOURCE_DIR}/config.h ONLY_IF_DIFFERENT)

set(MYPAINT_SOURCES
  brushmodes.c fifo.c helpers.c mypaint-mapping.c mypaint.c mypaint-brush.c
  mypaint-brush-settings.c mypaint-fixed-tiled-surface.c mypaint-matrix.c mypaint-symmetry.c
  mypaint-rectangle.c mypaint-surface.c mypaint-tiled-surface.c operationqueue.c rng-double.c tilemap.c)
list(TRANSFORM MYPAINT_SOURCES PREPEND ${libmypaint_SOURCE_DIR}/)

add_library(mypaint_static STATIC ${MYPAINT_SOURCES})
target_include_directories(mypaint_static PUBLIC ${libmypaint_SOURCE_DIR})
target_link_libraries(mypaint_static PUBLIC json-c)
if(MSVC)
  target_compile_definitions(mypaint_static PRIVATE _CRT_SECURE_NO_WARNINGS _USE_MATH_DEFINES)
  target_compile_options(mypaint_static PRIVATE /wd4244 /wd4305 /wd4267 /wd4018 /wd4996)
endif()

# json-c の json.h をそのまま #include <json.h> で見つけられるようにする
target_include_directories(mypaint_static PRIVATE ${jsonc_SOURCE_DIR} ${jsonc_BINARY_DIR})

# --- ラッパー DLL ---
add_library(vsb_mypaint SHARED src/vsb_mypaint.c)
target_link_libraries(vsb_mypaint PRIVATE mypaint_static)
target_compile_definitions(vsb_mypaint PRIVATE VSB_MYPAINT_EXPORTS)
if(MSVC)
  # VC ランタイムを静的リンクし、DLL 単体で配れるようにする
  set_property(TARGET vsb_mypaint mypaint_static json-c PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

install(TARGETS vsb_mypaint RUNTIME DESTINATION .)
install(FILES ${libmypaint_SOURCE_DIR}/COPYING DESTINATION . RENAME libmypaint-COPYING.txt)
install(FILES ${jsonc_SOURCE_DIR}/COPYING DESTINATION . RENAME json-c-COPYING.txt)
