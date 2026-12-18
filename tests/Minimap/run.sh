#!/bin/sh
# usage: tests/Minimap/run.sh Txx_name.cs   (needs a Debug build of CodeWalker.csproj in $O, see build.sh)
O=${MINIMAP_OUT:-/c/Temp/claude/minimap-out}
HERE=$(dirname "$0")
N=$(basename "$1" .cs)
rm -f $O/$N.exe
P:/VisualStudio/2022/MSBuild/Current/Bin/Roslyn/csc.exe -nologo -codepage:65001 -out:$O/$N.exe \
 -r:$O/CodeWalker.Core.dll -r:$O/CodeWalker.exe -r:$O/SharpDX.dll -r:$O/SharpDX.Mathematics.dll \
 -r:$O/WeifenLuo.WinFormsUI.Docking.dll -r:$O/CodeWalker.WinForms.dll \
 -r:"C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.1/Facades/netstandard.dll" \
 -r:System.Core.dll -r:System.Xml.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll "$HERE/$N.cs" 2>&1 | grep -v "^$" | head -30
[ -f $O/$N.exe ] && (cd $O && ./$N.exe)
