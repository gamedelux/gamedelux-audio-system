# GAS-OBS-Plugin: gas-obs.dll, wird nach C:\ProgramData\obs-studio\plugins\gas-obs\ installiert.
# Nutzt nur die Header von libobs (third_party/libobs); die Funktionen holt es zur Laufzeit aus obs.dll.
add_library(gas-obs MODULE gas-obs.c)
set_target_properties(gas-obs PROPERTIES PREFIX "" OUTPUT_NAME "gas-obs" C_STANDARD 11)
target_include_directories(gas-obs PRIVATE include ${CMAKE_SOURCE_DIR}/third_party/libobs)
target_compile_definitions(gas-obs PRIVATE UNICODE _UNICODE NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS)
if(MSVC)
  # libobs-Header: eigene Warnungen nicht als Fehler werten
  target_compile_options(gas-obs PRIVATE /W3 /utf-8 /wd4005)
else()
  target_compile_options(gas-obs PRIVATE -Wall -Wno-unused-function)
  target_link_options(gas-obs PRIVATE -static-libgcc)
endif()
