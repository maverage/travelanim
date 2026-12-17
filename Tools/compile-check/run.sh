#!/bin/bash
# Compile-check the project's C# against Unity 2021.3 reference assemblies, mirroring Unity's assembly split:
#   Assembly-CSharp-firstpass (Plugins), PathCreator (asmdef), Assembly-CSharp, and optionally Assembly-CSharp-Editor.
# Usage: Tools/compile-check/run.sh [editor]      (run setup.sh once first)
# This only proves the code compiles; it does not run anything. Shaders and scenes are not checked.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
export TA_REFS=${TA_REFS:-/tmp/travelanim-refs}
export TA_REPO=${TA_REPO:-$(cd "$HERE/../.." && pwd)}
CC=$TA_REFS/cc
mkdir -p "$CC" && cp -r "$HERE"/Common.props "$HERE"/firstpass "$HERE"/pathcreator "$HERE"/proj "$HERE"/patheditor "$HERE"/plugineditor "$HERE"/projeditor "$HERE"/ugui "$HERE"/tmp "$CC"/
build() {
  echo "== $1"
  (cd "$CC/$1" && dotnet build -nologo -v q -o ../out -p:TaEditor="$editor")
}
editor=false
for p in ugui tmp firstpass pathcreator proj; do build "$p"; done
echo "runtime assemblies: OK"
if [ "${1:-}" = editor ]; then
  editor=true
  for p in firstpass pathcreator patheditor plugineditor proj projeditor; do build "$p"; done
  echo "editor assemblies: OK"
fi
