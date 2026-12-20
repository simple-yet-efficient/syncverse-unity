#!/usr/bin/env bash
# Licence-free compile check + EditMode test run for com.syncverse.unity inside the GameCI editor image (Roslyn,
# Unity's managed assemblies and bundled .NET runtime; no Unity project, no licence). Run from the package root:
#
#   docker run --rm -v "$PWD:/pkg" -w /pkg unityci/editor:ubuntu-6000.3.30f1-webgl-4 bash "Tools~/compile-check.sh"
#
# Compiles Runtime (+ SimpleWebTransport) for the WebGL and Standalone players and the editor, the Editor assembly
# and Tests/Editor, then runs the EditMode tests (golden vectors, streams, cloud, editor panel models) with Tools~/TestRunner.
# Tools~/CompileCheck does the same with the .NET SDK on a machine with a Unity install. Output: Tools~/out.
# WEBRTC_PKG=<unpacked com.unity.webrtc> also compiles the native WebRTC connector (SYNCVERSE_WEBRTC) against it.
# It cannot catch Unity-only problems (serialization, lifecycle order, IL2CPP stripping): those need the editor.
set -euo pipefail
U=/opt/unity/Editor/Data
OUT="Tools~/out"
rm -rf "$OUT"; mkdir -p "$OUT"
CSC=("$U/NetCoreRuntime/dotnet" "$U/DotNetSdkRoslyn/csc.dll" -nologo -noconfig -nostdlib -langversion:9.0 -warnaserror- -nowarn:CS0649,CS0169,CS0414,CS1591,CS0618)
BASE=(-r:"$U/NetStandard/ref/2.1.0/netstandard.dll")
for f in "$U"/NetStandard/compat/2.1.0/shims/netfx/*.dll; do [ -f "$f" ] && BASE+=(-r:"$f"); done
ENGINE=(); for f in "$U"/Managed/UnityEngine/UnityEngine.*Module.dll; do ENGINE+=(-r:"$f"); done
EDITOR=(); for f in "$U"/Managed/UnityEngine/UnityEditor.*Module.dll; do EDITOR+=(-r:"$f"); done
NEWTON="$U/Managed/Newtonsoft.Json.dll"
NUNIT=${NUNIT:-$U/Resources/PackageManager/BuiltInPackages/com.unity.ext.nunit/net40/unity-custom/nunit.framework.dll}
UGUI="$U/Resources/PackageManager/BuiltInPackages/com.unity.ugui"
UGUI_VERSION=$(grep -o '"version": *"[^"]*"' "$UGUI/package.json" | head -1 | grep -o '[0-9][0-9.]*')
if [[ "$UGUI_VERSION" == 2.* ]]; then
  VERSION_DEFINES="UNITY_6000_0_OR_NEWER;UNITY_2023_1_OR_NEWER;UNITY_2022_3_OR_NEWER;UNITY_2022_2_OR_NEWER;UNITY_2022_1_OR_NEWER;UNITY_2021_3_OR_NEWER"
else
  VERSION_DEFINES="UNITY_2021_3_OR_NEWER;UNITY_2021_3"
fi
COMMON="$VERSION_DEFINES;UNITY_2021_2_OR_NEWER;UNITY_2021_1_OR_NEWER;UNITY_2020_1_OR_NEWER;UNITY_2019_4_OR_NEWER;CSHARP_7_3_OR_NEWER;NET_STANDARD_2_0;NET_STANDARD;NET_STANDARD_2_1"
echo "image ugui $UGUI_VERSION"
cs () { find "$@" -name '*.cs' 2>/dev/null | sort; }

runtime () { # cfg defines extra-refs...
  local cfg=$1 defs=$2; shift 2
  mkdir -p "$OUT/$cfg"
  echo "== $cfg: SyncVerse"
  "${CSC[@]}" -t:library -unsafe -define:"$defs" -out:"$OUT/$cfg/SyncVerse.dll" "${BASE[@]}" "${ENGINE[@]}" "$@" -r:"$NEWTON" \
    $(cs Runtime ThirdParty/SimpleWebTransport/Runtime)
}
runtime player-webgl "$COMMON;UNITY_WEBGL"
runtime player-standalone "$COMMON;UNITY_STANDALONE;UNITY_STANDALONE_LINUX;ENABLE_MONO"
runtime editor "$COMMON;UNITY_WEBGL;UNITY_EDITOR;UNITY_EDITOR_LINUX;ENABLE_MONO" "${EDITOR[@]}"
if [ -n "${WEBRTC_PKG:-}" ]; then # optional: com.unity.webrtc 3.0+ unpacked here; compiles the native WebRTC connector
  echo "== player-standalone: Unity.WebRTC + SyncVerse (SYNCVERSE_WEBRTC)"
  mkdir -p "$OUT/webrtc"
  "${CSC[@]}" -t:library -unsafe -define:"$COMMON;UNITY_STANDALONE;UNITY_STANDALONE_LINUX" -out:"$OUT/webrtc/Unity.WebRTC.dll" "${BASE[@]}" "${ENGINE[@]}" \
    $(cs "$WEBRTC_PKG/Runtime")
  runtime webrtc "$COMMON;UNITY_STANDALONE;UNITY_STANDALONE_LINUX;ENABLE_MONO;SYNCVERSE_WEBRTC" -r:"$OUT/webrtc/Unity.WebRTC.dll"
fi
E="$OUT/editor"
echo "== editor: SyncVerse.Editor"
"${CSC[@]}" -t:library -define:"$COMMON;UNITY_EDITOR" -out:"$E/SyncVerse.Editor.dll" "${BASE[@]}" "${ENGINE[@]}" "${EDITOR[@]}" \
  -r:"$E/SyncVerse.dll" -r:"$NEWTON" $(cs Editor)
if [ ! -f "$NUNIT" ]; then echo "COMPILE OK (tests skipped: no nunit.framework.dll in this image; set NUNIT)"; exit 0; fi
echo "== editor: SyncVerse.Tests.Editor"
"${CSC[@]}" -t:library -define:"$COMMON;UNITY_EDITOR;UNITY_INCLUDE_TESTS" -out:"$E/SyncVerse.Tests.Editor.dll" "${BASE[@]}" "${ENGINE[@]}" "${EDITOR[@]}" \
  -r:"$E/SyncVerse.dll" -r:"$E/SyncVerse.Editor.dll" -r:"$NEWTON" -r:"$NUNIT" $(cs Tests/Editor)
echo "COMPILE OK"

echo "== EditMode tests (outside the editor)"
"${CSC[@]}" -t:exe -out:"$E/Runner.dll" "${BASE[@]}" "Tools~/TestRunner/Runner.cs"
NET=$(ls "$U/NetCoreRuntime/shared/Microsoft.NETCore.App" | head -1)
printf '{"runtimeOptions":{"tfm":"net6.0","framework":{"name":"Microsoft.NETCore.App","version":"%s"},"rollForward":"LatestMajor"}}' "$NET" > "$E/Runner.runtimeconfig.json"
cp "$NUNIT" "$NEWTON" "$E/"
SYNCVERSE_VECTORS="$PWD/Tests/Editor/rooms.json" "$U/NetCoreRuntime/dotnet" "$E/Runner.dll" "$E/SyncVerse.Tests.Editor.dll" "$U/Managed/UnityEngine"
echo "TESTS OK"
