#!/usr/bin/env python3
"""Erzeugt aus einer Geräteliste die Endpunkt-Tabellen (gdl_endpoints.h) und die INF-Vorlage
(gdlvad.inx) des GAS-Audiotreibers (GameDeLux Audio System). Einzige Quelle für Namen und Kennungen der virtuellen Geräte.

Aufruf:  python tools/gen_gdlvad.py
"""
import pathlib
import uuid

ROOT = pathlib.Path(__file__).resolve().parents[1]
DRV = ROOT / "src" / "driver" / "gdlvad" / "Source"
NS = uuid.UUID("6f1d3c52-6a8e-4f1b-9d0a-6764c4d1a001")  # fester Namensraum → stabile GUIDs

# Gerätenamen aus Sicht des Mischpults (Masterplan Kap. 13/14):
#   GAS [Name] IN  = Windows-Wiedergabegerät: ein Programm spielt hierauf ab, das Mischpult nimmt den Ton ab.
#   GAS [Name] OUT = Windows-Aufnahmegerät: das Mischpult liefert hier einen Bus aus (OBS, Discord …).
# Die Schlüssel (erste Spalte) bestimmen die Endpunkt-Kennung. Windows merkt sich Gerätenamen pro Kennung,
# daher bekommen umbenannte Geräte immer einen neuen Schlüssel (sonst bliebe der alte Name stehen).

# 11 virtuelle Standard-Eingänge (Kap. 14.2)
VIRTUAL_IN = [
    ("GasSystemIn", "GAS SYSTEM IN"),
    ("GasVoiceIn", "GAS VOICE IN"),
    ("GasGameIn", "GAS GAME IN"),
    ("GasMediaIn", "GAS MEDIA IN"),
    ("GasStreamIn", "GAS STREAM IN"),
    ("GasBrowserIn", "GAS BROWSER IN"),
    *[(f"GasAux{i}In", f"GAS AUX {i} IN") for i in range(1, 6)],
]
# 9 virtuelle Standard-Ausgänge (Kap. 14.3): Schlüssel, Windows-Name, Name der internen Einspeisung
VIRTUAL_OUT = [
    ("GasStreamOut", "GAS STREAM OUT", "GAS INTERN STREAM"),
    ("GasRecordingOut", "GAS RECORDING OUT", "GAS INTERN RECORDING"),
    ("GasChatMicOut", "GAS CHAT MIC OUT", "GAS INTERN CHAT MIC"),
    ("GasVodOut", "GAS VOD OUT", "GAS INTERN VOD"),
    *[(f"GasAux{i}Out", f"GAS AUX {i} OUT", f"GAS INTERN AUX {i}") for i in range(1, 6)],
]

# Wiedergabegeräte: 11 Eingänge + je Ausgang eine interne Einspeisung. Auf die Einspeisung spielt
# das Mischpult den Bus ab, der Treiber reicht ihn 1:1 an das Aufnahmegerät weiter (virtuelles Kabel).
# Einspeisungen sind nicht für Programme gedacht; GAS blendet "GAS INTERN …" überall aus.
RENDER = VIRTUAL_IN + [(key.replace("Out", "Feed"), feed) for key, _, feed in VIRTUAL_OUT]
CAPTURE = [(key, name) for key, name, _ in VIRTUAL_OUT]
CABLES = [(key.replace("Out", "Feed"), key) for key, _, _ in VIRTUAL_OUT]
DEVICE_DESC = "GameDeLux Audio System Virtual Audio"
PROVIDER = "GameDeLux"
HWID = r"ROOT\GdlVirtualAudio"


def guid(name: str) -> uuid.UUID:
    return uuid.uuid5(NS, name)


def guid_c(u: uuid.UUID) -> str:
    b = u.bytes
    d4 = ", ".join(f"0x{x:02x}" for x in b[8:])
    return f"0x{u.fields[0]:08x}, 0x{u.fields[1]:04x}, 0x{u.fields[2]:04x}, {d4}"


def header() -> str:
    out = [
        "// Automatisch erzeugt von tools/gen_gdlvad.py – nicht von Hand bearbeiten.",
        "// GDL-Endpunkte: je Gerät ein eigener Topologie-Pin mit Namens-GUID; Windows liest den",
        "// Gerätenamen (z. B. \"GDL Game\") aus HKLM\\...\\MediaCategories\\{GUID}\\Name (siehe INF).",
        "#ifndef _GDLVAD_ENDPOINTS_H_",
        "#define _GDLVAD_ENDPOINTS_H_",
        "",
    ]
    for key, name in RENDER:
        u = guid("render:" + key)
        out += [
            f"// {name} – {{{u}}}",
            f"DEFINE_GUID(GDL_NAME_{key}, {guid_c(u)});",
            f"static PCPIN_DESCRIPTOR GdlTopoPins_{key}[] =",
            "{",
            "  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),",
            "      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,",
            "      &KSCATEGORY_AUDIO, NULL, 0 } },",
            "  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(SpeakerTopoPinDataRangePointersBridge),",
            "      SpeakerTopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,",
            # Nicht KSNODETYPE_SPEAKER: dafür ignoriert Windows eigene Namen ("Lautsprecher" fest).
            f"      &KSNODETYPE_LINE_CONNECTOR, &GDL_NAME_{key}, 0 }} }}",
            "};",
            f"static PCFILTER_DESCRIPTOR GdlTopoFilter_{key} =",
            "{",
            "  0, &AutomationSpeakerTopoFilter, sizeof(PCPIN_DESCRIPTOR),",
            f"  SIZEOF_ARRAY(GdlTopoPins_{key}), GdlTopoPins_{key},",
            "  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(SpeakerTopologyNodes), SpeakerTopologyNodes,",
            "  SIZEOF_ARRAY(SpeakerTopoMiniportConnections), SpeakerTopoMiniportConnections, 0, NULL",
            "};",
            f"static ENDPOINT_MINIPAIR GdlMiniports_{key} =",
            "{",
            "  eSpeakerDevice,",
            f"  L\"TopologyGdl{key}\", NULL, CreateMiniportTopologySimpleAudioSample, &GdlTopoFilter_{key},",
            "  0, NULL,",
            f"  L\"WaveGdl{key}\", NULL, CreateMiniportWaveRTSimpleAudioSample, &SpeakerWaveMiniportFilterDescriptor,",
            "  0, NULL,",
            "  SPEAKER_DEVICE_MAX_CHANNELS, SpeakerPinDeviceFormatsAndModes, SIZEOF_ARRAY(SpeakerPinDeviceFormatsAndModes),",
            "  SpeakerTopologyPhysicalConnections, SIZEOF_ARRAY(SpeakerTopologyPhysicalConnections),",
            "  ENDPOINT_NO_FLAGS,",
            "};",
            "",
        ]
    for key, name in CAPTURE:
        u = guid("capture:" + key)
        out += [
            f"// {name} – {{{u}}}",
            f"DEFINE_GUID(GDL_NAME_{key}, {guid_c(u)});",
            f"static PCPIN_DESCRIPTOR GdlTopoPins_{key}[] =",
            "{",
            "  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),",
            "      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_IN, KSPIN_COMMUNICATION_NONE,",
            f"      &KSNODETYPE_MICROPHONE_ARRAY, &GDL_NAME_{key}, 0 }} }},",
            "  { 0, 0, 0, NULL, { 0, NULL, 0, NULL, SIZEOF_ARRAY(MicArray1TopoPinDataRangePointersBridge),",
            "      MicArray1TopoPinDataRangePointersBridge, KSPIN_DATAFLOW_OUT, KSPIN_COMMUNICATION_NONE,",
            "      &KSCATEGORY_AUDIO, NULL, 0 } }",
            "};",
            f"static PCFILTER_DESCRIPTOR GdlTopoFilter_{key} =",
            "{",
            "  0, &AutomationMicArray1TopoFilter, sizeof(PCPIN_DESCRIPTOR),",
            f"  SIZEOF_ARRAY(GdlTopoPins_{key}), GdlTopoPins_{key},",
            "  sizeof(PCNODE_DESCRIPTOR), SIZEOF_ARRAY(MicArray1TopologyNodes), MicArray1TopologyNodes,",
            "  SIZEOF_ARRAY(MicArray1TopoMiniportConnections), MicArray1TopoMiniportConnections, 0, NULL",
            "};",
            f"static ENDPOINT_MINIPAIR GdlMiniports_{key} =",
            "{",
            "  eMicArrayDevice1,",
            f"  L\"TopologyGdl{key}\", NULL, CreateMicArrayMiniportTopology, &GdlTopoFilter_{key},",
            "  0, NULL,",
            f"  L\"WaveGdl{key}\", NULL, CreateMiniportWaveRTSimpleAudioSample, &MicArrayWaveMiniportFilterDescriptor,",
            "  0, NULL,",
            "  MICARRAY_DEVICE_MAX_CHANNELS, MicArrayPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicArrayPinDeviceFormatsAndModes),",
            "  MicArray1TopologyPhysicalConnections, SIZEOF_ARRAY(MicArray1TopologyPhysicalConnections),",
            "  ENDPOINT_NO_FLAGS,",
            "};",
            "",
        ]
    out += ["static PENDPOINT_MINIPAIR g_RenderEndpoints[] =", "{"]
    out += [f"    &GdlMiniports_{k}," for k, _ in RENDER]
    out += ["};", "#define g_cRenderEndpoints  (SIZEOF_ARRAY(g_RenderEndpoints))", ""]
    out += ["static PENDPOINT_MINIPAIR g_CaptureEndpoints[] =", "{"]
    out += [f"    &GdlMiniports_{k}," for k, _ in CAPTURE]
    out += ["};", "#define g_cCaptureEndpoints (SIZEOF_ARRAY(g_CaptureEndpoints))", ""]
    out += ["#define g_MaxMiniports  ((g_cRenderEndpoints + g_cCaptureEndpoints) * 2)", "",
            "#endif // _GDLVAD_ENDPOINTS_H_", ""]
    return "\n".join(out)


def cables() -> str:
    out = [
        "// Automatisch erzeugt von tools/gen_gdlvad.py – nicht von Hand bearbeiten.",
        "// Virtuelle Kabel: Wave-Name der Einspeisung (Wiedergabe) und des zugehörigen Aufnahmegeräts.",
        "#ifndef _GDLVAD_CABLES_H_",
        "#define _GDLVAD_CABLES_H_",
        "",
        f"#define GDL_CABLE_COUNT {len(CABLES)}",
        "static const PCWSTR g_GdlCableFeeds[GDL_CABLE_COUNT] = { " + ", ".join(f'L"WaveGdl{f}"' for f, _ in CABLES) + " };",
        "static const PCWSTR g_GdlCableCaptures[GDL_CABLE_COUNT] = { " + ", ".join(f'L"WaveGdl{c}"' for _, c in CABLES) + " };",
        "",
        "#endif // _GDLVAD_CABLES_H_",
        "",
    ]
    return "\n".join(out)


def inx() -> str:
    L = []
    a = L.append
    a('[Version]')
    a('Signature   = "$Windows NT$"')
    a('Class       = MEDIA')
    a('Provider    = %ProviderName%')
    a('ClassGUID   = {4d36e96c-e325-11ce-bfc1-08002be10318}')
    a('DriverVer   = 12/15/2026, 1.0.0.1')
    a('CatalogFile = gdlvad.cat')
    a('PnpLockDown = 1')
    a('')
    a('[SourceDisksNames]')
    a('222="GDL Audio Studio Driver Disk","",222')
    a('')
    a('[SourceDisksFiles]')
    a('gdlvad.sys=222')
    a('')
    a('[SignatureAttributes]')
    a('gdlvad.sys=SignatureAttributes.DRM')
    a('')
    a('[SignatureAttributes.DRM]')
    a('DRMLevel=1300')
    a('')
    a('[SignatureAttributes.PETrust]')
    a('PETrust=true')
    a('')
    a('[Manufacturer]')
    a('%MfgName%=GDLVAD,NT$ARCH$.10.0...22000')
    a('')
    a('[GDLVAD.NT$ARCH$.10.0...22000]')
    a(f'%GDLVAD_SA.DeviceDesc%=GDLVAD_SA, {HWID}')
    a('')
    a('[DestinationDirs]')
    a('GDLVAD_SA.CopyList=13')
    a('')
    a('[GDLVAD_SA.CopyList]')
    a('gdlvad.sys')
    a('')
    a('[GDLVAD_SA.AddReg]')
    a('HKR,,AssociatedFilters,,"wdmaud,swmidi,redbook"')
    a('HKR,,Driver,,gdlvad.sys')
    a('; Virtuelles Gerät: nie in Energiesparzustände wechseln (kein Knacken beim Aufwachen).')
    a('HKR,PowerSettings,SingleComponentMultiFxStates,3,1,0,0,0')
    a('HKR,PowerSettings,ConservationIdleTime,3,0,0,0,0')
    a('HKR,PowerSettings,PerformanceIdleTime,3,0,0,0,0')
    a('HKR,PowerSettings,IdlePowerState,3,0,0,0,0')
    a('HKR,Drivers,SubClasses,,"wave,midi,mixer"')
    a('HKR,Drivers\\wave\\wdmaud.drv,Driver,,wdmaud.drv')
    a('HKR,Drivers\\midi\\wdmaud.drv,Driver,,wdmaud.drv')
    a('HKR,Drivers\\mixer\\wdmaud.drv,Driver,,wdmaud.drv')
    a('HKR,Drivers\\wave\\wdmaud.drv,Description,,%GDLVAD_SA.DeviceDesc%')
    a('HKR,Drivers\\mixer\\wdmaud.drv,Description,,%GDLVAD_SA.DeviceDesc%')
    a('; Mikrofone liefern Stille (kein Testton) und es werden keine Daten auf die Platte geschrieben.')
    a('HKR,Parameters,DisableToneGenerator,0x00010001,1')
    a('HKR,Parameters,DoNotCreateDataFiles,0x00010001,1')
    a('; Gerätenamen, wie sie in Windows erscheinen')
    for key, _ in RENDER:
        a(f'HKLM,%MediaCategories%\\%GDL_NAME_{key}%,Name,,%GDL.{key}.Name%')
        a(f'HKLM,%MediaCategories%\\%GDL_NAME_{key}%,Display,1,00,00,00,00')
    for key, _ in CAPTURE:
        a(f'HKLM,%MediaCategories%\\%GDL_NAME_{key}%,Name,,%GDL.{key}.Name%')
        a(f'HKLM,%MediaCategories%\\%GDL_NAME_{key}%,Display,1,00,00,00,00')
    a('')
    for key, _ in RENDER + CAPTURE:
        for kind in ("Wave", "Topology"):
            sect = f"GDLVAD.I.{kind}Gdl{key}"
            a(f'[{sect}]')
            a(f'AddReg={sect}.AddReg')
            a(f'[{sect}.AddReg]')
            a('HKR,,CLSID,,%Proxy.CLSID%')
            a(f'HKR,,FriendlyName,,%GDL.{key}.Name%')
            if kind == "Topology":
                a('HKR,EP\\0,%PKEY_AudioEndpoint_Association%,,%KSNODETYPE_ANY%')
                a('HKR,EP\\0,%PKEY_AudioEndpoint_Supports_EventDriven_Mode%,0x00010001,0x1')
            a('')
    a('[GDLVAD_SA.NT]')
    a('Include=ks.inf,wdmaudio.inf')
    a('Needs=KS.Registration, WDMAUDIO.Registration')
    a('CopyFiles=GDLVAD_SA.CopyList')
    a('AddReg=GDLVAD_SA.AddReg')
    a('')
    a('[GDLVAD_SA.NT.Interfaces]')
    for key, _ in RENDER:
        a(f'AddInterface=%KSCATEGORY_AUDIO%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_RENDER%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_REALTIME%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_AUDIO%,%KSNAME_TopologyGdl{key}%,GDLVAD.I.TopologyGdl{key}')
        a(f'AddInterface=%KSCATEGORY_TOPOLOGY%,%KSNAME_TopologyGdl{key}%,GDLVAD.I.TopologyGdl{key}')
    for key, _ in CAPTURE:
        a(f'AddInterface=%KSCATEGORY_AUDIO%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_REALTIME%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_CAPTURE%,%KSNAME_WaveGdl{key}%,GDLVAD.I.WaveGdl{key}')
        a(f'AddInterface=%KSCATEGORY_AUDIO%,%KSNAME_TopologyGdl{key}%,GDLVAD.I.TopologyGdl{key}')
        a(f'AddInterface=%KSCATEGORY_TOPOLOGY%,%KSNAME_TopologyGdl{key}%,GDLVAD.I.TopologyGdl{key}')
    a('')
    a('[GDLVAD_SA.NT.Services]')
    a('AddService=GdlVirtualAudio,0x00000002,GdlVirtualAudio_Service_Inst')
    a('')
    a('[GdlVirtualAudio_Service_Inst]')
    a('DisplayName=%GdlVirtualAudio.SvcDesc%')
    a('ServiceType=1')
    a('StartType=3')
    a('ErrorControl=1')
    a('ServiceBinary=%13%\\gdlvad.sys')
    a('')
    a('[GDLVAD_SA.NT.HW]')
    a('AddReg=AUDIOHW.AddReg')
    a('')
    a('[AUDIOHW.AddReg]')
    a('HKR,,DeviceType,0x10001,0x0000001D')
    a('HKR,,Security,,"D:P(A;;GA;;;SY)(A;;GRGWGX;;;BA)(A;;GRGWGX;;;WD)(A;;GRGWGX;;;RC)"')
    a('')
    a('[GDLVAD_SA.NT.Wdf]')
    a('KmdfService=GdlVirtualAudio, GDLVAD_SA_WdfSect')
    a('[GDLVAD_SA_WdfSect]')
    a('KmdfLibraryVersion=$KMDFVERSION$')
    a('')
    a('[Strings]')
    for key, _ in RENDER + CAPTURE:
        a(f'KSNAME_WaveGdl{key}="WaveGdl{key}"')
        a(f'KSNAME_TopologyGdl{key}="TopologyGdl{key}"')
    for key, _ in RENDER:
        a(f'GDL_NAME_{key}="{{{guid("render:" + key)}}}"')
    for key, _ in CAPTURE:
        a(f'GDL_NAME_{key}="{{{guid("capture:" + key)}}}"')
    a('MediaCategories="SYSTEM\\CurrentControlSet\\Control\\MediaCategories"')
    a('Proxy.CLSID="{17CCA71B-ECD7-11D0-B908-00A0C9223196}"')
    a('KSCATEGORY_AUDIO="{6994AD04-93EF-11D0-A3CC-00A0C9223196}"')
    a('KSCATEGORY_RENDER="{65E8773E-8F56-11D0-A3B9-00A0C9223196}"')
    a('KSCATEGORY_CAPTURE="{65E8773D-8F56-11D0-A3B9-00A0C9223196}"')
    a('KSCATEGORY_REALTIME="{EB115FFC-10C8-4964-831D-6DCB02E6F23F}"')
    a('KSCATEGORY_TOPOLOGY="{DDA54A40-1E4C-11D1-A050-405705C10000}"')
    a('KSNODETYPE_ANY="{00000000-0000-0000-0000-000000000000}"')
    a('PKEY_AudioEndpoint_Association="{1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E},2"')
    a('PKEY_AudioEndpoint_Supports_EventDriven_Mode="{1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E},7"')
    a(f'ProviderName="{PROVIDER}"')
    a(f'MfgName="{PROVIDER}"')
    a(f'GDLVAD_SA.DeviceDesc="{DEVICE_DESC}"')
    a(f'GdlVirtualAudio.SvcDesc="{DEVICE_DESC} Driver"')
    for key, name in RENDER + CAPTURE:
        a(f'GDL.{key}.Name="{name}"')
    a('')
    return "\r\n".join(L)


assert all(f in dict(RENDER) and c in dict(CAPTURE) for f, c in CABLES), "Kabel verweist auf unbekanntes Gerät"

if __name__ == "__main__":
    (DRV / "Filters" / "gdl_endpoints.h").write_text(header(), encoding="utf-8", newline="\r\n")
    (DRV / "Main" / "gdlvad.inx").write_text(inx(), encoding="utf-16")
    (DRV / "Inc" / "gdl_cables.h").write_text(cables(), encoding="utf-8", newline="\r\n")
    print(f"{len(RENDER)} Wiedergabe- und {len(CAPTURE)} Aufnahmegeräte erzeugt.")
