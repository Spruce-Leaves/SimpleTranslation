import sys, glob, re, dnfile
pat = re.compile(sys.argv[1], re.I)
for p in sorted(glob.glob(sys.argv[2])):
    try:
        pe = dnfile.dnPE(p); md = pe.net.mdtables
    except Exception:
        continue
    for t in md.TypeDef:
        ns = str(t.TypeNamespace or ""); n = str(t.TypeName)
        full = (ns + "." + n) if ns else n
        if pat.search(full):
            print(p.split('/')[-1], full)
