cmake_minimum_required(VERSION 3.25)
project(GdlAudioStudio LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

option(GDL_BUILD_TESTS "Unit-Tests bauen" ON)
option(GDL_WARNINGS_AS_ERRORS "Warnungen als Fehler behandeln" ON)

if(MSVC)
  add_compile_options("$<$<COMPILE_LANGUAGE:CXX>:/W4;/permissive-;/utf-8;/Zc:__cplusplus;/wd4324>")  # C4324: gewollte Cache-Line-Ausrichtung
  add_compile_definitions(_CRT_SECURE_NO_WARNINGS)
  if(GDL_WARNINGS_AS_ERRORS)
    add_compile_options("$<$<COMPILE_LANGUAGE:CXX>:/WX>")
  endif()
else()
  add_compile_options("$<$<COMPILE_LANGUAGE:CXX>:-Wall;-Wextra;-Wpedantic;-Wconversion;-Wshadow>")
  if(GDL_WARNINGS_AS_ERRORS)
    add_compile_options("$<$<COMPILE_LANGUAGE:CXX>:-Werror>")
  endif()
endif()

# MSVC-Laufzeit statisch: Host, CLI und Einrichtung laufen ohne VC++-Redistributable (Installer, VM).
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

add_subdirectory(src/engine)
add_subdirectory(src/vst)
add_subdirectory(src/ipc)
if(WIN32)
  add_subdirectory(src/host)
  add_subdirectory(src/installer/devsetup)
  # GAS-OBS-Plugin (C, nur Windows): Ausgänge ohne Treiber in OBS
  enable_language(C)
  add_subdirectory(src/obs)
endif()

if(GDL_BUILD_TESTS)
  enable_testing()
  add_subdirectory(tests/engine)
  add_subdirectory(tests/ipc)
  if(WIN32)
    add_subdirectory(tests/obs)
  endif()
endif()
