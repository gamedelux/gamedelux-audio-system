# VST3-Hosting: Steinberg VST 3 SDK (MIT, third_party/vst3sdk) und der eigene Plugin-Manager.
set(SDK ${CMAKE_SOURCE_DIR}/third_party/vst3sdk)
add_library(gdl_vst3sdk STATIC
  ${SDK}/pluginterfaces/base/conststringtable.cpp
  ${SDK}/pluginterfaces/base/coreiids.cpp
  ${SDK}/pluginterfaces/base/funknown.cpp
  ${SDK}/pluginterfaces/base/ustring.cpp
  ${SDK}/base/source/baseiids.cpp
  ${SDK}/base/source/fbuffer.cpp
  ${SDK}/base/source/fdebug.cpp
  ${SDK}/base/source/fdynlib.cpp
  ${SDK}/base/source/fobject.cpp
  ${SDK}/base/source/fstreamer.cpp
  ${SDK}/base/source/fstring.cpp
  ${SDK}/base/source/timer.cpp
  ${SDK}/base/source/updatehandler.cpp
  ${SDK}/base/thread/source/fcondition.cpp
  ${SDK}/base/thread/source/flock.cpp
  ${SDK}/public.sdk/source/common/commoniids.cpp
  ${SDK}/public.sdk/source/common/commonstringconvert.cpp
  ${SDK}/public.sdk/source/common/memorystream.cpp
  ${SDK}/public.sdk/source/common/readfile.cpp
  ${SDK}/public.sdk/source/vst/hosting/connectionproxy.cpp
  ${SDK}/public.sdk/source/vst/hosting/eventlist.cpp
  ${SDK}/public.sdk/source/vst/hosting/hostclasses.cpp
  ${SDK}/public.sdk/source/vst/hosting/module.cpp
  ${SDK}/public.sdk/source/vst/hosting/parameterchanges.cpp
  ${SDK}/public.sdk/source/vst/hosting/pluginterfacesupport.cpp
  ${SDK}/public.sdk/source/vst/hosting/processdata.cpp
  ${SDK}/public.sdk/source/vst/utility/stringconvert.cpp
  ${SDK}/public.sdk/source/vst/vstinitiids.cpp
)
if(WIN32)
  target_sources(gdl_vst3sdk PRIVATE ${SDK}/public.sdk/source/vst/hosting/module_win32.cpp)
  target_link_libraries(gdl_vst3sdk PUBLIC ole32 shell32 user32)
else()
  target_sources(gdl_vst3sdk PRIVATE ${SDK}/public.sdk/source/vst/hosting/module_linux.cpp)
  target_link_libraries(gdl_vst3sdk PUBLIC ${CMAKE_DL_LIBS})
endif()
target_include_directories(gdl_vst3sdk PUBLIC ${SDK})
target_compile_definitions(gdl_vst3sdk PUBLIC RELEASE=1)
# Fremdcode: eigene strenge Warnungen (und -Werror) gelten hier nicht
if(MSVC)
  set_target_properties(gdl_vst3sdk PROPERTIES COMPILE_OPTIONS "/W0;/utf-8;/permissive-;/Zc:__cplusplus")
else()
  set_target_properties(gdl_vst3sdk PROPERTIES COMPILE_OPTIONS "-w")
endif()

add_library(gdl_vst STATIC src/vst_host.cpp)
target_include_directories(gdl_vst PUBLIC include)
target_link_libraries(gdl_vst PUBLIC gdl_engine_core PRIVATE gdl_vst3sdk)
# windows.h darf keine min/max-Makros definieren (bricht std::min/std::max)
if(WIN32)
  target_compile_definitions(gdl_vst PRIVATE NOMINMAX)
endif()
# SDK-Header lösen eigene Warnungen aus (Konvertierungen, unbenutzte Parameter): nur für diese Datei abschwächen
if(MSVC)
  target_compile_options(gdl_vst PRIVATE /wd4100 /wd4244 /wd4267 /wd4458)
else()
  target_compile_options(gdl_vst PRIVATE -Wno-conversion -Wno-unused-parameter -Wno-shadow -Wno-pedantic -Wno-sign-conversion)
endif()
