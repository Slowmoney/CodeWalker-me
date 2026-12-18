#!/bin/sh
# Debug build of the app into the scratch OutDir; prints errors and the summary line (expect "Ошибок: 0").
O=${MINIMAP_OUT:-C:/Temp/claude/minimap-out}
cd "$(dirname "$0")/../../CodeWalker" || exit 1
"P:/VisualStudio/2022/MSBuild/Current/Bin/MSBuild.exe" CodeWalker.csproj -restore -p:Configuration=Debug -p:OutDir=$O/ -v:m -nologo "-clp:ErrorsOnly;Summary" -m 2>&1 \
  | iconv -f cp866 -t utf-8 | grep -o "[A-Za-z_.]*\.cs([0-9,]*): error [A-Z0-9]*: .\{0,160\}\|Ошибок: [0-9]*" | sort -u
