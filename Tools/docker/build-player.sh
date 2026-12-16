#!/bin/bash
set -euo pipefail

install -Dm600 /run/secrets/unity_license "$HOME/.local/share/unity3d/Unity/Unity_lic.ulf"
mkdir -p /project
cp -R /source/Assets /source/Packages /source/ProjectSettings /project/
version=$(awk '/^m_EditorVersion:/ {print $2}' /project/ProjectSettings/ProjectVersion.txt | tr -d '\r')
editor="/opt/unity/Editor/Unity"
if [[ ! -x "$editor" ]]; then editor=$(command -v unity-editor); fi
"$editor" -batchmode -nographics -quit -logFile - -projectPath /project \
    -buildTarget Linux64 -executeMethod TravelAnim.PlayerBuild.BuildLinux \
    -expectedVersion "$version"
test -s /output/TravelAnim.x86_64
