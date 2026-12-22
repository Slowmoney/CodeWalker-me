"""One-off rewrite of SharpDX math usage to System.Numerics + CodeWalker.Mathematics (SharpDX -> Numerics move).
usage: python tools/numerics/rewrite.py FILE...   (only files with 'using SharpDX;' are touched)"""
import re, sys

STATIC = [
    (r'\bVector3\.(Up|Down|Left|Right|ForwardLH|ForwardRH|BackwardLH|BackwardRH)\b', r'MathCompat.\1'),
    (r'\bVector[234]\.(Normalize|Lerp|Clamp|Min|Max|Abs|Reflect|TransformCoordinate|TransformNormal|Transform)\(', r'MathCompat.\1('),
    (r'\bQuaternion\.(Invert|Normalize|RotationAxis|RotationYawPitchRoll|RotationMatrix|LookAtLH|LookAtRH|RotationLookAtLH|RotationLookAtRH|Slerp)\(', r'MathCompat.\1('),
    (r'\bMatrix\.(LookAtLH|LookAtRH)\(', r'MathCompat.Matrix\1('),
    (r'\bMatrix\.(Invert|Translation|Scaling|RotationX|RotationY|RotationZ|RotationQuaternion|AffineTransformation|Transformation|OrthoRH|OrthoLH|OrthoOffCenterLH|OrthoOffCenterRH|PerspectiveFovLH|PerspectiveFovRH)\(', r'MathCompat.\1('),
    (r'\bPlane\.(Normalize|DotCoordinate)\(', r'MathCompat.\1('),
    (r'\.TranslationVector\b', r'.Translation'),
]

for path in sys.argv[1:]:
    raw = open(path, 'rb').read()
    s = raw.decode('utf-8-sig')
    bom = raw.startswith(b'\xef\xbb\xbf')
    if not re.search(r'^\s*using SharpDX;\s*$', s, re.M):
        continue
    nl = '\r\n' if '\r\n' in s else '\n'
    extra = 'using System.Numerics;' + nl + 'using CodeWalker.Mathematics;'
    if re.search(r'\bMatrix\b', s):
        extra += nl + 'using Matrix = System.Numerics.Matrix4x4;'
    s = re.sub(r'^([ \t]*)using SharpDX;[ \t]*(?=\r?$)', lambda m: m.group(1) + extra.replace(nl, nl + m.group(1)), s, count=1, flags=re.M)
    for pat, rep in STATIC:
        s = re.sub(pat, rep, s)
    open(path, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + s.encode('utf-8'))
    print(path)

# second pass, any file: SharpDX-qualified names and the interop types
QUAL = [
    (r'^[ \t]*using SharpDX\.Mathematics\.Interop;[ \t]*\r?\n', ''),
    (r'\bSharpDX\.Mathematics\.Interop\.RawColor4\b', 'Vortice.Mathematics.Color4'),
    (r'\bSharpDX\.Mathematics\.Interop\.RawViewportF\b', 'Vortice.Mathematics.Viewport'),
    (r'(?<![\w.])RawColor4\b', 'Vortice.Mathematics.Color4'),
    (r'(?<![\w.])RawViewportF\b', 'Vortice.Mathematics.Viewport'),
    (r'\bSharpDX\.ViewportF\b', 'Vortice.Mathematics.Viewport'),
    (r'\bSharpDX\.Viewport\b', 'Vortice.Mathematics.Viewport'),
    (r'(?<![\w.])ViewportF\b', 'Vortice.Mathematics.Viewport'),
    (r'\bSharpDX\.Color4\b', 'CodeWalker.Mathematics.Color4'),
    (r'\bSharpDX\.Color\b', 'CodeWalker.Mathematics.Color'),
    (r'\bSharpDX\.Vector([234])\b', r'System.Numerics.Vector\1'),
    (r'\bSharpDX\.Quaternion\b', 'System.Numerics.Quaternion'),
    (r'\bSharpDX\.Matrix\b', 'System.Numerics.Matrix4x4'),
]
if __name__ == '__main__' and len(sys.argv) > 1:
    for path in sys.argv[1:]:
        raw = open(path, 'rb').read()
        bom = raw.startswith(b'\xef\xbb\xbf')
        s0 = raw.decode('utf-8-sig')
        s = s0
        for pat, rep in QUAL:
            s = re.sub(pat, rep, s, flags=re.M)
        for pat, rep in STATIC:
            if 'MathCompat' in s or 'CodeWalker.Mathematics' in s:
                pass
        if s != s0:
            open(path, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + s.encode('utf-8'))
            print('qual', path)
