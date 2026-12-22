#!/bin/sh
# usage: tests/Minimap/run.sh Txx_name.cs   (needs a build of CodeWalker.csproj in $O, see build.sh)
O=${MINIMAP_OUT:-/c/Temp/claude/minimap-out}
HERE=$(dirname "$0")
N=$(basename "$1" .cs)
"$HERE/../csrun.sh" "$O" "$HERE/$N.cs"
