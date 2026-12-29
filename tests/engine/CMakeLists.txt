add_executable(gdl_engine_tests
  test_main.cpp
  test_basics.cpp
  test_graph.cpp
  test_mixing.cpp
)
target_link_libraries(gdl_engine_tests PRIVATE gdl_engine_core)
if(MINGW)
  target_link_options(gdl_engine_tests PRIVATE -static)
endif()
add_test(NAME engine_unit COMMAND gdl_engine_tests)

# Lastmessung (kein CTest-Test): build/<preset>/tests/engine/gdl_engine_bench [Frames]
add_executable(gdl_engine_bench bench_engine.cpp)
target_link_libraries(gdl_engine_bench PRIVATE gdl_engine_core)
