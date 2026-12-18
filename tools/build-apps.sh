#!/bin/bash
# Builds the 7 app projects one by one (CodeWalker.sln also has the C++ shader project, which dotnet can't build).
# Prints each project's error count; exit code 1 if any has errors.
cd "$(dirname "$0")/.." || exit 2
rc=0
for f in CodeWalker.ErrorReport CodeWalker.Gen9Converter CodeWalker.ModManager CodeWalker.Peds CodeWalker.RPFExplorer CodeWalker.Vehicles CodeWalker; do
  out=$(dotnet build "$f/$f.csproj" -c Release -v q -nologo 2>&1)
  n=$(echo "$out" | grep -oE "(Ошибок|Error\(s\)|error\(s\)): *[0-9]+|[0-9]+ Error" | grep -oE "[0-9]+" | tail -1)
  echo "$f: errors ${n:-?}"
  [ "${n:-1}" != "0" ] && { rc=1; echo "$out" | grep -E " error " | sed -E 's/\[[^]]*\]$//' | sort -u | head -10; }
done
exit $rc
