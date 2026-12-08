"""Print visibility of game types by name. Usage:
    python3 tools/typeflags.py <Game.dll> TypeName [TypeName ...]
"""
import sys
import dnfile

pe = dnfile.dnPE(sys.argv[1])
wanted = set(sys.argv[2:])
for t in pe.net.mdtables.TypeDef:
    name = str(t.TypeName)
    if name in wanted:
        print(name, 'ns=' + repr(str(t.TypeNamespace or '')),
              'public=' + str(t.Flags.tdPublic),
              'notPublic=' + str(t.Flags.tdNotPublic))
