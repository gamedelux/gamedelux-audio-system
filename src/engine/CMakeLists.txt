add_library(gdl_engine_core STATIC
  src/core/uuid.cpp
  src/core/graph.cpp
  src/core/engine.cpp
  src/core/wav_writer.cpp
  src/core/test_signal.cpp
)
target_include_directories(gdl_engine_core PUBLIC include)
target_compile_features(gdl_engine_core PUBLIC cxx_std_20)

# Windows-Backend (WASAPI/MMDevice). Wird nur für Windows-Ziele gebaut,
# auch beim Cross-Compile mit MinGW-w64 als Compile-Nachweis.
if(WIN32)
  add_library(gdl_engine_wasapi STATIC
    src/win/com_util.cpp
    src/win/device_enumerator.cpp
    src/win/wasapi_stream.cpp
    src/win/audio_session.cpp
    src/win/app_routing.cpp
    src/win/host_pipe.cpp
  )
  target_include_directories(gdl_engine_wasapi PUBLIC include PRIVATE src/win)
  target_link_libraries(gdl_engine_wasapi PUBLIC gdl_engine_core ole32 avrt ksuser uuid shlwapi advapi32 mmdevapi version)
  target_compile_definitions(gdl_engine_wasapi PUBLIC UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX _WIN32_WINNT=0x0A00)

  add_executable(gdl-engine-cli tools/gdl_engine_cli.cpp)
  target_link_libraries(gdl-engine-cli PRIVATE gdl_engine_wasapi)
  if(MINGW)
    target_link_options(gdl-engine-cli PRIVATE -static -municode)
  endif()
endif()
