"""One-off: fix SharpDX -> Numerics compile errors at the lines the compiler reports.
usage: python tools/numerics/fixsites.py ERRORS.txt PROJECT_DIR
ERRORS.txt: 'path(line,col): error CSxxxx: message' lines, paths relative to PROJECT_DIR."""
import re, sys, os, collections

errfile, root = sys.argv[1], sys.argv[2]
os.chdir(root)
errs = collections.defaultdict(set)
for line in open(errfile, encoding='utf-8'):
    m = re.match(r'([^(]+)\((\d+),\d+\): error (CS\d+): (.*)', line.strip())
    if m:
        errs[m.group(1).replace('\\', '/')].add((int(m.group(2)), m.group(3), m.group(4)))

PROPS = r'(Column[1-4]|Row[1-4]|ScaleVector)'
for f, items in errs.items():
    raw = open(f, 'rb').read()
    bom = raw.startswith(b'\xef\xbb\xbf')
    lines = raw.decode('utf-8-sig').split('\n')
    for n, code, msg in sorted(items):
        s = lines[n - 1]
        if code in ('CS1656', 'CS0119', 'CS0428') and 'Matrix3x3' not in s:
            if code == 'CS1656':
              # x.Prop *= y;  ->  x.SetProp(x.Prop() * y);
              s = re.sub(r'([\w\]\.]+)\.' + PROPS + r'\s*\*=\s*([^;]+);', r'\1.Set\2(\1.\2() * \3);', s)
              # x.Prop = y;   ->  x.SetProp(y);
              s = re.sub(r'([\w\]\.]+)\.' + PROPS + r'\s*=\s*([^;=]+);', lambda m: m.group(1) + '.Set' + m.group(2) + '(' + m.group(3) + ');', s)
            # getters: .Prop  ->  .Prop()   (only names the error names)
            for name in re.findall(r'"(?:MathCompat\.)?' + PROPS + r'(?:\(Matrix4x4\))?"', msg) or re.findall(PROPS, msg):
                s = re.sub(r'(?<!Set)\b' + name + r'\b(?!\s*\()', name + '()', s)
                s = s.replace('.' + name + '()(', '.' + name + '(')  # undo on the setter call itself
                s = re.sub(r'\.Set' + name + r'\(\)\(', '.Set' + name + '(', s)
        elif code == 'CS1729' and 'Quaternion' in msg:
            s = re.sub(r'new Quaternion\(([^()]*(?:\([^()]*\))?[^()]*)\)', r'(\1).ToQuaternion()', s)
        elif code == 'CS1503' and 'new Matrix(' in s:
            s = s.replace('new Matrix(', 'MathCompat.MatrixFromArray(')
        lines[n - 1] = s
    open(f, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + '\n'.join(lines).encode('utf-8'))
