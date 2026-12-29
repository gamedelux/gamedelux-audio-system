# Host-Prozess (nur Windows): Engine + Geräte + Named-Pipe-Server für die Oberfläche.
add_executable(gdl-host host_main.cpp pipe_server.cpp)
target_link_libraries(gdl-host PRIVATE gdl_ipc gdl_engine_wasapi advapi32)
target_include_directories(gdl-host PRIVATE ${CMAKE_SOURCE_DIR}/src/obs/include)
if(MINGW)
  target_link_options(gdl-host PRIVATE -static -municode)
endif()
