#!/bin/bash
# Compiles one shader of CodeWalker.Shaders into Shaders/<Name>.cso (the shader project doesn't build under dotnet).
# usage: tools/build-shaders.sh Name [profile]     profile: ps_4_0 (default), ps_4_1 for the _MS ones, vs_4_0, cs_4_0
# Exit code is fxc's; errors are printed. Options use '-' so Git Bash doesn't turn them into paths.
N="$1"
T="${2:-ps_4_0}"
[ -z "$N" ] && { echo "usage: $0 Name [profile]"; exit 2; }
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
FXC="${FXC:-C:/Program Files (x86)/Windows Kits/10/bin/10.0.26100.0/x64/fxc.exe}"
cd "$ROOT/CodeWalker.Shaders" || exit 2
"$FXC" -nologo -T "$T" -E main -Fo "$ROOT/Shaders/$N.cso" "$N.hlsl" 2>&1 | grep -v "^compilation object save succeeded"
exit ${PIPESTATUS[0]}
