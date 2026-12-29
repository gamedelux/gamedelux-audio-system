# Einrichtung des GDL-Treibergeräts für den Installer (ersetzt devcon).
add_executable(gdl-devsetup gdl_devsetup.cpp)
target_link_libraries(gdl-devsetup PRIVATE setupapi newdev cfgmgr32)
if(MSVC)
  # Eine Datei ohne Laufzeit-DLLs: läuft im Installer auch ohne VC++-Redistributable.
  set_property(TARGET gdl-devsetup PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()
if(MINGW)
  target_link_options(gdl-devsetup PRIVATE -static -municode)
endif()
