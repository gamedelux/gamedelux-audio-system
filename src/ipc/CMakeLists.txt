# IPC-Kern: JSON und Befehlsverarbeitung (plattformneutral, ohne Transport).
add_library(gdl_ipc STATIC
  src/json.cpp
  src/command_handler.cpp
  src/recorder.cpp
  src/flac_writer.cpp
  src/media_encode.cpp
    src/sound_player.cpp
)
find_package(Threads REQUIRED)
target_include_directories(gdl_ipc PUBLIC include)
target_link_libraries(gdl_ipc PUBLIC gdl_engine_core gdl_vst Threads::Threads)
if(WIN32)
  # MP3/AAC-Umwandlung der Aufnahmen über Media Foundation
  target_link_libraries(gdl_ipc PRIVATE mfplat mfreadwrite mfuuid ole32)
endif()
