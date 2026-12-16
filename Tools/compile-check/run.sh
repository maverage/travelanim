#!/bin/bash
# Compile-check the project's C# against Unity 2021.3 reference assemblies, mirroring Unity's assembly split:
#   Assembly-CSharp-firstpass (Plugins), PathCreator (asmdef), Assembly-CSharp, and optionally Assembly-CSharp-Editor.
# Usage: Tools/compile-check/run.sh [editor]      (run setup.sh once first)
# This only proves the code compiles; it does not run anything. Shaders and scenes are not checked.
HERE=$(cd "$(dirname "$0")" && pwd)
export TA_REFS=${TA_REFS:-/tmp/travelanim-refs}
export TA_REPO=${TA_REPO:-$(cd "$HERE/../.." && pwd)}
CC=$TA_REFS/cc
mkdir -p "$CC" && cp -r "$HERE"/Common.props "$HERE"/firstpass "$HERE"/pathcreator "$HERE"/proj "$HERE"/projeditor "$HERE"/ugui "$HERE"/tmp "$CC"/
filter() { grep -E "error|Build succeeded" | sed 's/ \[\/.*//' | sed "s|$TA_REPO/||" | sort -u; }
build() { (cd "$CC/$1" && dotnet build -nologo -v q -o ../out 2>&1 | filter); }
for p in ugui tmp; do [ -f "$CC/out/$( [ $p = ugui ] && echo UnityEngine.UI || echo Unity.TextMeshPro ).dll" ] || build $p; done
for p in firstpass pathcreator proj; do
  out=$(build $p)
  if echo "$out" | grep -q error; then echo "== $p"; echo "$out"; exit 1; fi
done
echo "runtime assemblies: OK"
[ "$1" == "editor" ] && build projeditor
exit 0
