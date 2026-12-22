#!/bin/sh
# usage: tests/csrun.sh <app OutDir> <file.cs> [extra csc args]
# Compiles one test script against the .NET 8 reference packs and the app build in OutDir,
# then runs it there with the WindowsDesktop runtime (the app is net8.0-windows on Vortice + System.Numerics).
# CSRUN_NORUN=1: compile only.
O=$1; SRC=$2; shift 2
N=$(basename "$SRC" .cs)
NET="C:/Program Files/dotnet/packs/Microsoft.NETCore.App.Ref/8.0.34/ref/net8.0"
WIN="C:/Program Files/dotnet/packs/Microsoft.WindowsDesktop.App.Ref/8.0.34/ref/net8.0"
REFS=""
for d in "$NET" "$WIN"; do for f in "$d"/*.dll; do REFS="$REFS -r:\"$f\""; done; done
# app dlls, minus those the reference packs already give (package copies such as System.Text.Json)
for f in "$O"/*.dll; do b=$(basename "$f"); [ "$b" = "$N.dll" ] || [ -f "$NET/$b" ] || [ -f "$WIN/$b" ] || REFS="$REFS -r:\"$f\""; done
rm -f "$O/$N.dll"
eval P:/VisualStudio/2022/MSBuild/Current/Bin/Roslyn/csc.exe -nologo -noconfig -nostdlib -codepage:65001 -unsafe -nowarn:CS1701,CS1702 \
  -target:exe -out:"\"$O/$N.dll\"" $REFS "$@" "\"$SRC\"" 2>&1 | grep -v "^$" | grep -v "warning CS8012\|warning CS1701" | head -30
cat > "$O/$N.runtimeconfig.json" <<JSON
{ "runtimeOptions": { "tfm": "net8.0", "framework": { "name": "Microsoft.WindowsDesktop.App", "version": "8.0.0" } } }
JSON
[ -f "$O/$N.dll" ] && [ -z "$CSRUN_NORUN" ] && (cd "$O" && dotnet "$N.dll")
