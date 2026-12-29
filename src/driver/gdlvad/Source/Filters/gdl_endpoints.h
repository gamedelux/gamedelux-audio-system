// Automatisch erzeugt von tools/gen_gdlvad.py – nicht von Hand bearbeiten.
// GDL-Endpunkte: je Gerät ein eigener Topologie-Pin mit Namens-GUID; Windows liest den
// Gerätenamen (z. B. "GDL Game") aus HKLM\...\MediaCategories\{GUID}\Name (siehe INF).
#ifndef _GDLVAD_ENDPOINTS_H_
#define _GDLVAD_ENDPOINTS_H_

// GAS SYSTEM IN – {ae1808ed-5989-530c-82ef-26b581b75689}
DEFINE_GUID(GDL_NAME_GasSystemIn, 0xae1808ed, 0x5989, 0x530c, 0x82, 0xef, 0x26, 0xb5, 0x81, 0xb7, 0x56, 0x89);
static PCPIN_DESCRIPTOR GdlTopoPins_GasSystemIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasSystemIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasSystemIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasSystemIn), GdlTopoPins_GasSystemIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasSystemIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasSystemIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasSystemIn,
  0, NULL,
  L"WaveGdlGasSystemIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS VOICE IN – {b97e7ae6-b27e-50a7-9ba5-3c1cbb008ee7}
DEFINE_GUID(GDL_NAME_GasVoiceIn, 0xb97e7ae6, 0xb27e, 0x50a7, 0x9b, 0xa5, 0x3c, 0x1c, 0xbb, 0x00, 0x8e, 0xe7);
static PCPIN_DESCRIPTOR GdlTopoPins_GasVoiceIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasVoiceIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasVoiceIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasVoiceIn), GdlTopoPins_GasVoiceIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasVoiceIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasVoiceIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasVoiceIn,
  0, NULL,
  L"WaveGdlGasVoiceIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS GAME IN – {d2c863ec-5daa-5492-a94e-3f9d555b1a3c}
DEFINE_GUID(GDL_NAME_GasGameIn, 0xd2c863ec, 0x5daa, 0x5492, 0xa9, 0x4e, 0x3f, 0x9d, 0x55, 0x5b, 0x1a, 0x3c);
static PCPIN_DESCRIPTOR GdlTopoPins_GasGameIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasGameIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasGameIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasGameIn), GdlTopoPins_GasGameIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasGameIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasGameIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasGameIn,
  0, NULL,
  L"WaveGdlGasGameIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS MEDIA IN – {f645ce8b-eab6-585e-aef8-522ee5e4bfe0}
DEFINE_GUID(GDL_NAME_GasMediaIn, 0xf645ce8b, 0xeab6, 0x585e, 0xae, 0xf8, 0x52, 0x2e, 0xe5, 0xe4, 0xbf, 0xe0);
static PCPIN_DESCRIPTOR GdlTopoPins_GasMediaIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasMediaIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasMediaIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasMediaIn), GdlTopoPins_GasMediaIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasMediaIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasMediaIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasMediaIn,
  0, NULL,
  L"WaveGdlGasMediaIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS STREAM IN – {74ab43b8-e960-5bc8-958e-7e5f21aaa1e9}
DEFINE_GUID(GDL_NAME_GasStreamIn, 0x74ab43b8, 0xe960, 0x5bc8, 0x95, 0x8e, 0x7e, 0x5f, 0x21, 0xaa, 0xa1, 0xe9);
static PCPIN_DESCRIPTOR GdlTopoPins_GasStreamIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasStreamIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasStreamIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasStreamIn), GdlTopoPins_GasStreamIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasStreamIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasStreamIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasStreamIn,
  0, NULL,
  L"WaveGdlGasStreamIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS BROWSER IN – {b7b2684d-8a6e-54e5-b26a-a50542c86921}
DEFINE_GUID(GDL_NAME_GasBrowserIn, 0xb7b2684d, 0x8a6e, 0x54e5, 0xb2, 0x6a, 0xa5, 0x05, 0x42, 0xc8, 0x69, 0x21);
static PCPIN_DESCRIPTOR GdlTopoPins_GasBrowserIn[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasBrowserIn, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasBrowserIn =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasBrowserIn), GdlTopoPins_GasBrowserIn,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasBrowserIn =
{
  eSpeakerDevice,
  L"TopologyGdlGasBrowserIn", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasBrowserIn,
  0, NULL,
  L"WaveGdlGasBrowserIn", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 1 IN – {b4710a83-bdd3-5be1-8818-a3f9e76fcc01}
DEFINE_GUID(GDL_NAME_GasAux1In, 0xb4710a83, 0xbdd3, 0x5be1, 0x88, 0x18, 0xa3, 0xf9, 0xe7, 0x6f, 0xcc, 0x01);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux1In[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux1In, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux1In =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux1In), GdlTopoPins_GasAux1In,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux1In =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux1In", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux1In,
  0, NULL,
  L"WaveGdlGasAux1In", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 2 IN – {5612f1fc-2a6b-5452-b2c4-fa2cbf90dd49}
DEFINE_GUID(GDL_NAME_GasAux2In, 0x5612f1fc, 0x2a6b, 0x5452, 0xb2, 0xc4, 0xfa, 0x2c, 0xbf, 0x90, 0xdd, 0x49);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux2In[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux2In, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux2In =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux2In), GdlTopoPins_GasAux2In,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux2In =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux2In", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux2In,
  0, NULL,
  L"WaveGdlGasAux2In", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 3 IN – {0b5a113d-4c75-54f3-8539-f2f5a8b57a94}
DEFINE_GUID(GDL_NAME_GasAux3In, 0x0b5a113d, 0x4c75, 0x54f3, 0x85, 0x39, 0xf2, 0xf5, 0xa8, 0xb5, 0x7a, 0x94);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux3In[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux3In, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux3In =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux3In), GdlTopoPins_GasAux3In,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux3In =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux3In", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux3In,
  0, NULL,
  L"WaveGdlGasAux3In", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 4 IN – {dc35266c-5d95-5ac1-b70a-a3b9a5c2bbbf}
DEFINE_GUID(GDL_NAME_GasAux4In, 0xdc35266c, 0x5d95, 0x5ac1, 0xb7, 0x0a, 0xa3, 0xb9, 0xa5, 0xc2, 0xbb, 0xbf);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux4In[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux4In, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux4In =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux4In), GdlTopoPins_GasAux4In,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux4In =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux4In", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux4In,
  0, NULL,
  L"WaveGdlGasAux4In", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 5 IN – {36d1591f-537c-5a91-ae01-e6191aa22a26}
DEFINE_GUID(GDL_NAME_GasAux5In, 0x36d1591f, 0x537c, 0x5a91, 0xae, 0x01, 0xe6, 0x19, 0x1a, 0xa2, 0x2a, 0x26);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux5In[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux5In, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux5In =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux5In), GdlTopoPins_GasAux5In,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux5In =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux5In", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux5In,
  0, NULL,
  L"WaveGdlGasAux5In", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN STREAM – {82385101-06c9-5c97-8bd3-155a0dd0ee14}
DEFINE_GUID(GDL_NAME_GasStreamFeed, 0x82385101, 0x06c9, 0x5c97, 0x8b, 0xd3, 0x15, 0x5a, 0x0d, 0xd0, 0xee, 0x14);
static PCPIN_DESCRIPTOR GdlTopoPins_GasStreamFeed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasStreamFeed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasStreamFeed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasStreamFeed), GdlTopoPins_GasStreamFeed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasStreamFeed =
{
  eSpeakerDevice,
  L"TopologyGdlGasStreamFeed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasStreamFeed,
  0, NULL,
  L"WaveGdlGasStreamFeed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN RECORDING – {1854d611-a144-5296-85f1-59c03c03408c}
DEFINE_GUID(GDL_NAME_GasRecordingFeed, 0x1854d611, 0xa144, 0x5296, 0x85, 0xf1, 0x59, 0xc0, 0x3c, 0x03, 0x40, 0x8c);
static PCPIN_DESCRIPTOR GdlTopoPins_GasRecordingFeed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasRecordingFeed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasRecordingFeed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasRecordingFeed), GdlTopoPins_GasRecordingFeed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasRecordingFeed =
{
  eSpeakerDevice,
  L"TopologyGdlGasRecordingFeed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasRecordingFeed,
  0, NULL,
  L"WaveGdlGasRecordingFeed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN CHAT MIC – {fa861471-a952-5ef9-8b64-d748866dc6f0}
DEFINE_GUID(GDL_NAME_GasChatMicFeed, 0xfa861471, 0xa952, 0x5ef9, 0x8b, 0x64, 0xd7, 0x48, 0x86, 0x6d, 0xc6, 0xf0);
static PCPIN_DESCRIPTOR GdlTopoPins_GasChatMicFeed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasChatMicFeed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasChatMicFeed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasChatMicFeed), GdlTopoPins_GasChatMicFeed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasChatMicFeed =
{
  eSpeakerDevice,
  L"TopologyGdlGasChatMicFeed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasChatMicFeed,
  0, NULL,
  L"WaveGdlGasChatMicFeed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN VOD – {0873ec86-cacf-57f9-92e7-90211e75fb0e}
DEFINE_GUID(GDL_NAME_GasVodFeed, 0x0873ec86, 0xcacf, 0x57f9, 0x92, 0xe7, 0x90, 0x21, 0x1e, 0x75, 0xfb, 0x0e);
static PCPIN_DESCRIPTOR GdlTopoPins_GasVodFeed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasVodFeed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasVodFeed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasVodFeed), GdlTopoPins_GasVodFeed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasVodFeed =
{
  eSpeakerDevice,
  L"TopologyGdlGasVodFeed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasVodFeed,
  0, NULL,
  L"WaveGdlGasVodFeed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN AUX 1 – {47449fd7-f38e-5644-812f-43b7e24937cb}
DEFINE_GUID(GDL_NAME_GasAux1Feed, 0x47449fd7, 0xf38e, 0x5644, 0x81, 0x2f, 0x43, 0xb7, 0xe2, 0x49, 0x37, 0xcb);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux1Feed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux1Feed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux1Feed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux1Feed), GdlTopoPins_GasAux1Feed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux1Feed =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux1Feed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux1Feed,
  0, NULL,
  L"WaveGdlGasAux1Feed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN AUX 2 – {73f4ea13-5775-5e79-bcf5-6c6ab30f4fa4}
DEFINE_GUID(GDL_NAME_GasAux2Feed, 0x73f4ea13, 0x5775, 0x5e79, 0xbc, 0xf5, 0x6c, 0x6a, 0xb3, 0x0f, 0x4f, 0xa4);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux2Feed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux2Feed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux2Feed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux2Feed), GdlTopoPins_GasAux2Feed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux2Feed =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux2Feed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux2Feed,
  0, NULL,
  L"WaveGdlGasAux2Feed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN AUX 3 – {0c066f83-c209-5c08-8776-6f8f1df57b6b}
DEFINE_GUID(GDL_NAME_GasAux3Feed, 0x0c066f83, 0xc209, 0x5c08, 0x87, 0x76, 0x6f, 0x8f, 0x1d, 0xf5, 0x7b, 0x6b);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux3Feed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux3Feed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux3Feed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux3Feed), GdlTopoPins_GasAux3Feed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux3Feed =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux3Feed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux3Feed,
  0, NULL,
  L"WaveGdlGasAux3Feed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN AUX 4 – {b65d0a34-a012-5064-857a-99fe28fa94c2}
DEFINE_GUID(GDL_NAME_GasAux4Feed, 0xb65d0a34, 0xa012, 0x5064, 0x85, 0x7a, 0x99, 0xfe, 0x28, 0xfa, 0x94, 0xc2);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux4Feed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux4Feed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux4Feed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux4Feed), GdlTopoPins_GasAux4Feed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux4Feed =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux4Feed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux4Feed,
  0, NULL,
  L"WaveGdlGasAux4Feed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS INTERN AUX 5 – {32848bcc-61c3-5217-b7c6-f7e2cff2c120}
DEFINE_GUID(GDL_NAME_GasAux5Feed, 0x32848bcc, 0x61c3, 0x5217, 0xb7, 0xc6, 0xf7, 0xe2, 0xcf, 0xf2, 0xc1, 0x20);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux5Feed[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),
      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_GasAux5Feed, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux5Feed =
{
  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux5Feed), GdlTopoPins_GasAux5Feed,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,
  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux5Feed =
{
  eSpeakerDevice,
  L"TopologyGdlGasAux5Feed", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_GasAux5Feed,
  0, NULL,
  L"WaveGdlGasAux5Feed", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,
  0, NULL,
  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),
  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS STREAM OUT – {b1dc0ea2-1f07-5f71-964d-a02fc04da733}
DEFINE_GUID(GDL_NAME_GasStreamOut, 0xb1dc0ea2, 0x1f07, 0x5f71, 0x96, 0x4d, 0xa0, 0x2f, 0xc0, 0x4d, 0xa7, 0x33);
static PCPIN_DESCRIPTOR GdlTopoPins_GasStreamOut[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasStreamOut, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasStreamOut =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasStreamOut), GdlTopoPins_GasStreamOut,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasStreamOut =
{
  eMicArrayDevice1,
  L"TopologyGdlGasStreamOut", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasStreamOut,
  0, NULL,
  L"WaveGdlGasStreamOut", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS RECORDING OUT – {7eaae0d5-7756-5130-88af-6ca87de49f22}
DEFINE_GUID(GDL_NAME_GasRecordingOut, 0x7eaae0d5, 0x7756, 0x5130, 0x88, 0xaf, 0x6c, 0xa8, 0x7d, 0xe4, 0x9f, 0x22);
static PCPIN_DESCRIPTOR GdlTopoPins_GasRecordingOut[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasRecordingOut, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasRecordingOut =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasRecordingOut), GdlTopoPins_GasRecordingOut,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasRecordingOut =
{
  eMicArrayDevice1,
  L"TopologyGdlGasRecordingOut", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasRecordingOut,
  0, NULL,
  L"WaveGdlGasRecordingOut", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS CHAT MIC OUT – {7b7e43c8-dfbe-5e8c-9bc8-b08c24d246f0}
DEFINE_GUID(GDL_NAME_GasChatMicOut, 0x7b7e43c8, 0xdfbe, 0x5e8c, 0x9b, 0xc8, 0xb0, 0x8c, 0x24, 0xd2, 0x46, 0xf0);
static PCPIN_DESCRIPTOR GdlTopoPins_GasChatMicOut[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasChatMicOut, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasChatMicOut =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasChatMicOut), GdlTopoPins_GasChatMicOut,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasChatMicOut =
{
  eMicArrayDevice1,
  L"TopologyGdlGasChatMicOut", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasChatMicOut,
  0, NULL,
  L"WaveGdlGasChatMicOut", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS VOD OUT – {b07a1ac7-20ca-5f81-8b22-698b3cd3bc29}
DEFINE_GUID(GDL_NAME_GasVodOut, 0xb07a1ac7, 0x20ca, 0x5f81, 0x8b, 0x22, 0x69, 0x8b, 0x3c, 0xd3, 0xbc, 0x29);
static PCPIN_DESCRIPTOR GdlTopoPins_GasVodOut[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasVodOut, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasVodOut =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasVodOut), GdlTopoPins_GasVodOut,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasVodOut =
{
  eMicArrayDevice1,
  L"TopologyGdlGasVodOut", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasVodOut,
  0, NULL,
  L"WaveGdlGasVodOut", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 1 OUT – {8fefca47-f8c2-5da7-a0b1-1773ac27e763}
DEFINE_GUID(GDL_NAME_GasAux1Out, 0x8fefca47, 0xf8c2, 0x5da7, 0xa0, 0xb1, 0x17, 0x73, 0xac, 0x27, 0xe7, 0x63);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux1Out[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasAux1Out, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux1Out =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux1Out), GdlTopoPins_GasAux1Out,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux1Out =
{
  eMicArrayDevice1,
  L"TopologyGdlGasAux1Out", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasAux1Out,
  0, NULL,
  L"WaveGdlGasAux1Out", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 2 OUT – {5c692bc4-f560-5702-8226-de13ae888d2f}
DEFINE_GUID(GDL_NAME_GasAux2Out, 0x5c692bc4, 0xf560, 0x5702, 0x82, 0x26, 0xde, 0x13, 0xae, 0x88, 0x8d, 0x2f);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux2Out[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasAux2Out, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux2Out =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux2Out), GdlTopoPins_GasAux2Out,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux2Out =
{
  eMicArrayDevice1,
  L"TopologyGdlGasAux2Out", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasAux2Out,
  0, NULL,
  L"WaveGdlGasAux2Out", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 3 OUT – {857e7fe5-692c-5073-8552-f5b0cfc803ea}
DEFINE_GUID(GDL_NAME_GasAux3Out, 0x857e7fe5, 0x692c, 0x5073, 0x85, 0x52, 0xf5, 0xb0, 0xcf, 0xc8, 0x03, 0xea);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux3Out[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasAux3Out, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux3Out =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux3Out), GdlTopoPins_GasAux3Out,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux3Out =
{
  eMicArrayDevice1,
  L"TopologyGdlGasAux3Out", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasAux3Out,
  0, NULL,
  L"WaveGdlGasAux3Out", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 4 OUT – {16dd58ec-78a2-5be1-8dd1-c9275b5a8362}
DEFINE_GUID(GDL_NAME_GasAux4Out, 0x16dd58ec, 0x78a2, 0x5be1, 0x8d, 0xd1, 0xc9, 0x27, 0x5b, 0x5a, 0x83, 0x62);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux4Out[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasAux4Out, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux4Out =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux4Out), GdlTopoPins_GasAux4Out,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux4Out =
{
  eMicArrayDevice1,
  L"TopologyGdlGasAux4Out", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasAux4Out,
  0, NULL,
  L"WaveGdlGasAux4Out", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

// GAS AUX 5 OUT – {ddc2b494-4267-564d-a7e8-8e7e4b23555c}
DEFINE_GUID(GDL_NAME_GasAux5Out, 0xddc2b494, 0x4267, 0x564d, 0xa7, 0xe8, 0x8e, 0x7e, 0x4b, 0x23, 0x55, 0x5c);
static PCPIN_DESCRIPTOR GdlTopoPins_GasAux5Out[] =
{
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,
      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_GasAux5Out, 0 } },
  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),
      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,
      &KSCATEGORY_AUDIO, NULL, 0 } }
};
static PCFILTER_DESCRIPTOR GdlTopoFilter_GasAux5Out =
{
  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),
  SIZEOF_ARRAY(GdlTopoPins_GasAux5Out), GdlTopoPins_GasAux5Out,
  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,
  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL
};
static ENDPOINT_MINIPAIR GdlMiniports_GasAux5Out =
{
  eMicArrayDevice1,
  L"TopologyGdlGasAux5Out", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_GasAux5Out,
  0, NULL,
  L"WaveGdlGasAux5Out", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,
  0, NULL,
  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),
  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),
  ENDPOINT_NO_FLAGS,
};

static PENDPOINT_MINIPAIR g_RenderEndpoints[] =
{
    &GdlMiniports_GasSystemIn,
    &GdlMiniports_GasVoiceIn,
    &GdlMiniports_GasGameIn,
    &GdlMiniports_GasMediaIn,
    &GdlMiniports_GasStreamIn,
    &GdlMiniports_GasBrowserIn,
    &GdlMiniports_GasAux1In,
    &GdlMiniports_GasAux2In,
    &GdlMiniports_GasAux3In,
    &GdlMiniports_GasAux4In,
    &GdlMiniports_GasAux5In,
    &GdlMiniports_GasStreamFeed,
    &GdlMiniports_GasRecordingFeed,
    &GdlMiniports_GasChatMicFeed,
    &GdlMiniports_GasVodFeed,
    &GdlMiniports_GasAux1Feed,
    &GdlMiniports_GasAux2Feed,
    &GdlMiniports_GasAux3Feed,
    &GdlMiniports_GasAux4Feed,
    &GdlMiniports_GasAux5Feed,
};
#define g_cRenderEndpoints  (SIZEOF_ARRAY(g_RenderEndpoints))

static PENDPOINT_MINIPAIR g_CaptureEndpoints[] =
{
    &GdlMiniports_GasStreamOut,
    &GdlMiniports_GasRecordingOut,
    &GdlMiniports_GasChatMicOut,
    &GdlMiniports_GasVodOut,
    &GdlMiniports_GasAux1Out,
    &GdlMiniports_GasAux2Out,
    &GdlMiniports_GasAux3Out,
    &GdlMiniports_GasAux4Out,
    &GdlMiniports_GasAux5Out,
};
#define g_cCaptureEndpoints (SIZEOF_ARRAY(g_CaptureEndpoints))

#define g_MaxMiniports  ((g_cRenderEndpoints + g_cCaptureEndpoints) * 2)

#endif // _GDLVAD_ENDPOINTS_H_
