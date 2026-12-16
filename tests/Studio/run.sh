#!/bin/sh
# usage: tests/Studio/run.sh Txx_name.cs   (needs a Debug build of CodeWalker.csproj in $O)
O=${STUDIO_OUT:-/c/Temp/claude/studio-out}
# the tests must never write the user's real window layout
export STUDIO_LAYOUT=${STUDIO_LAYOUT:-$(cygpath -w "${TEMP:-/tmp}")\\studio-test-layout.xml}
HERE=$(dirname "$0")
N=$(basename "$1" .cs)
P:/VisualStudio/2022/MSBuild/Current/Bin/Roslyn/csc.exe -nologo -codepage:65001 -out:$O/$N.exe \
 -r:$O/CodeWalker.Core.dll -r:$O/CodeWalker.exe -r:$O/SharpDX.dll -r:$O/SharpDX.Mathematics.dll \
 -r:$O/SharpDX.Direct3D11.dll -r:$O/SharpDX.DXGI.dll -r:$O/SharpDX.D3DCompiler.dll -r:$O/SharpDX.Direct3D11.dll \
 -r:"C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.1/Facades/netstandard.dll" \
 -r:$O/WeifenLuo.WinFormsUI.Docking.dll -r:System.Core.dll -r:System.Web.Extensions.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll "$HERE/$N.cs" 2>&1 | grep -v "^$" | head -30
[ -f $O/$N.exe ] && $O/$N.exe
