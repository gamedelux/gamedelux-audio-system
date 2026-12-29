# Test des GAS-OBS-Plugins unter Windows: Attrappe von obs.dll + echter Host-Schreiber.
# Läuft neben einem echten GAS-Host (eigener Ausgang "selftest"). Aufruf: obs-test.cmd im Projektordner.
add_library(fake_obs SHARED fake_obs.c)
set_target_properties(fake_obs PROPERTIES OUTPUT_NAME "obs" PREFIX "")
target_include_directories(fake_obs PRIVATE ${CMAKE_SOURCE_DIR}/third_party/libobs ${CMAKE_SOURCE_DIR}/src/obs/include)
target_compile_definitions(fake_obs PRIVATE UNICODE _UNICODE _CRT_SECURE_NO_WARNINGS)
if(MSVC)
  target_compile_options(fake_obs PRIVATE /W3 /utf-8)
endif()
add_executable(gas_obs_plugin_test plugin_test.cpp)
target_include_directories(gas_obs_plugin_test PRIVATE ${CMAKE_SOURCE_DIR}/third_party/libobs ${CMAKE_SOURCE_DIR}/src/obs/include ${CMAKE_SOURCE_DIR}/src/host)
target_compile_definitions(gas_obs_plugin_test PRIVATE UNICODE _UNICODE _USE_MATH_DEFINES)
# libobs-Header sind nicht warnungsfrei unter den strengen Projektoptionen
if(MSVC)
  target_compile_options(gas_obs_plugin_test PRIVATE /W0 /WX-)
else()
  target_compile_options(gas_obs_plugin_test PRIVATE -w -Wno-error)
  target_link_options(gas_obs_plugin_test PRIVATE -static)
endif()
add_dependencies(gas_obs_plugin_test fake_obs gas-obs)
# Plugin neben die Test-EXE legen
add_custom_command(TARGET gas_obs_plugin_test POST_BUILD
  COMMAND ${CMAKE_COMMAND} -E copy_if_different $<TARGET_FILE:gas-obs> $<TARGET_FILE_DIR:gas_obs_plugin_test>
  COMMAND ${CMAKE_COMMAND} -E copy_if_different $<TARGET_FILE:fake_obs> $<TARGET_FILE_DIR:gas_obs_plugin_test>)
