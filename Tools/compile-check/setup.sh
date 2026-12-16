#!/bin/bash
# One-time setup of reference assemblies for the offline compile check (no Unity install needed).
# Requires: dotnet SDK 8+, git, curl, unzip. Network: api.nuget.org, github.com.
set -e
HERE=$(cd "$(dirname "$0")" && pwd)
TA_REFS=${TA_REFS:-/tmp/travelanim-refs}
mkdir -p "$TA_REFS" && cd "$TA_REFS"
nuget() { # id version folder
  [ -d "$3" ] || { curl -fsSL -o "$3.nupkg" "https://api.nuget.org/v3-flatcontainer/$1/$2/$1.$2.nupkg"; mkdir -p "$3"; unzip -qo "$3.nupkg" -d "$3"; }
}
nuget unityengine.modules 2021.3.33 mods    # UnityEngine.*Module.dll reference assemblies
nuget unity3d.sdk 2021.1.14.1 sdk           # UnityEditor.dll (only used by the editor check)
[ -d ugui ] || { git clone -q --depth 1 -b 2018.4 https://github.com/Unity-Technologies/uGUI ugui; git -C ugui apply "$HERE/patches/ugui.patch"; }
[ -d tmp ] || { git clone -q --depth 1 -b 3.0.6 https://github.com/needle-mirror/com.unity.textmeshpro tmp; git -C tmp apply "$HERE/patches/textmeshpro.patch"; }
echo "References ready in $TA_REFS"
