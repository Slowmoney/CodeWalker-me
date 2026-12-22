#!/bin/sh
# usage: tests/Studio/run.sh Txx_name.cs   (needs a build of CodeWalker.csproj in $O)
O=${STUDIO_OUT:-/c/Temp/claude/studio-out}
# the tests must never write the user's real window layout
export STUDIO_LAYOUT=${STUDIO_LAYOUT:-$(cygpath -w "${TEMP:-/tmp}")\\studio-test-layout.xml}
HERE=$(dirname "$0")
N=$(basename "$1" .cs)
"$HERE/../csrun.sh" "$O" "$HERE/$N.cs"
